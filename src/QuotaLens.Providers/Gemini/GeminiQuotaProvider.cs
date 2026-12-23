// Gemini / Antigravity 双通道配额适配器：优先使用官方 agy CLI，回退至 Gemini CLI OAuth。
using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using QuotaLens.Core.Abstractions;
using QuotaLens.Core.Models;

namespace QuotaLens.Providers.Gemini;

/// <summary>
/// 通过官方 Antigravity CLI 或本地 Gemini CLI OAuth 凭据获取模型额度与重置时间。
/// </summary>
public sealed class GeminiQuotaProvider : IQuotaProvider
{
    private static readonly Uri LoadCodeAssistEndpoint = new("https://cloudcode-pa.googleapis.com/v1internal:loadCodeAssist");
    private static readonly Uri RetrieveQuotaEndpoint = new("https://cloudcode-pa.googleapis.com/v1internal:retrieveUserQuota");

    private readonly HttpClient _httpClient;

    /// <summary>
    /// 初始化 Gemini / Antigravity 适配器。
    /// </summary>
    /// <remarks>
    /// Parameters
    /// ----------
    /// httpClient : HttpClient?
    ///     可选外部 HttpClient，方便测试注入。
    /// </remarks>
    public GeminiQuotaProvider(HttpClient? httpClient = null)
    {
        _httpClient = httpClient ?? new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
    }

    /// <summary>
    /// 获取当前服务商元信息。
    /// </summary>
    public ProviderDescriptor Descriptor { get; } = new(
        "gemini",
        "Gemini / Antigravity",
        "Subscription",
        "#4285F4");

    /// <summary>
    /// 依据配置通道偏好异步拉取 Gemini / Antigravity 配额。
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
        var mode = context.Settings.GeminiSource;

        if (mode == GeminiSourceMode.AntigravityCli)
        {
            return await FetchViaAgyCliAsync(context.NowUtc, cancellationToken).ConfigureAwait(false);
        }

        if (mode == GeminiSourceMode.GeminiCliOAuth)
        {
            return await FetchViaGeminiOAuthAsync(context.NowUtc, cancellationToken).ConfigureAwait(false);
        }

        var agySnapshot = await FetchViaAgyCliAsync(context.NowUtc, cancellationToken).ConfigureAwait(false);
        if (agySnapshot.Status == ProviderFetchStatus.Ok)
        {
            return agySnapshot;
        }

        var oauthSnapshot = await FetchViaGeminiOAuthAsync(context.NowUtc, cancellationToken).ConfigureAwait(false);
        if (oauthSnapshot.Status == ProviderFetchStatus.Ok)
        {
            return oauthSnapshot;
        }

        // 双通道均失败时优先返回更有信息量的非缺失错误
        return agySnapshot.Status != ProviderFetchStatus.MissingCredentials
            ? agySnapshot
            : oauthSnapshot;
    }

    private static async Task<QuotaSnapshot> FetchViaAgyCliAsync(DateTimeOffset nowUtc, CancellationToken cancellationToken)
    {
        var exePath = LocateAgyExecutable();
        if (exePath is null)
        {
            return GeminiQuotaParser.BuildErrorSnapshot(
                ProviderFetchStatus.MissingCredentials,
                "agy not found",
                nowUtc,
                "Antigravity CLI",
                "DetailMissingGemini");
        }

        var psi = new ProcessStartInfo
        {
            FileName = exePath,
            Arguments = "usage --json",
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };

        using var process = new Process { StartInfo = psi };
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(25));

        try
        {
            if (!process.Start())
            {
                return GeminiQuotaParser.BuildErrorSnapshot(
                    ProviderFetchStatus.Unavailable,
                    "Failed to start agy CLI.",
                    nowUtc,
                    "Antigravity CLI");
            }

            // 并行读取双流防止管道缓冲区填满造成死锁
            var stdoutTask = process.StandardOutput.ReadToEndAsync(timeoutCts.Token);
            var stderrTask = process.StandardError.ReadToEndAsync(timeoutCts.Token);
            await process.WaitForExitAsync(timeoutCts.Token).ConfigureAwait(false);

            var stdout = await stdoutTask.ConfigureAwait(false);
            var stderr = await stderrTask.ConfigureAwait(false);

            if (process.ExitCode != 0 && string.IsNullOrWhiteSpace(stdout))
            {
                var detail = string.IsNullOrWhiteSpace(stderr)
                    ? $"agy CLI exited with code {process.ExitCode}."
                    : stderr.Trim().Split('\n')[0];
                return GeminiQuotaParser.BuildErrorSnapshot(
                    ProviderFetchStatus.Unavailable,
                    detail,
                    nowUtc,
                    "Antigravity CLI");
            }

            return GeminiQuotaParser.ParseAgyUsageJson(stdout, nowUtc);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            TryKillProcess(process);
            return GeminiQuotaParser.BuildErrorSnapshot(
                ProviderFetchStatus.NetworkError,
                "agy CLI timed out.",
                nowUtc,
                "Antigravity CLI");
        }
        catch (Exception ex)
        {
            TryKillProcess(process);
            return GeminiQuotaParser.BuildErrorSnapshot(
                ProviderFetchStatus.Unavailable,
                ex.Message,
                nowUtc,
                "Antigravity CLI");
        }
    }

    private async Task<QuotaSnapshot> FetchViaGeminiOAuthAsync(DateTimeOffset nowUtc, CancellationToken cancellationToken)
    {
        var homeDir = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var credsPath = Path.Combine(homeDir, ".gemini", "oauth_creds.json");
        if (!File.Exists(credsPath))
        {
            return GeminiQuotaParser.BuildErrorSnapshot(
                ProviderFetchStatus.MissingCredentials,
                "oauth_creds.json not found",
                nowUtc,
                "Gemini CLI OAuth",
                "DetailMissingGemini");
        }

        string? accessToken;
        long? expiryMs;
        try
        {
            using var doc = JsonDocument.Parse(await File.ReadAllTextAsync(credsPath, cancellationToken).ConfigureAwait(false));
            var root = doc.RootElement;
            accessToken = root.TryGetProperty("access_token", out var tokenProp) ? tokenProp.GetString() : null;
            expiryMs = root.TryGetProperty("expiry_date", out var expProp) && expProp.TryGetInt64(out var exp)
                ? exp
                : null;
        }
        catch (Exception ex)
        {
            return GeminiQuotaParser.BuildErrorSnapshot(
                ProviderFetchStatus.ParseError,
                ex.Message,
                nowUtc,
                "Gemini CLI OAuth");
        }

        if (string.IsNullOrWhiteSpace(accessToken))
        {
            return GeminiQuotaParser.BuildErrorSnapshot(
                ProviderFetchStatus.MissingCredentials,
                "Gemini OAuth file contains no access token.",
                nowUtc,
                "Gemini CLI OAuth");
        }

        if (expiryMs is > 0 && DateTimeOffset.FromUnixTimeMilliseconds(expiryMs.Value) <= nowUtc.AddMinutes(1))
        {
            return GeminiQuotaParser.BuildErrorSnapshot(
                ProviderFetchStatus.Unauthorized,
                "Token expired",
                nowUtc,
                "Gemini CLI OAuth",
                "DetailGeminiExpired");
        }

        try
        {
            var (projectId, planName) = await LoadProjectInfoAsync(accessToken, cancellationToken).ConfigureAwait(false);
            var payload = projectId is not null
                ? JsonSerializer.Serialize(new { project = projectId })
                : "{}";

            using var request = new HttpRequestMessage(HttpMethod.Post, RetrieveQuotaEndpoint)
            {
                Content = new StringContent(payload, Encoding.UTF8, "application/json"),
            };
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);

            using var response = await _httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
            if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            {
                return GeminiQuotaParser.BuildErrorSnapshot(
                    ProviderFetchStatus.Unauthorized,
                    "Gemini OAuth session rejected; sign in again.",
                    nowUtc,
                    "Gemini CLI OAuth");
            }

            if (!response.IsSuccessStatusCode)
            {
                return GeminiQuotaParser.BuildErrorSnapshot(
                    ProviderFetchStatus.Unavailable,
                    $"HTTP {(int)response.StatusCode} from Cloud Code quota endpoint.",
                    nowUtc,
                    "Gemini CLI OAuth");
            }

            var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            return GeminiQuotaParser.ParseCloudCodeQuotaJson(body, planName, nowUtc);
        }
        catch (HttpRequestException ex)
        {
            return GeminiQuotaParser.BuildErrorSnapshot(
                ProviderFetchStatus.NetworkError,
                ex.Message,
                nowUtc,
                "Gemini CLI OAuth");
        }
    }

    private async Task<(string? ProjectId, string? PlanName)> LoadProjectInfoAsync(
        string accessToken,
        CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, LoadCodeAssistEndpoint)
        {
            Content = new StringContent("""{"metadata":{"ideType":"IDE_UNSPECIFIED","platform":"PLATFORM_UNSPECIFIED"}}""", Encoding.UTF8, "application/json"),
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);

        using var response = await _httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            return (null, null);
        }

        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false));
        var root = doc.RootElement;
        var projectId = root.TryGetProperty("cloudaicompanionProject", out var projProp) && projProp.ValueKind == JsonValueKind.String
            ? projProp.GetString()
            : null;
        string? planName = null;
        if (root.TryGetProperty("currentTier", out var tierProp) && tierProp.ValueKind == JsonValueKind.Object
            && tierProp.TryGetProperty("name", out var nameProp) && nameProp.ValueKind == JsonValueKind.String)
        {
            planName = nameProp.GetString();
        }

        return (projectId, planName);
    }

    private static string? LocateAgyExecutable()
    {
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var defaultCandidate = Path.Combine(localAppData, "agy", "bin", "agy.exe");
        if (File.Exists(defaultCandidate))
        {
            return defaultCandidate;
        }

        var pathEnv = Environment.GetEnvironmentVariable("PATH");
        if (string.IsNullOrWhiteSpace(pathEnv))
        {
            return null;
        }

        foreach (var dir in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var exe = Path.Combine(dir, "agy.exe");
            if (File.Exists(exe))
            {
                return exe;
            }
        }

        return null;
    }

    private static void TryKillProcess(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
        catch
        {
            // 进程可能已在竞态下自然退出
        }
    }
}
