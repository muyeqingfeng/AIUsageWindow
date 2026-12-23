// DeepSeek 官方余额 API 适配器与响应解析器。
using System.Text.Json;
using QuotaLens.Core.Abstractions;
using QuotaLens.Core.Models;
using QuotaLens.Providers.Common;

namespace QuotaLens.Providers.DeepSeek;

/// <summary>
/// 通过 DeepSeek 官方余额接口查询 CNY/USD 剩余可用余额。
/// </summary>
public sealed class DeepSeekProvider : IQuotaProvider
{
    public const string SecretApiKey = "deepseek.api_key";
    private const string ProviderId = "deepseek";
    private const string DisplayName = "DeepSeek API";
    private const string Accent = "#4F6BED";
    private static readonly Uri BalanceEndpoint = new("https://api.deepseek.com/user/balance");

    private readonly HttpClient _httpClient;

    /// <summary>
    /// 初始化 DeepSeek 适配器。
    /// </summary>
    public DeepSeekProvider(HttpClient? httpClient = null)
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
            "DeepSeek API", context.NowUtc, cancellationToken).ConfigureAwait(false);
        return error ?? ParseBalanceJson(body!, context.NowUtc);
    }

    /// <summary>
    /// 解析 DeepSeek `/user/balance` 响应 JSON。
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
    ///     标准化的余额快照。
    /// </remarks>
    public static QuotaSnapshot ParseBalanceJson(string json, DateTimeOffset nowUtc)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (!root.TryGetProperty("balance_infos", out var infos) || infos.ValueKind != JsonValueKind.Array)
            {
                return ProviderHttpHelper.Error(ProviderId, DisplayName, Accent, "DeepSeek API", nowUtc,
                    ProviderFetchStatus.ParseError, "DetailParseError");
            }

            var meters = new List<QuotaMeter>();
            foreach (var info in infos.EnumerateArray())
            {
                var currency = ProviderHttpHelper.GetString(info, "currency") ?? "CNY";
                var total = ProviderHttpHelper.GetDecimal(info, "total_balance");
                if (total is null)
                {
                    continue;
                }

                meters.Add(new QuotaMeter
                {
                    Id = $"balance-{currency.ToLowerInvariant()}",
                    Label = "Balance",
                    Kind = QuotaMeterKind.CreditBalance,
                    BalanceAmount = total,
                    BalanceUnit = currency,
                });
            }

            if (meters.Count == 0)
            {
                return ProviderHttpHelper.Error(ProviderId, DisplayName, Accent, "DeepSeek API", nowUtc,
                    ProviderFetchStatus.ParseError, "DetailParseError");
            }

            return new QuotaSnapshot
            {
                ProviderId = ProviderId,
                DisplayName = DisplayName,
                PlanName = "API Balance",
                Status = ProviderFetchStatus.Ok,
                SourceChannel = "DeepSeek API",
                FetchedAtUtc = nowUtc,
                Meters = meters,
                AccentColorHex = Accent,
            };
        }
        catch (JsonException ex)
        {
            return ProviderHttpHelper.Error(ProviderId, DisplayName, Accent, "DeepSeek API", nowUtc,
                ProviderFetchStatus.ParseError, "DetailParseError", ex.Message);
        }
    }
}
