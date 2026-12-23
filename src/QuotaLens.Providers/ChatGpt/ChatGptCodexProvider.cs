// ChatGPT / Codex 配额适配器：优先使用 DPAPI 手动凭据，其次自动发现本地 Codex CLI 登录态。
using System.Net;
using System.Net.Http.Headers;
using QuotaLens.Core.Abstractions;
using QuotaLens.Core.Models;

namespace QuotaLens.Providers.ChatGpt;

/// <summary>
/// 通过本地 Codex OAuth 登录态或手动配置的访问令牌拉取 ChatGPT 订阅额度。
/// </summary>
public sealed class ChatGptCodexProvider : IQuotaProvider
{
    private static readonly Uri UsageEndpoint = new("https://chatgpt.com/backend-api/wham/usage");
    private readonly HttpClient _httpClient;

    /// <summary>
    /// 初始化 ChatGPT / Codex 适配器。
    /// </summary>
    /// <remarks>
    /// Parameters
    /// ----------
    /// httpClient : HttpClient?
    ///     可选外部 HttpClient，方便单元测试注入模拟 Handler。
    /// </remarks>
    public ChatGptCodexProvider(HttpClient? httpClient = null)
    {
        _httpClient = httpClient ?? CreateDefaultClient();
    }

    /// <summary>
    /// 获取当前服务商元信息。
    /// </summary>
    public ProviderDescriptor Descriptor { get; } = new(
        "chatgpt",
        "ChatGPT / Codex",
        "Subscription",
        "#10A37F");

    /// <summary>
    /// 异步采集 ChatGPT / Codex 当前额度窗口与重置时间。
    /// </summary>
    /// <remarks>
    /// Parameters
    /// ----------
    /// context : ProviderFetchContext
    ///     采集上下文。
    /// cancellationToken : CancellationToken
    ///     取消令牌。
    ///
    /// Returns
    /// -------
    /// QuotaSnapshot
    ///     标准化的配额快照。
    /// </remarks>
    public async Task<QuotaSnapshot> FetchQuotaAsync(ProviderFetchContext context, CancellationToken cancellationToken)
    {
        var resolved = ResolveCredentials(context.SecretStore);
        if (resolved is null || string.IsNullOrWhiteSpace(resolved.AccessToken))
        {
            var hint = resolved?.HasApiKey == true
                ? "API key only"
                : "~/.codex/auth.json not found";
            var key = resolved?.HasApiKey == true ? "DetailApiKeyOnly" : "DetailMissingCodex";
            return ChatGptQuotaParser.BuildErrorSnapshot(
                ProviderFetchStatus.MissingCredentials,
                hint,
                context.NowUtc,
                messageKey: key);
        }

        using var request = new HttpRequestMessage(HttpMethod.Get, UsageEndpoint);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", resolved.AccessToken);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        if (!string.IsNullOrWhiteSpace(resolved.AccountId))
        {
            request.Headers.TryAddWithoutValidation("ChatGPT-Account-Id", resolved.AccountId);
        }

        try
        {
            using var response = await _httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
            if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            {
                return ChatGptQuotaParser.BuildErrorSnapshot(
                    ProviderFetchStatus.Unauthorized,
                    $"HTTP {(int)response.StatusCode}",
                    context.NowUtc,
                    resolved.SourceChannel,
                    "DetailCodexExpired");
            }

            if (response.StatusCode == HttpStatusCode.TooManyRequests)
            {
                return ChatGptQuotaParser.BuildErrorSnapshot(
                    ProviderFetchStatus.RateLimited,
                    "HTTP 429",
                    context.NowUtc,
                    resolved.SourceChannel,
                    "DetailRateLimited");
            }

            if (!response.IsSuccessStatusCode)
            {
                return ChatGptQuotaParser.BuildErrorSnapshot(
                    ProviderFetchStatus.Unavailable,
                    $"HTTP {(int)response.StatusCode}",
                    context.NowUtc,
                    resolved.SourceChannel,
                    "DetailHttpError");
            }

            var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            return ChatGptQuotaParser.ParseUsageResponse(body, context.NowUtc, resolved.SourceChannel);
        }
        catch (HttpRequestException ex)
        {
            return ChatGptQuotaParser.BuildErrorSnapshot(
                ProviderFetchStatus.NetworkError,
                ex.Message,
                context.NowUtc,
                resolved.SourceChannel,
                "DetailNetworkError");
        }
        catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return ChatGptQuotaParser.BuildErrorSnapshot(
                ProviderFetchStatus.NetworkError,
                "Timeout",
                context.NowUtc,
                resolved.SourceChannel,
                "DetailTimeout");
        }
    }

    private static ResolvedCredentials? ResolveCredentials(ISecretStore secretStore)
    {
        var manualToken = secretStore.GetSecret(ChatGptQuotaParser.SecretTokenKey);
        if (!string.IsNullOrWhiteSpace(manualToken))
        {
            var manualAccount = secretStore.GetSecret(ChatGptQuotaParser.SecretAccountIdKey);
            return new ResolvedCredentials(manualToken.Trim(), manualAccount?.Trim(), false, "DPAPI Token");
        }

        var homeDir = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var authPath = Path.Combine(homeDir, ".codex", "auth.json");
        if (!File.Exists(authPath))
        {
            return null;
        }

        try
        {
            var json = File.ReadAllText(authPath);
            var parsed = ChatGptQuotaParser.ParseCodexAuthJson(json);
            if (parsed is null)
            {
                return null;
            }

            return new ResolvedCredentials(parsed.AccessToken, parsed.AccountId, parsed.HasApiKey, "Codex CLI (~/.codex)");
        }
        catch
        {
            return null;
        }
    }

    private static HttpClient CreateDefaultClient()
    {
        var client = new HttpClient
        {
            Timeout = TimeSpan.FromSeconds(15),
        };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("QuotaLens/0.1");
        return client;
    }

    private sealed record ResolvedCredentials(string? AccessToken, string? AccountId, bool HasApiKey, string SourceChannel);
}
