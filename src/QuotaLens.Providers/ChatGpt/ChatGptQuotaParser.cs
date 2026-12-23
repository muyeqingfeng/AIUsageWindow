// ChatGPT / Codex 配额 JSON 响应解析器与本地凭据键常量。
using System.Globalization;
using System.Text.Json;
using QuotaLens.Core.Models;

namespace QuotaLens.Providers.ChatGpt;

/// <summary>
/// 解析 ChatGPT 内部 usage 响应及 Codex CLI 本地凭据结构。
/// </summary>
public static class ChatGptQuotaParser
{
    public const string SecretTokenKey = "chatgpt.access_token";
    public const string SecretAccountIdKey = "chatgpt.account_id";

    /// <summary>
    /// 从 chatgpt.com/backend-api/wham/usage 的 JSON 响应构造标准配额快照。
    /// </summary>
    /// <remarks>
    /// Parameters
    /// ----------
    /// json : string
    ///     上游接口返回的 JSON 字符串。
    /// nowUtc : DateTimeOffset
    ///     当前 UTC 时间，用于计算相对重置时间。
    /// sourceChannel : string
    ///     命中的采集通道名称。
    ///
    /// Returns
    /// -------
    /// QuotaSnapshot
    ///     解析后的标准化快照；结构无效时状态为 ParseError。
    /// </remarks>
    public static QuotaSnapshot ParseUsageResponse(string json, DateTimeOffset nowUtc, string sourceChannel)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return BuildErrorSnapshot(ProviderFetchStatus.ParseError, "Invalid JSON root.", nowUtc, sourceChannel);
            }

            var planName = TryGetString(root, "plan_type");
            var meters = new List<QuotaMeter>();

            var rateLimitObj = root.TryGetProperty("rate_limit", out var rl) && rl.ValueKind == JsonValueKind.Object
                ? rl
                : root;

            if (TryGetObject(rateLimitObj, "primary_window", out var primary))
            {
                meters.Add(ParseWindow("primary", primary, nowUtc));
            }

            if (TryGetObject(rateLimitObj, "secondary_window", out var secondary))
            {
                meters.Add(ParseWindow("secondary", secondary, nowUtc));
            }

            if (TryGetObject(root, "credits", out var credits))
            {
                var meter = ParseCredits(credits);
                if (meter is not null)
                {
                    meters.Add(meter);
                }
            }

            if (meters.Count == 0)
            {
                return BuildErrorSnapshot(ProviderFetchStatus.ParseError, "No quota windows found in response.", nowUtc, sourceChannel);
            }

            var limitReached = TryGetBool(rateLimitObj, "limit_reached") == true;
            return new QuotaSnapshot
            {
                ProviderId = "chatgpt",
                DisplayName = "ChatGPT / Codex",
                PlanName = FormatPlanName(planName),
                Status = ProviderFetchStatus.Ok,
                StatusDetail = limitReached ? "Rate limit reached" : null,
                SourceChannel = sourceChannel,
                FetchedAtUtc = nowUtc,
                Meters = meters,
                AccentColorHex = "#10A37F",
            };
        }
        catch (JsonException ex)
        {
            return BuildErrorSnapshot(ProviderFetchStatus.ParseError, ex.Message, nowUtc, sourceChannel);
        }
    }

    /// <summary>
    /// 解析本地 Codex auth.json，提取 Access Token 与 Account ID。
    /// </summary>
    /// <remarks>
    /// Parameters
    /// ----------
    /// json : string
    ///     auth.json 文件内容。
    ///
    /// Returns
    /// -------
    /// CodexLocalCredentials?
    ///     解析成功返回凭据对象；不含 OAuth Token 时返回 null。
    /// </remarks>
    public static CodexLocalCredentials? ParseCodexAuthJson(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            var hasApiKey = !string.IsNullOrWhiteSpace(TryGetString(root, "OPENAI_API_KEY"));
            if (!TryGetObject(root, "tokens", out var tokens))
            {
                return new CodexLocalCredentials(null, null, hasApiKey);
            }

            var accessToken = TryGetString(tokens, "access_token");
            var accountId = TryGetString(tokens, "account_id");
            return new CodexLocalCredentials(accessToken, accountId, hasApiKey);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// 构造统一的 ChatGPT 错误快照。
    /// </summary>
    /// <remarks>
    /// Parameters
    /// ----------
    /// status : ProviderFetchStatus
    ///     错误状态码。
    /// detail : string
    ///     不含敏感信息的简短说明。
    /// nowUtc : DateTimeOffset
    ///     当前 UTC 时间。
    /// sourceChannel : string?
    ///     触发错误的采集通道。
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
        ProviderId = "chatgpt",
        DisplayName = "ChatGPT / Codex",
        Status = status,
        StatusMessageKey = messageKey,
        StatusDetail = detail,
        SourceChannel = sourceChannel,
        FetchedAtUtc = nowUtc,
        AccentColorHex = "#10A37F",
    };

    private static QuotaMeter ParseWindow(string id, JsonElement windowObj, DateTimeOffset nowUtc)
    {
        var usedPercent = TryGetDouble(windowObj, "used_percent") ?? 0.0;
        var windowSeconds = TryGetLong(windowObj, "limit_window_seconds");
        var resetAtUnix = TryGetLong(windowObj, "reset_at");
        var resetAfterSeconds = TryGetLong(windowObj, "reset_after_seconds");

        TimeSpan? duration = windowSeconds is > 0 ? TimeSpan.FromSeconds(windowSeconds.Value) : null;
        DateTimeOffset? resetAtUtc = resetAtUnix is > 0
            ? DateTimeOffset.FromUnixTimeSeconds(resetAtUnix.Value)
            : resetAfterSeconds is >= 0
                ? nowUtc.AddSeconds(resetAfterSeconds.Value)
                : null;

        var label = FormatWindowLabel(id, duration);
        return new QuotaMeter
        {
            Id = id,
            Label = label,
            Kind = QuotaMeterKind.RollingWindow,
            UsedPercent = Math.Clamp(usedPercent, 0.0, 100.0),
            WindowDuration = duration,
            ResetAtUtc = resetAtUtc,
        };
    }

    private static QuotaMeter? ParseCredits(JsonElement creditsObj)
    {
        var hasCredits = TryGetBool(creditsObj, "has_credits") == true;
        var unlimited = TryGetBool(creditsObj, "unlimited") == true;
        var balance = TryGetDecimal(creditsObj, "balance");

        if (!hasCredits && !unlimited && balance is null)
        {
            return null;
        }

        return new QuotaMeter
        {
            Id = "credits",
            Label = "Credits",
            Kind = QuotaMeterKind.CreditBalance,
            BalanceAmount = balance,
            BalanceUnit = "Credits",
            IsUnlimited = unlimited,
        };
    }

    private static string FormatWindowLabel(string fallbackId, TimeSpan? duration)
    {
        if (duration is not { } d)
        {
            return fallbackId == "primary" ? "Primary" : "Secondary";
        }

        var hours = d.TotalHours;
        if (hours >= 150 && hours <= 190)
        {
            return "Weekly";
        }

        if (hours >= 23 && hours <= 25)
        {
            return "24h";
        }

        if (hours >= 1)
        {
            return $"{Math.Round(hours):0}h";
        }

        return $"{Math.Max(1, Math.Round(d.TotalMinutes)):0}m";
    }

    private static string? FormatPlanName(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        return CultureInfo.InvariantCulture.TextInfo.ToTitleCase(raw.Trim().ToLowerInvariant());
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

    private static bool? TryGetBool(JsonElement obj, string name)
    {
        if (!obj.TryGetProperty(name, out var prop))
        {
            return null;
        }

        return prop.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            _ => null,
        };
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

    private static long? TryGetLong(JsonElement obj, string name)
    {
        if (!obj.TryGetProperty(name, out var prop))
        {
            return null;
        }

        if (prop.ValueKind == JsonValueKind.Number && prop.TryGetInt64(out var n))
        {
            return n;
        }

        if (prop.ValueKind == JsonValueKind.Number && prop.TryGetDouble(out var d))
        {
            return (long)Math.Round(d);
        }

        return null;
    }

    private static decimal? TryGetDecimal(JsonElement obj, string name)
    {
        if (!obj.TryGetProperty(name, out var prop))
        {
            return null;
        }

        if (prop.ValueKind == JsonValueKind.Number && prop.TryGetDecimal(out var n))
        {
            return n;
        }

        if (prop.ValueKind == JsonValueKind.String
            && decimal.TryParse(prop.GetString(), NumberStyles.Number, CultureInfo.InvariantCulture, out var parsed))
        {
            return parsed;
        }

        return null;
    }
}

/// <summary>
/// 本地 Codex CLI 凭据文件提取结果。
/// </summary>
/// <remarks>
/// Attributes
/// ----------
/// AccessToken : string?
///     ChatGPT OAuth 访问令牌。
/// AccountId : string?
///     关联的 ChatGPT 账号标识。
/// HasApiKey : bool
///     文件中是否同时存在 OpenAI Platform API Key。
/// </remarks>
public sealed record CodexLocalCredentials(string? AccessToken, string? AccountId, bool HasApiKey);
