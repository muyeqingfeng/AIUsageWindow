// 配额时间进度、消耗速率评估、时长格式化与多账号排序推荐计算引擎。
using QuotaLens.Core.Models;

namespace QuotaLens.Core.Services;

/// <summary>
/// 提供纯函数式的配额节奏与时间预测计算方法。
/// </summary>
public static class QuotaPaceCalculator
{
    /// <summary>
    /// 计算指定限额窗口当前已经流逝的时间百分比（0 到 100）。
    /// </summary>
    /// <remarks>
    /// Parameters
    /// ----------
    /// meter : QuotaMeter
    ///     待计算的配额指标。
    /// nowUtc : DateTimeOffset
    ///     当前 UTC 时间。
    ///
    /// Returns
    /// -------
    /// double?
    ///     窗口已过时间百分比；缺少窗口时长或重置时间时返回 null。
    /// </remarks>
    public static double? CalculateElapsedPercent(QuotaMeter meter, DateTimeOffset nowUtc)
    {
        if (meter.WindowDuration is not { } duration || duration <= TimeSpan.Zero || meter.ResetAtUtc is not { } resetAt)
        {
            return null;
        }

        var remaining = resetAt - nowUtc;
        if (remaining <= TimeSpan.Zero)
        {
            return 100.0;
        }

        if (remaining >= duration)
        {
            return 0.0;
        }

        var elapsedRatio = 1.0 - (remaining.TotalSeconds / duration.TotalSeconds);
        return Math.Clamp(elapsedRatio * 100.0, 0.0, 100.0);
    }

    /// <summary>
    /// 结合已用百分比与时间进度评估当前消耗节奏。
    /// </summary>
    /// <remarks>
    /// Parameters
    /// ----------
    /// meter : QuotaMeter
    ///     待评估的配额指标。
    /// nowUtc : DateTimeOffset
    ///     当前 UTC 时间。
    ///
    /// Returns
    /// -------
    /// QuotaPaceLevel
    ///     对应的消耗节奏等级。
    /// </remarks>
    public static QuotaPaceLevel EvaluatePace(QuotaMeter meter, DateTimeOffset nowUtc)
    {
        if (meter.IsUnlimited || meter.UsedPercent is not { } used)
        {
            return QuotaPaceLevel.Unknown;
        }

        if (used >= 99.5)
        {
            return QuotaPaceLevel.Exhausted;
        }

        var elapsed = CalculateElapsedPercent(meter, nowUtc);
        if (elapsed is not { } elapsedPct)
        {
            return used switch
            {
                >= 80.0 => QuotaPaceLevel.Fast,
                >= 40.0 => QuotaPaceLevel.OnPace,
                _ => QuotaPaceLevel.Comfortable,
            };
        }

        // 以 15% 偏差容忍区间区分过快、稳健与富余
        var delta = used - elapsedPct;
        return delta switch
        {
            >= 15.0 => QuotaPaceLevel.Fast,
            <= -15.0 => QuotaPaceLevel.Comfortable,
            _ => QuotaPaceLevel.OnPace,
        };
    }

    /// <summary>
    /// 按当前消耗速度估算在窗口重置前还需多久会耗尽额度。
    /// </summary>
    /// <remarks>
    /// Parameters
    /// ----------
    /// meter : QuotaMeter
    ///     待预测的配额指标。
    /// nowUtc : DateTimeOffset
    ///     当前 UTC 时间。
    ///
    /// Returns
    /// -------
    /// TimeSpan?
    ///     若预计在重置前见底则返回预计剩余时长；否则返回 null。
    /// </remarks>
    public static TimeSpan? EstimateTimeToExhaustion(QuotaMeter meter, DateTimeOffset nowUtc)
    {
        if (meter.UsedPercent is not { } used || used <= 0.5 || used >= 100.0)
        {
            return null;
        }

        if (meter.WindowDuration is not { } duration || duration <= TimeSpan.Zero || meter.ResetAtUtc is not { } resetAt)
        {
            return null;
        }

        var remainingTime = resetAt - nowUtc;
        if (remainingTime <= TimeSpan.Zero)
        {
            return null;
        }

        var elapsedPercent = CalculateElapsedPercent(meter, nowUtc);
        // 样本窗口过短时线性外推噪声过大
        if (elapsedPercent is not { } pct || pct < 2.0)
        {
            return null;
        }

        var elapsedSeconds = duration.TotalSeconds * (pct / 100.0);
        var ratePerSecond = used / elapsedSeconds;
        if (ratePerSecond <= 0)
        {
            return null;
        }

        var secondsToEmpty = (100.0 - used) / ratePerSecond;
        if (secondsToEmpty >= remainingTime.TotalSeconds)
        {
            return null;
        }

        return TimeSpan.FromSeconds(Math.Max(0, secondsToEmpty));
    }

    /// <summary>
    /// 将时间间隔格式化为紧凑的中英文可读倒计时文本。
    /// </summary>
    /// <remarks>
    /// Parameters
    /// ----------
    /// duration : TimeSpan
    ///     待格式化的时长。
    /// isChinese : bool
    ///     是否输出中文单位。
    ///
    /// Returns
    /// -------
    /// string
    ///     紧凑时长字符串（如“4d 16h”、“2h 15m”或“即将重置”）。
    /// </remarks>
    public static string FormatCompactDuration(TimeSpan duration, bool isChinese)
    {
        if (duration <= TimeSpan.Zero)
        {
            return isChinese ? "即将" : "now";
        }

        if (duration.TotalDays >= 1.0)
        {
            var days = (int)duration.TotalDays;
            var hours = duration.Hours;
            return isChinese ? $"{days}天{hours}小时" : $"{days}d {hours}h";
        }

        if (duration.TotalHours >= 1.0)
        {
            var hours = (int)duration.TotalHours;
            var minutes = duration.Minutes;
            return isChinese ? $"{hours}小时{minutes}分" : $"{hours}h {minutes}m";
        }

        var mins = Math.Max(1, (int)Math.Ceiling(duration.TotalMinutes));
        return isChinese ? $"{mins}分" : $"{mins}m";
    }

    /// <summary>
    /// 在多个可用快照中推荐当前剩余额度最充裕的账号。
    /// </summary>
    /// <remarks>
    /// Parameters
    /// ----------
    /// snapshots : IEnumerable&lt;QuotaSnapshot&gt;
    ///     候选服务商快照集合。
    ///
    /// Returns
    /// -------
    /// QuotaSnapshot?
    ///     最值得优先使用的账号快照；无可用快照时返回 null。
    /// </remarks>
    public static QuotaSnapshot? RecommendBestAccount(IEnumerable<QuotaSnapshot> snapshots)
    {
        return snapshots
            .Where(s => s.Status == ProviderFetchStatus.Ok && !s.IsDemoData)
            .Select(s => new { Snapshot = s, Critical = s.GetMostCriticalMeter()?.RemainingPercent ?? -1.0 })
            .Where(x => x.Critical > 0)
            .OrderByDescending(x => x.Critical)
            .Select(x => x.Snapshot)
            .FirstOrDefault();
    }
}
