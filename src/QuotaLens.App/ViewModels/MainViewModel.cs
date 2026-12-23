// 主视图模型，由悬浮窗、托盘飞出面板、贴边 Dock 与任务栏嵌入条共享同一份实时状态。
using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using QuotaLens.App.Services;
using QuotaLens.Core.Models;
using QuotaLens.Core.Services;

namespace QuotaLens.App.ViewModels;

/// <summary>
/// 聚合全部服务商快照、刷新状态与快捷操作命令。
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
    private string _lastUpdatedText = "--:--";

    [ObservableProperty]
    private bool _isEmpty = true;

    [ObservableProperty]
    private string _compactStripText = "AI --";

    [ObservableProperty]
    private bool _hasUpdate;

    [ObservableProperty]
    private string? _availableUpdateTag;

    /// <summary>
    /// 供所有桌面形态复用的服务商卡片集合。
    /// </summary>
    public ObservableCollection<QuotaCardViewModel> Cards { get; } = [];

    /// <summary>
    /// 初始化主视图模型。
    /// </summary>
    /// <remarks>
    /// Parameters
    /// ----------
    /// loc : LocalizationService
    ///     本地化服务。
    /// refreshAction : Func&lt;Task&gt;
    ///     触发全量刷新的异步委托。
    /// openSettingsAction : Action
    ///     打开设置窗口的委托。
    /// </remarks>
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
    /// 接收一条最新快照并重建卡片展示列表。
    /// </summary>
    /// <remarks>
    /// Parameters
    /// ----------
    /// snapshot : QuotaSnapshot
    ///     最新更新的服务商快照。
    /// settings : AppSettings
    ///     当前应用设置，用于过滤已禁用的服务商。
    /// </remarks>
    public void UpsertSnapshot(QuotaSnapshot snapshot, AppSettings settings)
    {
        _snapshots[snapshot.ProviderId] = snapshot;
        RebuildCards(settings);
    }

    /// <summary>
    /// 按当前配置与语言重新计算所有卡片及倒计时文本。
    /// </summary>
    /// <remarks>
    /// Parameters
    /// ----------
    /// settings : AppSettings
    ///     当前应用设置。
    /// </remarks>
    public void RebuildCards(AppSettings settings)
    {
        var nowUtc = DateTimeOffset.UtcNow;
        var visible = _snapshots.Values
            .Where(s => s.IsDemoData
                ? settings.EnableDemoProviders
                : settings.EnabledProviders.Contains(s.ProviderId))
            .OrderBy(s => s.IsDemoData ? 1 : 0)
            .ThenBy(s => s.ProviderId, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        var recommended = QuotaPaceCalculator.RecommendBestAccount(visible);

        Cards.Clear();
        foreach (var snap in visible)
        {
            var isRec = recommended is not null
                && visible.Count(v => v.Status == ProviderFetchStatus.Ok && !v.IsDemoData) >= 2
                && string.Equals(snap.ProviderId, recommended.ProviderId, StringComparison.OrdinalIgnoreCase);
            Cards.Add(new QuotaCardViewModel(snap, _loc, nowUtc, isRec));
        }

        IsEmpty = Cards.Count == 0;
        if (visible.Length > 0)
        {
            var latest = visible.Max(v => v.FetchedAtUtc).ToLocalTime();
            LastUpdatedText = latest.ToString("HH:mm", CultureInfo.InvariantCulture);
        }

        CompactStripText = Cards.Count == 0
            ? "AI --"
            : string.Join("  ·  ", Cards.Take(3).Select(c => c.CompactSummary));
    }

    /// <summary>
    /// 获取托盘图标应显示的全局最紧缺剩余百分比与悬停摘要。
    /// </summary>
    /// <remarks>
    /// Returns
    /// -------
    /// (double? RemainingPercent, string Tooltip)
    ///     供 TrayIconHost 直接渲染的百分比与提示文本。
    /// </remarks>
    public (double? RemainingPercent, string Tooltip) GetTraySummary()
    {
        var healthy = _snapshots.Values.Where(s => s.Status == ProviderFetchStatus.Ok).ToArray();
        if (healthy.Length == 0)
        {
            return (null, $"QuotaLens · {_loc.GetString("StatusMissingCredentials")}");
        }

        var criticalSnap = healthy
            .Select(s => new { s, Rem = s.GetMostCriticalMeter()?.RemainingPercent })
            .Where(x => x.Rem is not null)
            .OrderBy(x => x.Rem)
            .FirstOrDefault();

        var lines = healthy
            .Take(3)
            .Select(s =>
            {
                var rem = s.GetMostCriticalMeter()?.RemainingPercent;
                return rem is { } p ? $"{s.DisplayName.Split(' ')[0]} {p:0}%" : s.DisplayName.Split(' ')[0];
            });

        return (criticalSnap?.Rem, $"QuotaLens: {string.Join(" | ", lines)}");
    }

    /// <summary>
    /// 更新界面与角标的可用新版本提醒状态。
    /// </summary>
    /// <remarks>
    /// Parameters
    /// ----------
    /// tagName : string?
    ///     发现的新版本标签；传入 null 表示无更新。
    /// </remarks>
    public void SetAvailableUpdate(string? tagName)
    {
        AvailableUpdateTag = tagName;
        HasUpdate = !string.IsNullOrWhiteSpace(tagName);
    }

    /// <summary>
    /// 手动刷新全部已启用的服务商。
    /// </summary>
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

    /// <summary>
    /// 打开设置中心窗口。
    /// </summary>
    [RelayCommand]
    private void OpenSettings()
    {
        _openSettingsAction();
    }
}
