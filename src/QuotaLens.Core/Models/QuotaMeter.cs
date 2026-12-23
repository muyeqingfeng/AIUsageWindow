// 单项配额指标模型，统一表达滚动窗口、固定周期、余额与速率限制。
namespace QuotaLens.Core.Models;

/// <summary>
/// 描述某服务商下的单个配额窗口或余额指标。
/// </summary>
/// <remarks>
/// Attributes
/// ----------
/// Id : string
///     指标在当前服务商快照内的唯一标识。
/// Label : string
///     指标显示名称（如“5h 窗口”或“周限额”）。
/// GroupName : string?
///     可选的模型分组名称（如“Gemini Models”）。
/// Kind : QuotaMeterKind
///     指标计量语义类型。
/// UsedPercent : double?
///     已使用百分比（0 到 100）；仅余额型且无上限时可为空。
/// WindowDuration : TimeSpan?
///     限额窗口总时长，用于计算时间进度与消耗速率。
/// ResetAtUtc : DateTimeOffset?
///     下次重置的 UTC 时间戳。
/// BalanceAmount : decimal?
///     余额型指标的当前剩余数值。
/// BalanceUnit : string?
///     余额单位符号或货币代码（如 USD、CNY）。
/// IsUnlimited : bool
///     是否为无上限额度。
/// Note : string?
///     补充说明文本（如上游返回的简短提示）。
/// </remarks>
public sealed record QuotaMeter
{
    public required string Id { get; init; }

    public required string Label { get; init; }

    public string? GroupName { get; init; }

    public required QuotaMeterKind Kind { get; init; }

    public double? UsedPercent { get; init; }

    public TimeSpan? WindowDuration { get; init; }

    public DateTimeOffset? ResetAtUtc { get; init; }

    public decimal? BalanceAmount { get; init; }

    public string? BalanceUnit { get; init; }

    public bool IsUnlimited { get; init; }

    public string? Note { get; init; }

    /// <summary>
    /// 剩余百分比（0 到 100）；无法计算时返回 null。
    /// </summary>
    /// <remarks>
    /// Returns
    /// -------
    /// double?
    ///     裁剪在 0 到 100 范围内的剩余百分比。
    /// </remarks>
    public double? RemainingPercent =>
        UsedPercent is { } used ? Math.Clamp(100.0 - used, 0.0, 100.0) : null;
}
