// 服务商适配器公共 HTTP 与 JSON 解析辅助工具，减少重复样板代码。
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using QuotaLens.Core.Models;

namespace QuotaLens.Providers.Common;

/// <summary>
/// 提供跨适配器复用的稳健 JSON 读取与错误快照构造助手。
/// </summary>
internal static class ProviderHttpHelper
{
    public static HttpClient CreateClient(string userAgent = "QuotaLens/0.2")
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd(userAgent);
        return client;
    }

    public static async Task<(string? Body, QuotaSnapshot? Error)> SendGetAsync(
        HttpClient client,
        Uri uri,
        string bearerToken,
        string providerId,
        string displayName,
        string accentHex,
        string sourceChannel,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken,
        Action<HttpRequestHeaders>? configureHeaders = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, uri);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearerToken);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        configureHeaders?.Invoke(request.Headers);

        try
        {
            using var response = await client.SendAsync(request, cancellationToken).ConfigureAwait(false);
            if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            {
                return (null, Error(providerId, displayName, accentHex, sourceChannel, nowUtc,
                    ProviderFetchStatus.Unauthorized, "DetailAuthExpired", $"HTTP {(int)response.StatusCode}"));
            }

            if (response.StatusCode == HttpStatusCode.TooManyRequests)
            {
                return (null, Error(providerId, displayName, accentHex, sourceChannel, nowUtc,
                    ProviderFetchStatus.RateLimited, "DetailRateLimited", "HTTP 429"));
            }

            if (!response.IsSuccessStatusCode)
            {
                return (null, Error(providerId, displayName, accentHex, sourceChannel, nowUtc,
                    ProviderFetchStatus.Unavailable, "DetailHttpError", $"HTTP {(int)response.StatusCode}"));
            }

            var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            return (body, null);
        }
        catch (HttpRequestException ex)
        {
            return (null, Error(providerId, displayName, accentHex, sourceChannel, nowUtc,
                ProviderFetchStatus.NetworkError, "DetailNetworkError", ex.Message));
        }
        catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return (null, Error(providerId, displayName, accentHex, sourceChannel, nowUtc,
                ProviderFetchStatus.NetworkError, "DetailTimeout", "Timeout"));
        }
    }

    public static QuotaSnapshot Error(
        string providerId,
        string displayName,
        string accentHex,
        string? sourceChannel,
        DateTimeOffset nowUtc,
        ProviderFetchStatus status,
        string messageKey,
        string? detail = null) => new()
    {
        ProviderId = providerId,
        DisplayName = displayName,
        Status = status,
        StatusMessageKey = messageKey,
        StatusDetail = detail,
        SourceChannel = sourceChannel,
        FetchedAtUtc = nowUtc,
        AccentColorHex = accentHex,
    };

    public static string? GetString(JsonElement obj, string name) =>
        obj.TryGetProperty(name, out var prop) && prop.ValueKind == JsonValueKind.String ? prop.GetString() : null;

    public static bool? GetBool(JsonElement obj, string name) =>
        obj.TryGetProperty(name, out var prop)
            ? prop.ValueKind switch { JsonValueKind.True => true, JsonValueKind.False => false, _ => null }
            : null;

    public static double? GetDouble(JsonElement obj, string name)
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

    public static decimal? GetDecimal(JsonElement obj, string name)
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

    public static long? GetInt64(JsonElement obj, string name)
    {
        if (!obj.TryGetProperty(name, out var prop))
        {
            return null;
        }

        if (prop.ValueKind == JsonValueKind.Number && prop.TryGetInt64(out var n))
        {
            return n;
        }

        return null;
    }

    public static DateTimeOffset? ParseTimestamp(JsonElement obj, string name)
    {
        if (!obj.TryGetProperty(name, out var prop))
        {
            return null;
        }

        if (prop.ValueKind == JsonValueKind.String)
        {
            return DateTimeOffset.TryParse(
                prop.GetString(),
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                out var dto)
                ? dto
                : null;
        }

        if (prop.ValueKind == JsonValueKind.Number && prop.TryGetInt64(out var unix))
        {
            return unix > 10_000_000_000L
                ? DateTimeOffset.FromUnixTimeMilliseconds(unix)
                : DateTimeOffset.FromUnixTimeSeconds(unix);
        }

        return null;
    }
}
