// 提醒评估器，带冷却去重逻辑，支持低额度、临重置闲置浪费与凭据失效三类通知。
using System.Collections.Concurrent;
using QuotaLens.Core.Models;

namespace QuotaLens.Core.Services;

/// <summary>
/// 依据最新配额快照与用户阈值生成待触发的提醒事件。
/// </summary>
/// <remarks>
/// Attributes
/// ----------
/// _lastAlertTimes : ConcurrentDictionary&lt;string, DateTimeOffset&gt;
///     记录各告警键上次触发的时间，用于冷却防抖。
/// _cooldown : TimeSpan
///     同一告警键两次触发之间的最小冷却间隔。
/// </remarks>
public sealed class AlertEvaluator
{
    private readonly ConcurrentDictionary<string, DateTimeOffset> _lastAlertTimes = new(StringComparer.Ordinal);
    private readonly TimeSpan _cooldown;

    /// <summary>
    /// 初始化提醒评估器。
    /// </summary>
    /// <remarks>
    /// Parameters
    /// ----------
    /// cooldown : TimeSpan?
    ///     同类提醒冷却时长，默认 2 小时。
    /// </remarks>
    public AlertEvaluator(TimeSpan? cooldown = null)
    {
        _cooldown = cooldown ?? TimeSpan.FromHours(2);
    }

    /// <summary>
    /// 评估单条配额快照并返回本次应发送的提醒列表。
    /// </summary>
    /// <remarks>
    /// Parameters
    /// ----------
    /// snapshot : QuotaSnapshot
    ///     最新拉取的配额快照。
    /// settings : AppSettings
    ///     当前用户设置。
    /// nowUtc : DateTimeOffset
    ///     当前 UTC 时间。
    ///
    /// Returns
    /// -------
    /// IReadOnlyList&lt;QuotaAlert&gt;
    ///     通过冷却校验的新提醒集合。
    /// </remarks>
    public IReadOnlyList<QuotaAlert> Evaluate(QuotaSnapshot snapshot, AppSettings settings, DateTimeOffset nowUtc)
    {
        if (!settings.EnableNotifications || snapshot.IsDemoData)
        {
            return [];
        }

        var alerts = new List<QuotaAlert>();

        if (snapshot.Status == ProviderFetchStatus.Unauthorized)
        {
            TryAdd(
                alerts,
                new QuotaAlert($"{snapshot.ProviderId}:auth", AlertKind.AuthExpired, snapshot.DisplayName),
                nowUtc);
            return alerts;
        }

        if (snapshot.Status != ProviderFetchStatus.Ok)
        {
            return alerts;
        }

        foreach (var meter in snapshot.Meters)
        {
            if (meter.IsUnlimited || meter.RemainingPercent is not { } remaining)
            {
                continue;
            }

            if (remaining <= settings.LowQuotaThresholdPercent)
            {
                TryAdd(
                    alerts,
                    new QuotaAlert(
                        $"{snapshot.ProviderId}:{meter.Id}:low",
                        AlertKind.LowQuota,
                        snapshot.DisplayName,
                        meter.Label,
                        remaining),
                    nowUtc);
            }

            if (meter.ResetAtUtc is { } resetAt)
            {
                var untilReset = resetAt - nowUtc;
                if (untilReset > TimeSpan.Zero
                    && untilReset.TotalHours <= settings.IdleResetReminderHours
                    && remaining >= settings.IdleResetMinRemainingPercent)
                {
                    TryAdd(
                        alerts,
                        new QuotaAlert(
                            $"{snapshot.ProviderId}:{meter.Id}:idle",
                            AlertKind.IdleResetWaste,
                            snapshot.DisplayName,
                            meter.Label,
                            remaining,
                            untilReset),
                        nowUtc);
                }
            }
        }

        return alerts;
    }

    private void TryAdd(List<QuotaAlert> alerts, QuotaAlert alert, DateTimeOffset nowUtc)
    {
        if (_lastAlertTimes.TryGetValue(alert.Key, out var last) && nowUtc - last < _cooldown)
        {
            return;
        }

        _lastAlertTimes[alert.Key] = nowUtc;
        alerts.Add(alert);
    }
}
