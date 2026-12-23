// 服务商卡片与单项配额指标视图模型，支持中英文动态重算与进度条时间刻度线。
using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows.Media;
using QuotaLens.App.Services;
using QuotaLens.Core.Models;
using QuotaLens.Core.Services;

namespace QuotaLens.App.ViewModels;

/// <summary>
/// 供进度条与时间刻度线复用的百分比宽度换算器。
/// </summary>
public sealed class PercentToWidthConverter : System.Windows.Data.IMultiValueConverter
{
    /// <summary>
    /// 按容器宽度与百分比（0 到 100）计算像素宽度。
    /// </summary>
    /// <remarks>
    /// Parameters
    /// ----------
    /// values : object[]
    ///     依次为容器实际宽度与百分比数值。
    /// targetType : Type
    ///     目标类型。
    /// parameter : object
    ///     附加参数（未使用）。
    /// culture : CultureInfo
    ///     区域信息。
    ///
    /// Returns
    /// -------
    /// object
    ///     对应的像素宽度值。
    /// </remarks>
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

    /// <summary>
    /// 不支持反向绑定转换。
    /// </summary>
    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture)
    {
        throw new NotSupportedException();
    }
}

/// <summary>
/// 供时间刻度线按百分比定位水平偏移量的换算器。
/// </summary>
public sealed class PercentToMarginConverter : System.Windows.Data.IMultiValueConverter
{
    /// <summary>
    /// 计算垂直刻度线的左外边距。
    /// </summary>
    public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
    {
        if (values.Length < 2
            || values[0] is not double width
            || double.IsNaN(width)
            || width <= 0)
        {
            return new System.Windows.Thickness(0);
        }

        var pct = values[1] is double d ? d : 0.0;
        var left = Math.Clamp(width * Math.Clamp(pct, 0.0, 100.0) / 100.0, 0.0, width);
        return new System.Windows.Thickness(left, 0, 0, 0);
    }

    /// <summary>
    /// 不支持反向绑定转换。
    /// </summary>
    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture)
    {
        throw new NotSupportedException();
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
    /// <remarks>
    /// Parameters
    /// ----------
    /// meter : QuotaMeter
    ///     核心配额指标。
    /// loc : LocalizationService
    ///     本地化服务。
    /// nowUtc : DateTimeOffset
    ///     当前 UTC 时间。
    /// </remarks>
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
    /// <remarks>
    /// Parameters
    /// ----------
    /// snapshot : QuotaSnapshot
    ///     核心配额快照。
    /// loc : LocalizationService
    ///     本地化服务。
    /// nowUtc : DateTimeOffset
    ///     当前 UTC 时间。
    /// isRecommended : bool
    ///     是否为当前多平台中推荐优先使用的账号。
    /// </remarks>
    public QuotaCardViewModel(
        QuotaSnapshot snapshot,
        LocalizationService loc,
        DateTimeOffset nowUtc,
        bool isRecommended)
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

        StatusDetail = snapshot.StatusDetail;
        HasDetail = !string.IsNullOrWhiteSpace(StatusDetail);

        var critical = snapshot.GetMostCriticalMeter();
        CompactSummary = IsHealthy && critical?.RemainingPercent is { } rem
            ? $"{ShortName(snapshot.DisplayName)} {rem:0}%"
            : $"{ShortName(snapshot.DisplayName)} --";

        var distinctGroups = snapshot.Meters
            .Select(m => m.GroupName)
            .Where(g => !string.IsNullOrWhiteSpace(g))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Count();
        var showGroupHeaders = distinctGroups >= 2;
        var lastGroup = string.Empty;
        var meterItems = new List<QuotaMeterItemViewModel>(snapshot.Meters.Count);
        foreach (var meter in snapshot.Meters)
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

    public string CompactSummary { get; }

    public Brush AccentBrush { get; }

    public ObservableCollection<QuotaMeterItemViewModel> Meters { get; }

    private static string ShortName(string displayName)
    {
        if (displayName.StartsWith("ChatGPT", StringComparison.OrdinalIgnoreCase))
        {
            return "GPT";
        }

        if (displayName.StartsWith("Gemini", StringComparison.OrdinalIgnoreCase))
        {
            return "GEM";
        }

        if (displayName.StartsWith("Claude", StringComparison.OrdinalIgnoreCase))
        {
            return "CLD";
        }

        if (displayName.StartsWith("DeepSeek", StringComparison.OrdinalIgnoreCase))
        {
            return "DS";
        }

        if (displayName.StartsWith("GLM", StringComparison.OrdinalIgnoreCase))
        {
            return "GLM";
        }

        return displayName.Length > 4 ? displayName[..4].ToUpperInvariant() : displayName.ToUpperInvariant();
    }
}
