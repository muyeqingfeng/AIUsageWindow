// 服务商配额快照模型，支持多账号键、本地化状态消息键与诊断耗时记录。
namespace QuotaLens.Core.Models;

/// <summary>
/// 表示某个 AI 服务商账号在一次拉取后的完整配额快照。
/// </summary>
/// <remarks>
/// Attributes
/// ----------
/// ProviderId : string
///     服务商唯一标识（如 chatgpt、gemini、deepseek）。
/// DisplayName : string
///     界面展示名称。
/// AccountLabel : string?
///     脱敏后的账号标签，禁止存放明文凭据。
/// PlanName : string?
///     订阅等级或套餐名称（如 Plus、Pro、Team）。
/// Status : ProviderFetchStatus
///     本次采集状态。
/// StatusMessageKey : string?
///     面向本地化资源字典的状态说明键。
/// StatusDetail : string?
///     附加的脱敏诊断详情（如 HTTP 状态码）。
/// SourceChannel : string?
///     实际命中的数据采集通道名称。
/// FetchedAtUtc : DateTimeOffset
///     本次快照采集完成的 UTC 时间。
/// FetchDurationMs : long
///     本次采集耗时（毫秒），用于诊断面板。
/// NextRetryAtUtc : DateTimeOffset?
///     若采集失败，调度器计划的下次重试 UTC 时间。
/// Meters : IReadOnlyList&lt;QuotaMeter&gt;
///     该账号下的全部配额指标列表。
/// IsDemoData : bool
///     是否为本地演示用模拟数据。
/// AccentColorHex : string
///     服务商主题色（十六进制 RGB 字符串）。
/// </remarks>
public sealed record QuotaSnapshot
{
    public required string ProviderId { get; init; }

    public required string DisplayName { get; init; }

    public string? AccountLabel { get; init; }

    public string? PlanName { get; init; }

    public required ProviderFetchStatus Status { get; init; }

    public string? StatusMessageKey { get; init; }

    public string? StatusDetail { get; init; }

    public string? SourceChannel { get; init; }

    public required DateTimeOffset FetchedAtUtc { get; init; }

    public long FetchDurationMs { get; init; }

    public DateTimeOffset? NextRetryAtUtc { get; init; }

    public IReadOnlyList<QuotaMeter> Meters { get; init; } = [];

    public bool IsDemoData { get; init; }

    public string AccentColorHex { get; init; } = "#38BDF8";

    /// <summary>
    /// 计算用于多账号区分的唯一账户键。
    /// </summary>
    /// <remarks>
    /// Returns
    /// -------
    /// string
    ///     形如 ProviderId:AccountLabel 的稳定键。
    /// </remarks>
    public string AccountKey =>
        string.IsNullOrWhiteSpace(AccountLabel)
            ? ProviderId
            : $"{ProviderId}:{AccountLabel}";

    /// <summary>
    /// 选取当前最紧缺（已用比例最高）的限额指标，供托盘环与任务栏紧凑显示。
    /// </summary>
    /// <remarks>
    /// Returns
    /// -------
    /// QuotaMeter?
    ///     已用百分比最高的指标；若无带百分比的指标则返回首项或 null。
    /// </remarks>
    public QuotaMeter? GetMostCriticalMeter()
    {
        if (Meters.Count == 0)
        {
            return null;
        }

        return Meters
            .OrderByDescending(m => m.UsedPercent ?? -1.0)
            .First();
    }
}
