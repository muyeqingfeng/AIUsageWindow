// Claude Code 订阅额度适配器：优先读取 DPAPI Token，其次探测 ~/.claude/.credentials.json。
using System.Text.Json;
using QuotaLens.Core.Abstractions;
using QuotaLens.Core.Models;
using QuotaLens.Providers.Common;

namespace QuotaLens.Providers.Claude;

/// <summary>
/// 通过本地 Claude Code OAuth 凭据查询 5 小时与周限额窗口。
/// </summary>
public sealed class ClaudeCodeProvider : IQuotaProvider
{
    public const string SecretTokenKey = "claude.access_token";
    private const string ProviderId = "claude";
    private const string DisplayName = "Claude Code";
    private const string Accent = "#D97757";
    private static readonly Uri UsageEndpoint = new("https://api.anthropic.com/api/oauth/usage");

    private readonly HttpClient _httpClient;

    /// <summary>
    /// 初始化 Claude Code 适配器。
    /// </summary>
    public ClaudeCodeProvider(HttpClient? httpClient = null)
    {
        _httpClient = httpClient ?? ProviderHttpHelper.CreateClient();
    }

    /// <inheritdoc />
    public ProviderDescriptor Descriptor { get; } = new(ProviderId, DisplayName, "Subscription", Accent);

    /// <inheritdoc />
    public async Task<QuotaSnapshot> FetchQuotaAsync(ProviderFetchContext context, CancellationToken cancellationToken)
    {
        var (token, channel) = ResolveToken(context.SecretStore);
        if (string.IsNullOrWhiteSpace(token))
        {
            return ProviderHttpHelper.Error(ProviderId, DisplayName, Accent, null, context.NowUtc,
                ProviderFetchStatus.MissingCredentials, "DetailMissingClaude");
        }

        var (body, error) = await ProviderHttpHelper.SendGetAsync(
            _httpClient,
            UsageEndpoint,
            token.Trim(),
            ProviderId,
            DisplayName,
            Accent,
            channel,
            context.NowUtc,
            cancellationToken,
            headers => headers.TryAddWithoutValidation("anthropic-beta", "oauth-2025-04-20")).ConfigureAwait(false);

        return error ?? ParseUsageJson(body!, context.NowUtc, channel);
    }

    /// <summary>
    /// 解析 Claude OAuth usage 接口 JSON。
    /// </summary>
    /// <remarks>
    /// Parameters
    /// ----------
    /// json : string
    ///     `/api/oauth/usage` 响应文本。
    /// nowUtc : DateTimeOffset
    ///     当前 UTC 时间。
    /// sourceChannel : string
    ///     实际采集通道名。
    ///
    /// Returns
    /// -------
    /// QuotaSnapshot
    ///     标准化配额快照。
    /// </remarks>
    public static QuotaSnapshot ParseUsageJson(string json, DateTimeOffset nowUtc, string sourceChannel)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            var meters = new List<QuotaMeter>();

            if (root.TryGetProperty("five_hour", out var fiveHour) && fiveHour.ValueKind == JsonValueKind.Object)
            {
                var used = ProviderHttpHelper.GetDouble(fiveHour, "utilization");
                if (used is not null)
                {
                    meters.Add(new QuotaMeter
                    {
                        Id = "5h",
                        Label = "5h",
                        Kind = QuotaMeterKind.RollingWindow,
                        UsedPercent = Math.Clamp(used.Value, 0.0, 100.0),
                        WindowDuration = TimeSpan.FromHours(5),
                        ResetAtUtc = ProviderHttpHelper.ParseTimestamp(fiveHour, "resets_at"),
                    });
                }
            }

            if (root.TryGetProperty("seven_day", out var sevenDay) && sevenDay.ValueKind == JsonValueKind.Object)
            {
                var used = ProviderHttpHelper.GetDouble(sevenDay, "utilization");
                if (used is not null)
                {
                    meters.Add(new QuotaMeter
                    {
                        Id = "weekly",
                        Label = "Weekly",
                        Kind = QuotaMeterKind.RollingWindow,
                        UsedPercent = Math.Clamp(used.Value, 0.0, 100.0),
                        WindowDuration = TimeSpan.FromDays(7),
                        ResetAtUtc = ProviderHttpHelper.ParseTimestamp(sevenDay, "resets_at"),
                    });
                }
            }

            if (meters.Count == 0)
            {
                return ProviderHttpHelper.Error(ProviderId, DisplayName, Accent, sourceChannel, nowUtc,
                    ProviderFetchStatus.ParseError, "DetailParseError");
            }

            return new QuotaSnapshot
            {
                ProviderId = ProviderId,
                DisplayName = DisplayName,
                PlanName = "Claude",
                Status = ProviderFetchStatus.Ok,
                SourceChannel = sourceChannel,
                FetchedAtUtc = nowUtc,
                Meters = meters,
                AccentColorHex = Accent,
            };
        }
        catch (JsonException ex)
        {
            return ProviderHttpHelper.Error(ProviderId, DisplayName, Accent, sourceChannel, nowUtc,
                ProviderFetchStatus.ParseError, "DetailParseError", ex.Message);
        }
    }

    private static (string? Token, string Channel) ResolveToken(ISecretStore secretStore)
    {
        var manual = secretStore.GetSecret(SecretTokenKey);
        if (!string.IsNullOrWhiteSpace(manual))
        {
            return (manual, "DPAPI Token");
        }

        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var credsPath = Path.Combine(home, ".claude", ".credentials.json");
        if (!File.Exists(credsPath))
        {
            return (null, "Claude CLI");
        }

        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(credsPath));
            if (doc.RootElement.TryGetProperty("claudeAiOauth", out var oauth)
                && oauth.ValueKind == JsonValueKind.Object)
            {
                return (ProviderHttpHelper.GetString(oauth, "accessToken"), "Claude CLI (~/.claude)");
            }
        }
        catch
        {
            // 文件不可读或格式异常交由上层提示
        }

        return (null, "Claude CLI");
    }
}
