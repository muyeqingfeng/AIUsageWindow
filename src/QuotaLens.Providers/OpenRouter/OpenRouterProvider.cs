// OpenRouter 官方额度接口适配器与响应解析器。
using System.Text.Json;
using QuotaLens.Core.Abstractions;
using QuotaLens.Core.Models;
using QuotaLens.Providers.Common;

namespace QuotaLens.Providers.OpenRouter;

/// <summary>
/// 通过 OpenRouter `/api/v1/credits` 查询账户美元余额与已用比例。
/// </summary>
public sealed class OpenRouterProvider : IQuotaProvider
{
    public const string SecretApiKey = "openrouter.api_key";
    private const string ProviderId = "openrouter";
    private const string DisplayName = "OpenRouter";
    private const string Accent = "#6366F1";
    private static readonly Uri CreditsEndpoint = new("https://openrouter.ai/api/v1/credits");

    private readonly HttpClient _httpClient;

    /// <summary>
    /// 初始化 OpenRouter 适配器。
    /// </summary>
    public OpenRouterProvider(HttpClient? httpClient = null)
    {
        _httpClient = httpClient ?? ProviderHttpHelper.CreateClient();
    }

    /// <inheritdoc />
    public ProviderDescriptor Descriptor { get; } = new(ProviderId, DisplayName, "ApiBalance", Accent);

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
            _httpClient, CreditsEndpoint, apiKey.Trim(), ProviderId, DisplayName, Accent,
            "OpenRouter API", context.NowUtc, cancellationToken).ConfigureAwait(false);
        return error ?? ParseCreditsJson(body!, context.NowUtc);
    }

    /// <summary>
    /// 解析 OpenRouter `/api/v1/credits` 响应 JSON。
    /// </summary>
    /// <remarks>
    /// Parameters
    /// ----------
    /// json : string
    ///     官方 credits 接口返回的 JSON。
    /// nowUtc : DateTimeOffset
    ///     当前 UTC 时间。
    ///
    /// Returns
    /// -------
    /// QuotaSnapshot
    ///     标准化余额快照。
    /// </remarks>
    public static QuotaSnapshot ParseCreditsJson(string json, DateTimeOffset nowUtc)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (!root.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Object)
            {
                return ProviderHttpHelper.Error(ProviderId, DisplayName, Accent, "OpenRouter API", nowUtc,
                    ProviderFetchStatus.ParseError, "DetailParseError");
            }

            var totalCredits = ProviderHttpHelper.GetDecimal(data, "total_credits") ?? 0m;
            var totalUsage = ProviderHttpHelper.GetDecimal(data, "total_usage") ?? 0m;
            var remaining = Math.Max(0m, totalCredits - totalUsage);
            double? usedPct = totalCredits > 0m
                ? Math.Clamp((double)(totalUsage / totalCredits * 100m), 0.0, 100.0)
                : null;

            return new QuotaSnapshot
            {
                ProviderId = ProviderId,
                DisplayName = DisplayName,
                PlanName = "Credits",
                Status = ProviderFetchStatus.Ok,
                SourceChannel = "OpenRouter API",
                FetchedAtUtc = nowUtc,
                AccentColorHex = Accent,
                Meters =
                [
                    new QuotaMeter
                    {
                        Id = "credits",
                        Label = "Balance",
                        Kind = QuotaMeterKind.CreditBalance,
                        BalanceAmount = Math.Round(remaining, 2),
                        BalanceUnit = "USD",
                        UsedPercent = usedPct,
                    },
                ],
            };
        }
        catch (JsonException ex)
        {
            return ProviderHttpHelper.Error(ProviderId, DisplayName, Accent, "OpenRouter API", nowUtc,
                ProviderFetchStatus.ParseError, "DetailParseError", ex.Message);
        }
    }
}
