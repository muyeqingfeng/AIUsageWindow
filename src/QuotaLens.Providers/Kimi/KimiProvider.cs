// Moonshot Kimi 官方余额 API 适配器与响应解析器。
using System.Text.Json;
using QuotaLens.Core.Abstractions;
using QuotaLens.Core.Models;
using QuotaLens.Providers.Common;

namespace QuotaLens.Providers.Kimi;

/// <summary>
/// 通过 Moonshot `/v1/users/me/balance` 查询 Kimi 账户可用余额。
/// </summary>
public sealed class KimiProvider : IQuotaProvider
{
    public const string SecretApiKey = "kimi.api_key";
    private const string ProviderId = "kimi";
    private const string DisplayName = "Kimi API";
    private const string Accent = "#14B8A6";
    private static readonly Uri BalanceEndpoint = new("https://api.moonshot.cn/v1/users/me/balance");

    private readonly HttpClient _httpClient;

    /// <summary>
    /// 初始化 Kimi 适配器。
    /// </summary>
    public KimiProvider(HttpClient? httpClient = null)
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
            _httpClient, BalanceEndpoint, apiKey.Trim(), ProviderId, DisplayName, Accent,
            "Kimi API", context.NowUtc, cancellationToken).ConfigureAwait(false);
        return error ?? ParseBalanceJson(body!, context.NowUtc);
    }

    /// <summary>
    /// 解析 Moonshot Kimi `/v1/users/me/balance` 响应 JSON。
    /// </summary>
    /// <remarks>
    /// Parameters
    /// ----------
    /// json : string
    ///     官方余额接口返回的 JSON。
    /// nowUtc : DateTimeOffset
    ///     当前 UTC 时间。
    ///
    /// Returns
    /// -------
    /// QuotaSnapshot
    ///     标准化余额快照。
    /// </remarks>
    public static QuotaSnapshot ParseBalanceJson(string json, DateTimeOffset nowUtc)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (!root.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Object)
            {
                return ProviderHttpHelper.Error(ProviderId, DisplayName, Accent, "Kimi API", nowUtc,
                    ProviderFetchStatus.ParseError, "DetailParseError");
            }

            var available = ProviderHttpHelper.GetDecimal(data, "available_balance");
            if (available is null)
            {
                return ProviderHttpHelper.Error(ProviderId, DisplayName, Accent, "Kimi API", nowUtc,
                    ProviderFetchStatus.ParseError, "DetailParseError");
            }

            return new QuotaSnapshot
            {
                ProviderId = ProviderId,
                DisplayName = DisplayName,
                PlanName = "API Balance",
                Status = ProviderFetchStatus.Ok,
                SourceChannel = "Kimi API",
                FetchedAtUtc = nowUtc,
                AccentColorHex = Accent,
                Meters =
                [
                    new QuotaMeter
                    {
                        Id = "balance-cny",
                        Label = "Balance",
                        Kind = QuotaMeterKind.CreditBalance,
                        BalanceAmount = Math.Round(available.Value, 2),
                        BalanceUnit = "CNY",
                    },
                ],
            };
        }
        catch (JsonException ex)
        {
            return ProviderHttpHelper.Error(ProviderId, DisplayName, Accent, "Kimi API", nowUtc,
                ProviderFetchStatus.ParseError, "DetailParseError", ex.Message);
        }
    }
}
