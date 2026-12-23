// 智谱 GLM Coding Plan 额度监控适配器与解析器。
using System.Text.Json;
using QuotaLens.Core.Abstractions;
using QuotaLens.Core.Models;
using QuotaLens.Providers.Common;

namespace QuotaLens.Providers.Glm;

/// <summary>
/// 通过智谱开放平台 Coding Plan 额度查询接口获取窗口配额。
/// </summary>
public sealed class GlmProvider : IQuotaProvider
{
    public const string SecretApiKey = "glm.api_key";
    private const string ProviderId = "glm";
    private const string DisplayName = "GLM Coding Plan";
    private const string Accent = "#0EA5E9";
    private static readonly Uri QuotaEndpoint = new("https://open.bigmodel.cn/api/monitor/usage/quota/limit");

    private readonly HttpClient _httpClient;

    /// <summary>
    /// 初始化 GLM 适配器。
    /// </summary>
    public GlmProvider(HttpClient? httpClient = null)
    {
        _httpClient = httpClient ?? ProviderHttpHelper.CreateClient();
    }

    /// <inheritdoc />
    public ProviderDescriptor Descriptor { get; } = new(ProviderId, DisplayName, "Subscription", Accent);

    /// <inheritdoc />
    public async Task<QuotaSnapshot> FetchQuotaAsync(ProviderFetchContext context, CancellationToken cancellationToken)
    {
        var apiKey = context.SecretStore.GetSecret(SecretApiKey);
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            return ProviderHttpHelper.Error(ProviderId, DisplayName, Accent, null, context.NowUtc,
                ProviderFetchStatus.MissingCredentials, "DetailMissingApiKey");
        }

        var (body, error) = await ProviderHttpHelper.SendGetAsync(
            _httpClient, QuotaEndpoint, apiKey.Trim(), ProviderId, DisplayName, Accent,
            "GLM API", context.NowUtc, cancellationToken).ConfigureAwait(false);
        return error ?? ParseQuotaJson(body!, context.NowUtc);
    }

    /// <summary>
    /// 解析智谱 `/api/monitor/usage/quota/limit` 响应 JSON。
    /// </summary>
    /// <remarks>
    /// Parameters
    /// ----------
    /// json : string
    ///     GLM 额度接口返回的 JSON。
    /// nowUtc : DateTimeOffset
    ///     当前 UTC 时间。
    ///
    /// Returns
    /// -------
    /// QuotaSnapshot
    ///     标准化配额快照。
    /// </remarks>
    public static QuotaSnapshot ParseQuotaJson(string json, DateTimeOffset nowUtc)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (!root.TryGetProperty("data", out var data)
                || data.ValueKind != JsonValueKind.Object
                || !data.TryGetProperty("limits", out var limits)
                || limits.ValueKind != JsonValueKind.Array)
            {
                return ProviderHttpHelper.Error(ProviderId, DisplayName, Accent, "GLM API", nowUtc,
                    ProviderFetchStatus.ParseError, "DetailParseError");
            }

            var meters = new List<QuotaMeter>();
            foreach (var item in limits.EnumerateArray())
            {
                var type = ProviderHttpHelper.GetString(item, "type") ?? "LIMIT";
                var pct = ProviderHttpHelper.GetDouble(item, "percentage");
                if (pct is null)
                {
                    continue;
                }

                var isTokens = type.Contains("TOKENS", StringComparison.OrdinalIgnoreCase);
                meters.Add(new QuotaMeter
                {
                    Id = type.ToLowerInvariant(),
                    Label = isTokens ? "5h" : "Weekly",
                    Kind = QuotaMeterKind.FixedCycle,
                    UsedPercent = Math.Clamp(pct.Value, 0.0, 100.0),
                    WindowDuration = isTokens ? TimeSpan.FromHours(5) : TimeSpan.FromDays(7),
                    ResetAtUtc = ProviderHttpHelper.ParseTimestamp(item, "nextResetTime"),
                });
            }

            if (meters.Count == 0)
            {
                return ProviderHttpHelper.Error(ProviderId, DisplayName, Accent, "GLM API", nowUtc,
                    ProviderFetchStatus.ParseError, "DetailParseError");
            }

            return new QuotaSnapshot
            {
                ProviderId = ProviderId,
                DisplayName = DisplayName,
                PlanName = "Coding Plan",
                Status = ProviderFetchStatus.Ok,
                SourceChannel = "GLM API",
                FetchedAtUtc = nowUtc,
                Meters = meters,
                AccentColorHex = Accent,
            };
        }
        catch (JsonException ex)
        {
            return ProviderHttpHelper.Error(ProviderId, DisplayName, Accent, "GLM API", nowUtc,
                ProviderFetchStatus.ParseError, "DetailParseError", ex.Message);
        }
    }
}
