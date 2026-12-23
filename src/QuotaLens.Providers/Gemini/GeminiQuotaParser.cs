// Gemini / Antigravity 配额 JSON 响应解析器，支持官方 agy CLI 与 Cloud Code 内部响应两种格式。
using System.Globalization;
using System.Text.Json;
using QuotaLens.Core.Models;

namespace QuotaLens.Providers.Gemini;

/// <summary>
/// 解析 Antigravity CLI 与 Gemini CLI Cloud Code 配额 JSON 数据。
/// </summary>
public static class GeminiQuotaParser
{
    /// <summary>
    /// 解析 `agy usage --json` 输出结果为统一配额快照。
    /// </summary>
    /// <remarks>
    /// Parameters
    /// ----------
    /// json : string
    ///     agy CLI 返回的标准 JSON 文本。
    /// nowUtc : DateTimeOffset
    ///     当前 UTC 时间。
    ///
    /// Returns
    /// -------
    /// QuotaSnapshot
    ///     解析后的标准化快照；失败时封装为 ParseError/Unavailable。
    /// </remarks>
    public static QuotaSnapshot ParseAgyUsageJson(string json, DateTimeOffset nowUtc)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return BuildErrorSnapshot(ProviderFetchStatus.ParseError, "Invalid JSON root from agy CLI.", nowUtc, "Antigravity CLI");
            }

            if (TryGetString(root, "status") is { } statusText
                && !string.Equals(statusText, "SUCCESS", StringComparison.OrdinalIgnoreCase))
            {
                return BuildErrorSnapshot(
                    ProviderFetchStatus.Unavailable,
                    $"agy CLI status: {statusText}",
                    nowUtc,
                    "Antigravity CLI");
            }

            // 兼容 command.data.groups、data.groups 与顶层 groups 三种嵌套形式
            JsonElement dataNode = root;
            if (TryGetObject(root, "command", out var cmd) && TryGetObject(cmd, "data", out var cmdData))
            {
                dataNode = cmdData;
            }
            else if (TryGetObject(root, "data", out var directData))
            {
                dataNode = directData;
            }

            if (!dataNode.TryGetProperty("groups", out var groups) || groups.ValueKind != JsonValueKind.Array)
            {
                return BuildErrorSnapshot(
                    ProviderFetchStatus.ParseError,
                    "Missing quota groups in agy CLI output.",
                    nowUtc,
                    "Antigravity CLI");
            }

            var meters = new List<QuotaMeter>();
            foreach (var group in groups.EnumerateArray())
            {
                var groupName = TryGetString(group, "name") ?? "Gemini";
                if (!group.TryGetProperty("buckets", out var buckets) || buckets.ValueKind != JsonValueKind.Array)
                {
                    continue;
                }

                foreach (var bucket in buckets.EnumerateArray())
                {
                    var remainingFraction = TryGetDouble(bucket, "remaining_fraction");
                    if (remainingFraction is null)
                    {
                        continue;
                    }

                    var id = TryGetString(bucket, "id") ?? $"{groupName}-{meters.Count}";
                    var windowRaw = TryGetString(bucket, "window");
                    var nameRaw = TryGetString(bucket, "name") ?? windowRaw ?? "Quota";
                    var resetAt = TryParseTimestamp(TryGetString(bucket, "reset_time"));
                    var usedPercent = Math.Clamp((1.0 - remainingFraction.Value) * 100.0, 0.0, 100.0);

                    meters.Add(new QuotaMeter
                    {
                        Id = id,
                        Label = NormalizeWindowLabel(windowRaw, nameRaw),
                        GroupName = groupName,
                        Kind = QuotaMeterKind.RollingWindow,
                        UsedPercent = usedPercent,
                        WindowDuration = InferWindowDuration(windowRaw, nameRaw),
                        ResetAtUtc = resetAt,
                        Note = TryGetString(bucket, "description"),
                    });
                }
            }

            // 按桶 ID 去重，防止上游重复下发同一配额项
            meters = meters
                .GroupBy(m => m.Id, StringComparer.OrdinalIgnoreCase)
                .Select(g => g.First())
                .ToList();

            if (meters.Count == 0)
            {
                return BuildErrorSnapshot(
                    ProviderFetchStatus.ParseError,
                    "No valid quota buckets in agy CLI output.",
                    nowUtc,
                    "Antigravity CLI");
            }

            return new QuotaSnapshot
            {
                ProviderId = "gemini",
                DisplayName = "Gemini / Antigravity",
                PlanName = "Antigravity",
                Status = ProviderFetchStatus.Ok,
                SourceChannel = "Antigravity CLI",
                FetchedAtUtc = nowUtc,
                Meters = SortMeters(meters),
                AccentColorHex = "#4285F4",
            };
        }
        catch (JsonException ex)
        {
            return BuildErrorSnapshot(ProviderFetchStatus.ParseError, ex.Message, nowUtc, "Antigravity CLI");
        }
    }

    /// <summary>
    /// 解析 Cloud Code `v1internal:retrieveUserQuota` 响应为标准配额快照。
    /// </summary>
    /// <remarks>
    /// Parameters
    /// ----------
    /// json : string
    ///     retrieveUserQuota 返回的 JSON 字符串。
    /// planName : string?
    ///     从 loadCodeAssist 获取的可选套餐名。
    /// nowUtc : DateTimeOffset
    ///     当前 UTC 时间。
    ///
    /// Returns
    /// -------
    /// QuotaSnapshot
    ///     解析后的标准化配额快照。
    /// </remarks>
    public static QuotaSnapshot ParseCloudCodeQuotaJson(string json, string? planName, DateTimeOffset nowUtc)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (!root.TryGetProperty("buckets", out var buckets) || buckets.ValueKind != JsonValueKind.Array)
            {
                return BuildErrorSnapshot(
                    ProviderFetchStatus.ParseError,
                    "Missing buckets in Cloud Code quota response.",
                    nowUtc,
                    "Gemini CLI OAuth");
            }

            var meters = new List<QuotaMeter>();
            foreach (var bucket in buckets.EnumerateArray())
            {
                var remainingFraction = TryGetDouble(bucket, "remainingFraction");
                if (remainingFraction is null)
                {
                    continue;
                }

                var modelId = TryGetString(bucket, "modelId") ?? $"bucket-{meters.Count}";
                var resetAt = TryParseTimestamp(TryGetString(bucket, "resetTime"));
                var usedPercent = Math.Clamp((1.0 - remainingFraction.Value) * 100.0, 0.0, 100.0);

                meters.Add(new QuotaMeter
                {
                    Id = modelId,
                    Label = modelId,
                    Kind = QuotaMeterKind.RollingWindow,
                    UsedPercent = usedPercent,
                    WindowDuration = TimeSpan.FromDays(1),
                    ResetAtUtc = resetAt,
                });
            }

            if (meters.Count == 0)
            {
                return BuildErrorSnapshot(
                    ProviderFetchStatus.ParseError,
                    "No valid buckets returned by Cloud Code.",
                    nowUtc,
                    "Gemini CLI OAuth");
            }

            return new QuotaSnapshot
            {
                ProviderId = "gemini",
                DisplayName = "Gemini / Antigravity",
                PlanName = planName ?? "Gemini CLI",
                Status = ProviderFetchStatus.Ok,
                SourceChannel = "Gemini CLI OAuth",
                FetchedAtUtc = nowUtc,
                Meters = meters,
                AccentColorHex = "#4285F4",
            };
        }
        catch (JsonException ex)
        {
            return BuildErrorSnapshot(ProviderFetchStatus.ParseError, ex.Message, nowUtc, "Gemini CLI OAuth");
        }
    }

    /// <summary>
    /// 构造统一的 Gemini 错误快照。
    /// </summary>
    /// <remarks>
    /// Parameters
    /// ----------
    /// status : ProviderFetchStatus
    ///     错误状态码。
    /// detail : string
    ///     不含敏感信息的说明文本。
    /// nowUtc : DateTimeOffset
    ///     当前 UTC 时间。
    /// sourceChannel : string?
    ///     尝试的采集通道。
    ///
    /// Returns
    /// -------
    /// QuotaSnapshot
    ///     错误状态快照。
    /// </remarks>
    public static QuotaSnapshot BuildErrorSnapshot(
        ProviderFetchStatus status,
        string detail,
        DateTimeOffset nowUtc,
        string? sourceChannel = null,
        string? messageKey = null) => new()
    {
        ProviderId = "gemini",
        DisplayName = "Gemini / Antigravity",
        Status = status,
        StatusMessageKey = messageKey,
        StatusDetail = detail,
        SourceChannel = sourceChannel,
        FetchedAtUtc = nowUtc,
        AccentColorHex = "#4285F4",
    };

    private static QuotaMeter[] SortMeters(List<QuotaMeter> meters)
    {
        // 先按模型分组聚拢，再按短窗口优先排序，避免多组窗口交错混淆
        return meters
            .OrderBy(m => m.GroupName ?? string.Empty, StringComparer.OrdinalIgnoreCase)
            .ThenBy(m => m.WindowDuration ?? TimeSpan.MaxValue)
            .ThenBy(m => m.Label, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    private static string NormalizeWindowLabel(string? windowRaw, string fallbackName)
    {
        var token = (windowRaw ?? fallbackName).ToLowerInvariant();
        if (token.Contains("five", StringComparison.Ordinal) || token.Contains("5h", StringComparison.Ordinal) || token.Contains("5-hour", StringComparison.Ordinal))
        {
            return "5h";
        }

        if (token.Contains("week", StringComparison.Ordinal) || token.Contains("7d", StringComparison.Ordinal))
        {
            return "Weekly";
        }

        if (token.Contains("day", StringComparison.Ordinal) || token.Contains("daily", StringComparison.Ordinal) || token.Contains("24h", StringComparison.Ordinal))
        {
            return "24h";
        }

        return fallbackName;
    }

    private static TimeSpan? InferWindowDuration(string? windowRaw, string fallbackName)
    {
        var token = (windowRaw ?? fallbackName).ToLowerInvariant();
        if (token.Contains("five", StringComparison.Ordinal) || token.Contains("5h", StringComparison.Ordinal) || token.Contains("5-hour", StringComparison.Ordinal))
        {
            return TimeSpan.FromHours(5);
        }

        if (token.Contains("week", StringComparison.Ordinal) || token.Contains("7d", StringComparison.Ordinal))
        {
            return TimeSpan.FromDays(7);
        }

        if (token.Contains("day", StringComparison.Ordinal) || token.Contains("daily", StringComparison.Ordinal) || token.Contains("24h", StringComparison.Ordinal))
        {
            return TimeSpan.FromDays(1);
        }

        return null;
    }

    private static DateTimeOffset? TryParseTimestamp(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        return DateTimeOffset.TryParse(
            raw,
            CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
            out var dto)
            ? dto
            : null;
    }

    private static bool TryGetObject(JsonElement obj, string name, out JsonElement value)
    {
        if (obj.TryGetProperty(name, out value) && value.ValueKind == JsonValueKind.Object)
        {
            return true;
        }

        value = default;
        return false;
    }

    private static string? TryGetString(JsonElement obj, string name)
    {
        if (!obj.TryGetProperty(name, out var prop))
        {
            return null;
        }

        return prop.ValueKind == JsonValueKind.String ? prop.GetString() : null;
    }

    private static double? TryGetDouble(JsonElement obj, string name)
    {
        if (!obj.TryGetProperty(name, out var prop))
        {
            return null;
        }

        if (prop.ValueKind == JsonValueKind.Number && prop.TryGetDouble(out var n))
        {
            return n;
        }

        if (prop.ValueKind == JsonValueKind.String
            && double.TryParse(prop.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed))
        {
            return parsed;
        }

        return null;
    }
}
