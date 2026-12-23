// 服务商卡片、任务栏微型项与诊断条目视图模型，支持中英文动态重算与圆弧进度路径。
using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using QuotaLens.App.Services;
using QuotaLens.Core.Models;
using QuotaLens.Core.Services;

namespace QuotaLens.App.ViewModels;

/// <summary>
/// 供进度条复用的百分比宽度换算器。
/// </summary>
public sealed class PercentToWidthConverter : System.Windows.Data.IMultiValueConverter
{
    /// <inheritdoc />
    public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
    {
        if (values.Length < 2
            || values[0] is not double width
            || double.IsNaN(width)
            || width <= 0)
        {
            return 0.0;
        }

        var pct = values[1] switch
        {
            double d => d,
            float f => f,
            int i => i,
            _ => 0.0,
        };

        return Math.Clamp(width * Math.Clamp(pct, 0.0, 100.0) / 100.0, 0.0, width);
    }

    /// <inheritdoc />
    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>
/// 供余量高亮尾段按百分比定位水平偏移量的换算器。
/// </summary>
public sealed class PercentToMarginConverter : System.Windows.Data.IMultiValueConverter
{
    /// <inheritdoc />
    public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
    {
        if (values.Length < 2
            || values[0] is not double width
            || double.IsNaN(width)
            || width <= 0)
        {
            return new Thickness(0);
        }

        var pct = values[1] is double d ? d : 0.0;
        var left = Math.Clamp(width * Math.Clamp(pct, 0.0, 100.0) / 100.0, 0.0, width);
        return new Thickness(left, 0, 0, 0);
    }

    /// <inheritdoc />
    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>
/// 供任务栏三种透明风格共享的微型指标模型（支持原地增量更新避免刷新闪烁）。
/// </summary>
public sealed class TaskbarStripItemViewModel : ObservableObject
{
    private string _shortName = string.Empty;
    private string _tinyLetter = "A";
    private string _percentText = "--";
    private double _remainingPercent;
    private double _barWidth;
    private Brush _accentBrush = Brushes.Transparent;
    private Geometry _ringGeometry = Geometry.Empty;
    private string _lastDisplayName = string.Empty;
    private string _lastAccentHex = string.Empty;
    private double? _lastRemainingPercent;
    private bool _initialized;

    /// <summary>
    /// 基于服务商快照构建任务栏紧凑展示项。
    /// </summary>
    /// <remarks>
    /// Parameters
    /// ----------
    /// snapshot : QuotaSnapshot
    ///     服务商最新配额快照。
    /// </remarks>
    public TaskbarStripItemViewModel(QuotaSnapshot snapshot)
    {
        UpdateFrom(snapshot);
    }

    public string ShortName => _shortName;

    public string TinyLetter => _tinyLetter;

    public string PercentText => _percentText;

    public double RemainingPercent => _remainingPercent;

    public double BarWidth => _barWidth;

    public Brush AccentBrush => _accentBrush;

    public Geometry RingGeometry => _ringGeometry;

    /// <summary>
    /// 使用最新快照原地更新可见字段，未变化属性不触发通知与图形重建。
    /// </summary>
    /// <remarks>
    /// Parameters
    /// ----------
    /// snapshot : QuotaSnapshot
    ///     目标服务商配额快照。
    /// </remarks>
    public void UpdateFrom(QuotaSnapshot snapshot)
    {
        if (!string.Equals(_lastDisplayName, snapshot.DisplayName, StringComparison.Ordinal))
        {
            _lastDisplayName = snapshot.DisplayName;
            var shortName = QuotaCardViewModel.GetShortName(snapshot.DisplayName);
            var tiny = shortName.Length > 0 ? shortName[..1] : "A";
            SetProperty(ref _shortName, shortName, nameof(ShortName));
            SetProperty(ref _tinyLetter, tiny, nameof(TinyLetter));
        }

        if (!string.Equals(_lastAccentHex, snapshot.AccentColorHex, StringComparison.OrdinalIgnoreCase))
        {
            _lastAccentHex = snapshot.AccentColorHex;
            SetProperty(
                ref _accentBrush,
                QuotaMeterItemViewModel.CreateFrozenBrush(snapshot.AccentColorHex),
                nameof(AccentBrush));
        }

        var critical = snapshot.Status == ProviderFetchStatus.Ok ? snapshot.GetMostCriticalMeter() : null;
        var rem = critical?.RemainingPercent;
        var sameMetric = _initialized
            && ((rem is null && _lastRemainingPercent is null)
                || (rem is { } a && _lastRemainingPercent is { } b && Math.Abs(a - b) < 0.05));
        if (sameMetric)
        {
            return;
        }

        _initialized = true;
        _lastRemainingPercent = rem;
        var nextPct = rem ?? 0.0;
        var nextText = rem is { } p ? $"{p:0}%" : "--";
        var nextBarWidth = Math.Clamp(44.0 * nextPct / 100.0, 0.0, 44.0);
        SetProperty(ref _remainingPercent, nextPct, nameof(RemainingPercent));
        SetProperty(ref _percentText, nextText, nameof(PercentText));
        SetProperty(ref _barWidth, nextBarWidth, nameof(BarWidth));
        SetProperty(
            ref _ringGeometry,
            BuildArcGeometry(center: 8.5, radius: 6.5, percent: nextPct),
            nameof(RingGeometry));
    }

    private static Geometry BuildArcGeometry(double center, double radius, double percent)
    {
        var clamped = Math.Clamp(percent, 0.0, 100.0);
        if (clamped <= 0.5)
        {
            return Geometry.Empty;
        }

        if (clamped >= 99.5)
        {
            var full = new EllipseGeometry(new Point(center, center), radius, radius);
            full.Freeze();
            return full;
        }

        var angleRad = (clamped / 100.0 * 360.0 - 90.0) * Math.PI / 180.0;
        var start = new Point(center, center - radius);
        var end = new Point(center + radius * Math.Cos(angleRad), center + radius * Math.Sin(angleRad));

        var geometry = new StreamGeometry();
        using (var ctx = geometry.Open())
        {
            ctx.BeginFigure(start, isFilled: false, isClosed: false);
            ctx.ArcTo(
                end,
                new Size(radius, radius),
                rotationAngle: 0,
                isLargeArc: clamped > 50.0,
                sweepDirection: SweepDirection.Clockwise,
                isStroked: true,
                isSmoothJoin: true);
        }

        geometry.Freeze();
        return geometry;
    }
}

/// <summary>
/// 单个配额指标行视图模型。
/// </summary>
public sealed class QuotaMeterItemViewModel
{
    /// <summary>
    /// 基于领域指标与当前时间构建展示模型。
    /// </summary>
    public QuotaMeterItemViewModel(
        QuotaMeter meter,
        LocalizationService loc,
        DateTimeOffset nowUtc,
        string? groupHeader = null)
    {
        Label = LocalizeLabel(meter.Label, loc.IsChinese);
        GroupTag = meter.GroupName;
        GroupHeader = groupHeader;
        ShowGroupHeader = !string.IsNullOrWhiteSpace(groupHeader);
        UsedPercent = meter.UsedPercent ?? 0.0;
        RemainingPercent = meter.RemainingPercent ?? 0.0;
        HasPercent = meter.UsedPercent is not null && !meter.IsUnlimited;

        var elapsed = QuotaPaceCalculator.CalculateElapsedPercent(meter, nowUtc);
        ElapsedPercent = elapsed ?? 0.0;
        HasTimeMarker = elapsed is not null;
        // 统一按“剩余”视角映射缺口与余量透明分段，无需竖线即可直观读懂
        RemainingTimePercent = elapsed is { } e ? Math.Clamp(100.0 - e, 0.0, 100.0) : 0.0;
        HasGapOverlay = HasTimeMarker && RemainingTimePercent > RemainingPercent + 0.5;
        GapEndPercent = HasGapOverlay ? RemainingTimePercent : 0.0;
        HasSurplusOverlay = HasTimeMarker && RemainingPercent > RemainingTimePercent + 0.5;
        SurplusStartPercent = HasSurplusOverlay ? RemainingTimePercent : 0.0;
        SurplusWidthPercent = HasSurplusOverlay ? Math.Max(0.0, RemainingPercent - RemainingTimePercent) : 0.0;
        BarTooltip = BuildBarTooltip(HasTimeMarker, RemainingPercent, RemainingTimePercent, loc.IsChinese);

        var pace = QuotaPaceCalculator.EvaluatePace(meter, nowUtc);
        PaceText = pace switch
        {
            QuotaPaceLevel.Comfortable => loc.GetString("PaceComfortable"),
            QuotaPaceLevel.OnPace => loc.GetString("PaceOnPace"),
            QuotaPaceLevel.Fast => loc.GetString("PaceFast"),
            QuotaPaceLevel.Exhausted => loc.GetString("PaceExhausted"),
            _ => loc.GetString("PaceUnknown"),
        };

        BarBrush = CreateFrozenBrush(pace switch
        {
            QuotaPaceLevel.Exhausted => "#EF4444",
            QuotaPaceLevel.Fast => "#F59E0B",
            QuotaPaceLevel.OnPace => "#38BDF8",
            QuotaPaceLevel.Comfortable => "#22C55E",
            _ => "#818CF8",
        });

        PaceBgBrush = CreateFrozenBrush(pace switch
        {
            QuotaPaceLevel.Exhausted => "#33EF4444",
            QuotaPaceLevel.Fast => "#33F59E0B",
            QuotaPaceLevel.OnPace => "#3338BDF8",
            QuotaPaceLevel.Comfortable => "#3322C55E",
            _ => "#33818CF8",
        });

        ValueText = meter.IsUnlimited
            ? loc.GetString("Unlimited")
            : meter.Kind == QuotaMeterKind.CreditBalance && meter.BalanceAmount is { } amount
                ? $"{amount:0.##} {meter.BalanceUnit}".Trim()
                : $"{RemainingPercent:0}% {loc.GetString("LabelRemaining")}";

        if (meter.ResetAtUtc is { } resetAt)
        {
            var remaining = resetAt - nowUtc;
            ResetText = $"{loc.GetString("LabelResetIn")} {QuotaPaceCalculator.FormatCompactDuration(remaining, loc.IsChinese)}";
        }
        else
        {
            ResetText = string.Empty;
        }

        var eta = QuotaPaceCalculator.EstimateTimeToExhaustion(meter, nowUtc);
        EtaText = eta is { } etaSpan
            ? $"{loc.GetString("LabelEtaEmpty")} {QuotaPaceCalculator.FormatCompactDuration(etaSpan, loc.IsChinese)}"
            : string.Empty;

        HasSubInfo = !string.IsNullOrEmpty(ResetText) || !string.IsNullOrEmpty(EtaText);
    }

    public string Label { get; }

    public string? GroupTag { get; }

    public string? GroupHeader { get; }

    public bool ShowGroupHeader { get; }

    public double UsedPercent { get; }

    public double RemainingPercent { get; }

    public bool HasPercent { get; }

    public double ElapsedPercent { get; }

    public double RemainingTimePercent { get; }

    public bool HasTimeMarker { get; }

    public bool HasGapOverlay { get; }

    public double GapEndPercent { get; }

    public bool HasSurplusOverlay { get; }

    public double SurplusStartPercent { get; }

    public double SurplusWidthPercent { get; }

    public string? BarTooltip { get; }

    public string ValueText { get; }

    public string PaceText { get; }

    public string ResetText { get; }

    public string EtaText { get; }

    public bool HasEta => !string.IsNullOrEmpty(EtaText);

    public bool HasSubInfo { get; }

    public Brush BarBrush { get; }

    public Brush PaceBgBrush { get; }

    private static string? BuildBarTooltip(bool hasTime, double remainingQuota, double remainingTime, bool isChinese)
    {
        if (!hasTime)
        {
            return null;
        }

        var diff = Math.Round(remainingQuota - remainingTime);
        if (diff > 0)
        {
            return isChinese
                ? $"剩余额度 {remainingQuota:0}% · 剩余时间 {remainingTime:0}%（高于基准 {diff:0}%，柔和亮段为安全余量）"
                : $"Quota left {remainingQuota:0}% · Time left {remainingTime:0}% ({diff:0}% ahead, soft highlight shows surplus)";
        }

        if (diff < 0)
        {
            return isChinese
                ? $"剩余额度 {remainingQuota:0}% · 剩余时间 {remainingTime:0}%（低于基准 {Math.Abs(diff):0}%，半透明红段为缺口）"
                : $"Quota left {remainingQuota:0}% · Time left {remainingTime:0}% ({Math.Abs(diff):0}% behind, translucent red shows deficit)";
        }

        return isChinese
            ? $"剩余额度 {remainingQuota:0}% · 剩余时间 {remainingTime:0}%（与匀速节奏基本一致）"
            : $"Quota left {remainingQuota:0}% · Time left {remainingTime:0}% (right on even pace)";
    }

    private static string LocalizeLabel(string raw, bool isChinese)
    {
        if (!isChinese)
        {
            return raw;
        }

        return raw switch
        {
            "Weekly" => "周限额",
            "5h" => "5h 窗口",
            "24h" => "24h 窗口",
            "Balance" => "余额",
            "Credits" => "额度点数",
            "Primary" => "主窗口",
            "Secondary" => "次窗口",
            _ => raw,
        };
    }

    internal static SolidColorBrush CreateFrozenBrush(string hex)
    {
        var color = (Color)ColorConverter.ConvertFromString(hex);
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }
}

/// <summary>
/// 单个 AI 服务商配额卡片视图模型。
/// </summary>
public sealed class QuotaCardViewModel
{
    /// <summary>
    /// 基于配额快照构造服务商卡片视图模型。
    /// </summary>
    public QuotaCardViewModel(
        QuotaSnapshot snapshot,
        LocalizationService loc,
        DateTimeOffset nowUtc,
        bool isRecommended,
        bool showZeroCredits)
    {
        ProviderId = snapshot.ProviderId;
        DisplayName = snapshot.DisplayName;
        PlanName = snapshot.PlanName;
        IsDemoData = snapshot.IsDemoData;
        IsRecommended = isRecommended;
        IsHealthy = snapshot.Status == ProviderFetchStatus.Ok;
        AccentBrush = QuotaMeterItemViewModel.CreateFrozenBrush(snapshot.AccentColorHex);
        SourceChannel = snapshot.SourceChannel;

        StatusText = snapshot.Status switch
        {
            ProviderFetchStatus.Ok => loc.GetString("StatusOk"),
            ProviderFetchStatus.MissingCredentials => loc.GetString("StatusMissingCredentials"),
            ProviderFetchStatus.Unauthorized => loc.GetString("StatusUnauthorized"),
            ProviderFetchStatus.RateLimited => loc.GetString("StatusRateLimited"),
            ProviderFetchStatus.NetworkError => loc.GetString("StatusNetworkError"),
            ProviderFetchStatus.ParseError => loc.GetString("StatusParseError"),
            ProviderFetchStatus.Unavailable => loc.GetString("StatusUnavailable"),
            _ => loc.GetString("StatusPending"),
        };

        StatusDetail = !string.IsNullOrWhiteSpace(snapshot.StatusMessageKey)
            ? loc.GetString(snapshot.StatusMessageKey)
            : snapshot.StatusDetail;
        HasDetail = !string.IsNullOrWhiteSpace(StatusDetail);

        var filteredMeters = snapshot.Meters
            .Where(m => showZeroCredits
                || m.Kind != QuotaMeterKind.CreditBalance
                || m.IsUnlimited
                || (m.BalanceAmount ?? 0m) != 0m
                || !string.Equals(m.Id, "credits", StringComparison.OrdinalIgnoreCase))
            .ToArray();

        var distinctGroups = filteredMeters
            .Select(m => m.GroupName)
            .Where(g => !string.IsNullOrWhiteSpace(g))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Count();
        var showGroupHeaders = distinctGroups >= 2;
        var lastGroup = string.Empty;
        var meterItems = new List<QuotaMeterItemViewModel>(filteredMeters.Length);
        foreach (var meter in filteredMeters)
        {
            string? header = null;
            if (showGroupHeaders
                && !string.IsNullOrWhiteSpace(meter.GroupName)
                && !string.Equals(meter.GroupName, lastGroup, StringComparison.OrdinalIgnoreCase))
            {
                header = meter.GroupName;
                lastGroup = meter.GroupName;
            }

            meterItems.Add(new QuotaMeterItemViewModel(meter, loc, nowUtc, header));
        }

        Meters = new ObservableCollection<QuotaMeterItemViewModel>(meterItems);
    }

    public string ProviderId { get; }

    public string DisplayName { get; }

    public string? PlanName { get; }

    public bool HasPlan => !string.IsNullOrWhiteSpace(PlanName);

    public bool IsDemoData { get; }

    public bool IsRecommended { get; }

    public bool IsHealthy { get; }

    public string StatusText { get; }

    public string? StatusDetail { get; }

    public bool HasDetail { get; }

    public string? SourceChannel { get; }

    public Brush AccentBrush { get; }

    public ObservableCollection<QuotaMeterItemViewModel> Meters { get; }

    internal static string GetShortName(string displayName)
    {
        if (displayName.StartsWith("ChatGPT", StringComparison.OrdinalIgnoreCase)) return "GPT";
        if (displayName.StartsWith("Gemini", StringComparison.OrdinalIgnoreCase)) return "GEM";
        if (displayName.StartsWith("Claude", StringComparison.OrdinalIgnoreCase)) return "CLD";
        if (displayName.StartsWith("DeepSeek", StringComparison.OrdinalIgnoreCase)) return "DS";
        if (displayName.StartsWith("OpenRouter", StringComparison.OrdinalIgnoreCase)) return "OR";
        if (displayName.StartsWith("GLM", StringComparison.OrdinalIgnoreCase)) return "GLM";
        if (displayName.StartsWith("Kimi", StringComparison.OrdinalIgnoreCase)) return "KMI";
        return displayName.Length > 3 ? displayName[..3].ToUpperInvariant() : displayName.ToUpperInvariant();
    }
}
