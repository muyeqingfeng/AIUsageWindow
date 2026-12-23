// 主视图模型，统一承载卡片列表、任务栏三风格项、托盘汇总过滤与脱敏诊断报告。
using System.Collections.ObjectModel;
using System.Globalization;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using QuotaLens.App.Services;
using QuotaLens.Core.Models;
using QuotaLens.Core.Services;

namespace QuotaLens.App.ViewModels;

/// <summary>
/// 聚合全部服务商快照、加载态、任务栏风格与快捷操作命令。
/// </summary>
public sealed partial class MainViewModel : ObservableObject
{
    private readonly LocalizationService _loc;
    private readonly Func<Task> _refreshAction;
    private readonly Action _openSettingsAction;
    private readonly Dictionary<string, QuotaSnapshot> _snapshots = new(StringComparer.OrdinalIgnoreCase);

    [ObservableProperty]
    private bool _isRefreshing;

    [ObservableProperty]
    private bool _isInitialLoading = true;

    [ObservableProperty]
    private string _lastUpdatedText = "--:--";

    [ObservableProperty]
    private bool _isEmpty;

    [ObservableProperty]
    private string _hotkeyHintText = string.Empty;

    [ObservableProperty]
    private string _taskbarTooltipText = "QuotaLens";

    [ObservableProperty]
    private bool _hasUpdate;

    [ObservableProperty]
    private string? _availableUpdateTag;

    /// <summary>
    /// 供悬浮窗、托盘面板与贴边 Dock 复用的服务商卡片集合。
    /// </summary>
    public ObservableCollection<QuotaCardViewModel> Cards { get; } = [];

    /// <summary>
    /// 供任务栏三种透明风格渲染的紧凑项集合。
    /// </summary>
    public ObservableCollection<TaskbarStripItemViewModel> TaskbarItems { get; } = [];

    /// <summary>
    /// 供时钟双行超窄风格渲染的前两项集合，防止超过任务栏高度被裁切。
    /// </summary>
    public ObservableCollection<TaskbarStripItemViewModel> ClockStackedItems { get; } = [];

    /// <summary>
    /// 初始化主视图模型。
    /// </summary>
    public MainViewModel(
        LocalizationService loc,
        Func<Task> refreshAction,
        Action openSettingsAction)
    {
        _loc = loc;
        _refreshAction = refreshAction;
        _openSettingsAction = openSettingsAction;
    }

    /// <summary>
    /// 接收最新快照（按 AccountKey 存储兼容多账号）并重建展示视图。
    /// </summary>
    public void UpsertSnapshot(QuotaSnapshot snapshot, AppSettings settings)
    {
        _snapshots[snapshot.AccountKey] = snapshot;
        IsInitialLoading = false;
        RebuildCards(settings);
    }

    /// <summary>
    /// 按最新设置与语言重建卡片、任务栏项及底部热键提示。
    /// </summary>
    public void RebuildCards(AppSettings settings)
    {
        var nowUtc = DateTimeOffset.UtcNow;
        var visible = FilterVisibleSnapshots(settings);
        var recommended = QuotaPaceCalculator.RecommendBestAccount(visible);

        Cards.Clear();

        foreach (var snap in visible)
        {
            var isRec = recommended is not null
                && visible.Count(v => v.Status == ProviderFetchStatus.Ok && !v.IsDemoData) >= 2
                && string.Equals(snap.AccountKey, recommended.AccountKey, StringComparison.OrdinalIgnoreCase);
            Cards.Add(new QuotaCardViewModel(snap, _loc, nowUtc, isRec, settings.ShowZeroCredits));
        }

        // 任务栏集合原地增量同步，杜绝 Clear 导致的透明条空帧闪烁
        var nextTaskbar = visible.Where(v => v.Status == ProviderFetchStatus.Ok).Take(4).ToArray();
        if (nextTaskbar.Length == 0 && visible.Length > 0)
        {
            nextTaskbar = visible.Take(2).ToArray();
        }

        SyncTaskbarItems(TaskbarItems, nextTaskbar, maxCount: 4);
        SyncTaskbarItems(ClockStackedItems, nextTaskbar, maxCount: 2);

        IsEmpty = !IsInitialLoading && Cards.Count == 0;
        if (visible.Length > 0)
        {
            var latest = visible.Max(v => v.FetchedAtUtc).ToLocalTime();
            LastUpdatedText = latest.ToString("HH:mm", CultureInfo.InvariantCulture);
        }

        HotkeyHintText = string.Format(
            CultureInfo.CurrentCulture,
            _loc.GetString("LabelHotkeyHintFmt"),
            settings.GlobalHotkey);

        TaskbarTooltipText = BuildCompactTooltip(visible);
    }

    /// <summary>
    /// 标记初始加载结束（即使所有服务商均被禁用也不再停留加载态）。
    /// </summary>
    public void MarkInitialLoadCompleted(AppSettings settings)
    {
        IsInitialLoading = false;
        RebuildCards(settings);
    }

    /// <summary>
    /// 计算系统托盘圆环数值与悬停提示（严格过滤已禁用的服务商与演示数据）。
    /// </summary>
    public (double? RemainingPercent, string Tooltip) GetTraySummary(AppSettings settings)
    {
        var visible = FilterVisibleSnapshots(settings);
        var healthy = visible.Where(s => s.Status == ProviderFetchStatus.Ok).ToArray();
        if (healthy.Length == 0)
        {
            return (null, $"QuotaLens · {_loc.GetString("StatusMissingCredentials")}");
        }

        QuotaSnapshot? selected = null;
        if (!string.IsNullOrWhiteSpace(settings.TrayProviderId))
        {
            selected = healthy.FirstOrDefault(
                s => string.Equals(s.ProviderId, settings.TrayProviderId, StringComparison.OrdinalIgnoreCase));
        }

        selected ??= healthy
            .Select(s => new { s, Rem = s.GetMostCriticalMeter()?.RemainingPercent })
            .Where(x => x.Rem is not null)
            .OrderBy(x => x.Rem)
            .Select(x => x.s)
            .FirstOrDefault();

        var selectedPct = selected?.GetMostCriticalMeter()?.RemainingPercent;
        var summary = BuildCompactTooltip(healthy);
        return (selectedPct, summary);
    }

    /// <summary>
    /// 生成不含任何密钥或邮箱的脱敏诊断文本报告。
    /// </summary>
    public string BuildDiagnosticsReport(Version version, bool isPortable)
    {
        if (_snapshots.Count == 0)
        {
            return _loc.GetString("DiagEmpty");
        }

        var sb = new StringBuilder();
        sb.AppendLine(CultureInfo.InvariantCulture, $"QuotaLens v{version.ToString(3)} ({(isPortable ? "portable" : "fdd")}) | OS: {Environment.OSVersion.Version}");
        sb.AppendLine();

        foreach (var snap in _snapshots.Values.OrderBy(s => s.ProviderId, StringComparer.OrdinalIgnoreCase))
        {
            var localTime = snap.FetchedAtUtc.ToLocalTime().ToString("HH:mm:ss", CultureInfo.InvariantCulture);
            var detail = !string.IsNullOrWhiteSpace(snap.StatusMessageKey)
                ? _loc.GetString(snap.StatusMessageKey)
                : snap.StatusDetail;
            sb.AppendLine(
                CultureInfo.InvariantCulture,
                $"[{snap.ProviderId}] {snap.Status} | {snap.SourceChannel ?? "-"} | {snap.FetchDurationMs}ms | {localTime}{(string.IsNullOrWhiteSpace(detail) ? string.Empty : $" | {detail}")}");
        }

        return sb.ToString().TrimEnd();
    }

    /// <summary>
    /// 更新界面角标与托盘菜单的新版本提醒状态。
    /// </summary>
    public void SetAvailableUpdate(string? tagName)
    {
        AvailableUpdateTag = tagName;
        HasUpdate = !string.IsNullOrWhiteSpace(tagName);
    }

    [RelayCommand]
    private async Task RefreshAsync()
    {
        if (IsRefreshing)
        {
            return;
        }

        IsRefreshing = true;
        try
        {
            await _refreshAction();
        }
        finally
        {
            IsRefreshing = false;
        }
    }

    [RelayCommand]
    private void OpenSettings()
    {
        _openSettingsAction();
    }

    private static void SyncTaskbarItems(
        ObservableCollection<TaskbarStripItemViewModel> target,
        QuotaSnapshot[] nextSnapshots,
        int maxCount)
    {
        var desiredCount = Math.Min(nextSnapshots.Length, maxCount);
        var sharedCount = Math.Min(target.Count, desiredCount);
        for (var i = 0; i < sharedCount; i++)
        {
            target[i].UpdateFrom(nextSnapshots[i]);
        }

        while (target.Count > desiredCount)
        {
            target.RemoveAt(target.Count - 1);
        }

        for (var i = sharedCount; i < desiredCount; i++)
        {
            target.Add(new TaskbarStripItemViewModel(nextSnapshots[i]));
        }
    }

    private QuotaSnapshot[] FilterVisibleSnapshots(AppSettings settings) =>
        _snapshots.Values
            .Where(s => s.IsDemoData
                ? settings.EnableDemoProviders
                : settings.EnabledProviders.Contains(s.ProviderId))
            .OrderBy(s => s.IsDemoData ? 1 : 0)
            .ThenBy(s => s.ProviderId, StringComparer.OrdinalIgnoreCase)
            .ThenBy(s => s.AccountLabel ?? string.Empty, StringComparer.OrdinalIgnoreCase)
            .ToArray();

    private static string BuildCompactTooltip(QuotaSnapshot[] snapshots)
    {
        var healthy = snapshots.Where(s => s.Status == ProviderFetchStatus.Ok).ToArray();
        if (healthy.Length == 0)
        {
            return "QuotaLens";
        }

        var parts = healthy.Take(4).Select(s =>
        {
            var shortName = QuotaCardViewModel.GetShortName(s.DisplayName);
            var rem = s.GetMostCriticalMeter()?.RemainingPercent;
            return rem is { } p ? $"{shortName} {p:0}%" : shortName;
        });

        return $"QuotaLens: {string.Join(" | ", parts)}";
    }
}
