// 后台配额轮询调度器，支持单服务商隔离、防重入、指数退避与休眠唤醒刷新。
using System.Collections.Concurrent;
using QuotaLens.Core.Abstractions;
using QuotaLens.Core.Models;

namespace QuotaLens.Core.Services;

/// <summary>
/// 统一调度所有已注册服务商的定时刷新与手动刷新任务。
/// </summary>
/// <remarks>
/// Attributes
/// ----------
/// SnapshotUpdated : event EventHandler&lt;QuotaSnapshot&gt;?
///     任一服务商产生新快照时触发。
/// </remarks>
public sealed class QuotaScheduler : IAsyncDisposable
{
    private readonly IReadOnlyList<IQuotaProvider> _providers;
    private readonly ISecretStore _secretStore;
    private readonly Func<AppSettings> _settingsAccessor;
    private readonly Func<DateTimeOffset> _clock;
    private readonly ConcurrentDictionary<string, ProviderState> _states = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, QuotaSnapshot> _snapshots = new(StringComparer.OrdinalIgnoreCase);

    private CancellationTokenSource? _loopCts;
    private Task? _loopTask;

    /// <summary>
    /// 任一服务商快照更新后触发的事件。
    /// </summary>
    public event EventHandler<QuotaSnapshot>? SnapshotUpdated;

    /// <summary>
    /// 初始化配额轮询调度器。
    /// </summary>
    /// <remarks>
    /// Parameters
    /// ----------
    /// providers : IReadOnlyList&lt;IQuotaProvider&gt;
    ///     已注册的服务商适配器列表。
    /// secretStore : ISecretStore
    ///     本地安全凭据存储。
    /// settingsAccessor : Func&lt;AppSettings&gt;
    ///     动态获取最新应用设置的委托。
    /// clock : Func&lt;DateTimeOffset&gt;?
    ///     可选时钟委托，默认使用系统 UTC 时间。
    /// </remarks>
    public QuotaScheduler(
        IReadOnlyList<IQuotaProvider> providers,
        ISecretStore secretStore,
        Func<AppSettings> settingsAccessor,
        Func<DateTimeOffset>? clock = null)
    {
        _providers = providers;
        _secretStore = secretStore;
        _settingsAccessor = settingsAccessor;
        _clock = clock ?? (() => DateTimeOffset.UtcNow);

        foreach (var provider in providers)
        {
            _states[provider.Descriptor.Id] = new ProviderState();
        }
    }

    /// <summary>
    /// 获取当前缓存的全部快照副本。
    /// </summary>
    /// <remarks>
    /// Returns
    /// -------
    /// IReadOnlyList&lt;QuotaSnapshot&gt;
    ///     当前所有已拉取到的服务商快照。
    /// </remarks>
    public IReadOnlyList<QuotaSnapshot> GetSnapshots() => _snapshots.Values.ToArray();

    /// <summary>
    /// 启动后台调度循环，并在启动时立即异步触发一次全量刷新。
    /// </summary>
    public void Start()
    {
        if (_loopTask is not null)
        {
            return;
        }

        _loopCts = new CancellationTokenSource();
        _loopTask = RunLoopAsync(_loopCts.Token);
    }

    /// <summary>
    /// 立即并发刷新当前已启用的全部服务商。
    /// </summary>
    /// <remarks>
    /// Parameters
    /// ----------
    /// cancellationToken : CancellationToken
    ///     取消令牌。
    ///
    /// Returns
    /// -------
    /// Task
    ///     等待全部刷新任务完成。
    /// </remarks>
    public async Task RefreshAllAsync(CancellationToken cancellationToken = default)
    {
        var settings = _settingsAccessor();
        var active = _providers.Where(p => IsProviderActive(p, settings)).ToArray();
        var tasks = active.Select(p => RefreshSingleInternalAsync(p, settings, force: true, cancellationToken));
        await Task.WhenAll(tasks).ConfigureAwait(false);
    }

    /// <summary>
    /// 立即刷新指定服务商。
    /// </summary>
    /// <remarks>
    /// Parameters
    /// ----------
    /// providerId : string
    ///     目标服务商标识。
    /// cancellationToken : CancellationToken
    ///     取消令牌。
    /// </remarks>
    public async Task RefreshProviderAsync(string providerId, CancellationToken cancellationToken = default)
    {
        var provider = _providers.FirstOrDefault(
            p => string.Equals(p.Descriptor.Id, providerId, StringComparison.OrdinalIgnoreCase));
        if (provider is null)
        {
            return;
        }

        var settings = _settingsAccessor();
        await RefreshSingleInternalAsync(provider, settings, force: true, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// 停止后台循环并释放关联资源。
    /// </summary>
    public async ValueTask DisposeAsync()
    {
        if (_loopCts is not null)
        {
            await _loopCts.CancelAsync().ConfigureAwait(false);
        }

        if (_loopTask is not null)
        {
            try
            {
                await _loopTask.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // 正常退出取消忽略
            }
        }

        foreach (var state in _states.Values)
        {
            state.Gate.Dispose();
        }

        _loopCts?.Dispose();
    }

    /// <summary>
    /// 计算第 N 次连续失败对应的指数退避时长（30s 起步，封顶 15 分钟）。
    /// </summary>
    /// <remarks>
    /// Parameters
    /// ----------
    /// failureCount : int
    ///     连续失败次数（>= 1）。
    ///
    /// Returns
    /// -------
    /// TimeSpan
    ///     本次计划退避间隔。
    /// </remarks>
    public static TimeSpan CalculateBackoff(int failureCount)
    {
        var exponent = Math.Clamp(failureCount - 1, 0, 5);
        var seconds = Math.Min(30 * (1 << exponent), 900);
        return TimeSpan.FromSeconds(seconds);
    }

    private async Task RunLoopAsync(CancellationToken cancellationToken)
    {
        await RefreshAllAsync(cancellationToken).ConfigureAwait(false);

        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(10));
        while (await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false))
        {
            var settings = _settingsAccessor();
            var now = _clock();
            var due = _providers
                .Where(p => IsProviderActive(p, settings) && IsDue(p.Descriptor.Id, now))
                .Select(p => RefreshSingleInternalAsync(p, settings, force: false, cancellationToken));
            await Task.WhenAll(due).ConfigureAwait(false);
        }
    }

    private bool IsDue(string providerId, DateTimeOffset nowUtc)
    {
        return _states.TryGetValue(providerId, out var state) && nowUtc >= state.NextRunAtUtc;
    }

    private static bool IsProviderActive(IQuotaProvider provider, AppSettings settings)
    {
        if (string.Equals(provider.Descriptor.Category, "Demo", StringComparison.OrdinalIgnoreCase))
        {
            return settings.EnableDemoProviders;
        }

        return settings.EnabledProviders.Contains(provider.Descriptor.Id);
    }

    private async Task RefreshSingleInternalAsync(
        IQuotaProvider provider,
        AppSettings settings,
        bool force,
        CancellationToken cancellationToken)
    {
        var state = _states.GetOrAdd(provider.Descriptor.Id, _ => new ProviderState());
        if (!await state.Gate.WaitAsync(0, cancellationToken).ConfigureAwait(false))
        {
            return;
        }

        try
        {
            var now = _clock();
            if (!force && now < state.NextRunAtUtc)
            {
                return;
            }

            var context = new ProviderFetchContext(settings, _secretStore, now);
            var sw = System.Diagnostics.Stopwatch.StartNew();
            QuotaSnapshot snapshot;
            try
            {
                snapshot = await provider.FetchQuotaAsync(context, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                snapshot = new QuotaSnapshot
                {
                    ProviderId = provider.Descriptor.Id,
                    DisplayName = provider.Descriptor.DisplayName,
                    Status = ProviderFetchStatus.Unavailable,
                    StatusMessageKey = "DetailUnexpectedError",
                    StatusDetail = ex.Message,
                    FetchedAtUtc = now,
                    AccentColorHex = provider.Descriptor.AccentColorHex,
                };
            }

            sw.Stop();
            snapshot = snapshot with { FetchDurationMs = sw.ElapsedMilliseconds };

            if (snapshot.Status == ProviderFetchStatus.Ok)
            {
                state.ConsecutiveFailures = 0;
                state.NextRunAtUtc = now.AddSeconds(settings.PollIntervalSeconds);
            }
            else if (snapshot.Status == ProviderFetchStatus.MissingCredentials)
            {
                // 未配置凭据时延长探测间隔，避免无效刷盘与网络请求
                state.ConsecutiveFailures = 0;
                state.NextRunAtUtc = now.AddSeconds(Math.Max(settings.PollIntervalSeconds, 300));
            }
            else
            {
                state.ConsecutiveFailures++;
                var backoff = CalculateBackoff(state.ConsecutiveFailures);
                state.NextRunAtUtc = now.Add(backoff);
                snapshot = snapshot with { NextRetryAtUtc = state.NextRunAtUtc };
            }

            _snapshots[provider.Descriptor.Id] = snapshot;
            SnapshotUpdated?.Invoke(this, snapshot);
        }
        finally
        {
            state.Gate.Release();
        }
    }

    private sealed class ProviderState
    {
        public SemaphoreSlim Gate { get; } = new(1, 1);

        public int ConsecutiveFailures { get; set; }

        public DateTimeOffset NextRunAtUtc { get; set; } = DateTimeOffset.MinValue;
    }
}
