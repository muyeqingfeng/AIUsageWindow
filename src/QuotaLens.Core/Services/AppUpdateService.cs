// 基于 GitHub Releases 的轻量安全更新服务：支持版本比对、SHA-256 校验与防路径穿越解压。
using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json;

namespace QuotaLens.Core.Services;

/// <summary>
/// 更新检查结果状态。
/// </summary>
public enum UpdateCheckStatus
{
    UpToDate,
    UpdateAvailable,
    Error,
}

/// <summary>
/// 封装一次 GitHub Releases 更新检查的结果详情。
/// </summary>
/// <remarks>
/// Attributes
/// ----------
/// Status : UpdateCheckStatus
///     检查结果分类。
/// CurrentVersion : Version
///     当前运行版本号。
/// LatestVersion : Version?
///     远端最新正式版本号。
/// TagName : string?
///     远端原始标签名（如 v0.1.3）。
/// ReleaseUrl : string?
///     GitHub Release 网页地址。
/// AssetName : string?
///     匹配的压缩包文件名。
/// AssetDownloadUrl : string?
///     匹配的压缩包直链地址。
/// AssetSizeBytes : long?
///     压缩包字节大小。
/// ChecksumsUrl : string?
///     SHA256SUMS.txt 下载地址。
/// ReleaseNotes : string?
///     简化后的更新说明文本。
/// ErrorMessage : string?
///     检查失败时的说明信息。
/// </remarks>
public sealed record UpdateCheckResult(
    UpdateCheckStatus Status,
    Version CurrentVersion,
    Version? LatestVersion = null,
    string? TagName = null,
    string? ReleaseUrl = null,
    string? AssetName = null,
    string? AssetDownloadUrl = null,
    long? AssetSizeBytes = null,
    string? ChecksumsUrl = null,
    string? ReleaseNotes = null,
    string? ErrorMessage = null);

/// <summary>
/// 提供版本解析、Release 响应解析、SHA-256 核验与安全解压功能。
/// </summary>
public sealed class AppUpdateService
{
    public const string DefaultRepository = "muyeqingfeng/AIUsageWindow";
    private const string ChecksumsFileName = "SHA256SUMS.txt";

    private readonly HttpClient _httpClient;
    private readonly string _repository;

    /// <summary>
    /// 初始化自动更新服务。
    /// </summary>
    /// <remarks>
    /// Parameters
    /// ----------
    /// httpClient : HttpClient?
    ///     可选外部 HttpClient，便于测试注入模拟响应。
    /// repository : string
    ///     GitHub 仓库标识（owner/repo）。
    /// </remarks>
    public AppUpdateService(HttpClient? httpClient = null, string repository = DefaultRepository)
    {
        _httpClient = httpClient ?? CreateDefaultClient();
        _repository = repository;
    }

    /// <summary>
    /// 查询远端最新正式版 Release 并与当前版本比对。
    /// </summary>
    /// <remarks>
    /// Parameters
    /// ----------
    /// currentVersion : Version
    ///     当前运行版本号。
    /// isPortablePackage : bool
    ///     当前是否为独立单文件便携版。
    /// cancellationToken : CancellationToken
    ///     取消令牌。
    ///
    /// Returns
    /// -------
    /// Task&lt;UpdateCheckResult&gt;
    ///     更新检查结果，网络或限速异常封装在 Error 状态中。
    /// </remarks>
    public async Task<UpdateCheckResult> CheckForUpdateAsync(
        Version currentVersion,
        bool isPortablePackage,
        CancellationToken cancellationToken = default)
    {
        var apiUri = new Uri($"https://api.github.com/repos/{_repository}/releases/latest");
        using var request = new HttpRequestMessage(HttpMethod.Get, apiUri);
        request.Headers.Accept.ParseAdd("application/vnd.github+json");
        request.Headers.UserAgent.ParseAdd($"QuotaLens/{currentVersion.ToString(3)}");

        try
        {
            using var response = await _httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
            if (response.StatusCode is HttpStatusCode.NotFound)
            {
                return new UpdateCheckResult(UpdateCheckStatus.UpToDate, currentVersion);
            }

            if (response.StatusCode == HttpStatusCode.Forbidden)
            {
                return new UpdateCheckResult(
                    UpdateCheckStatus.Error,
                    currentVersion,
                    ErrorMessage: "GitHub API rate limit reached.");
            }

            if (!response.IsSuccessStatusCode)
            {
                return new UpdateCheckResult(
                    UpdateCheckStatus.Error,
                    currentVersion,
                    ErrorMessage: $"HTTP {(int)response.StatusCode}");
            }

            var json = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            return ParseLatestReleaseJson(json, currentVersion, isPortablePackage);
        }
        catch (HttpRequestException ex)
        {
            return new UpdateCheckResult(UpdateCheckStatus.Error, currentVersion, ErrorMessage: ex.Message);
        }
        catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new UpdateCheckResult(UpdateCheckStatus.Error, currentVersion, ErrorMessage: "Request timed out.");
        }
    }

    /// <summary>
    /// 下载匹配的安装包、严格核验 SHA-256 并安全解压至临时目录。
    /// </summary>
    /// <remarks>
    /// Parameters
    /// ----------
    /// update : UpdateCheckResult
    ///     来自检查结果的可用更新信息。
    /// progress : IProgress&lt;double&gt;?
    ///     下载与解压进度报告器（0 到 100）。
    /// cancellationToken : CancellationToken
    ///     取消令牌。
    ///
    /// Returns
    /// -------
    /// Task&lt;string&gt;
    ///     校验并通过安全解压后的 staged 目录绝对路径。
    ///
    /// Raises
    /// ------
    /// InvalidOperationException
    ///     缺少安装包地址、SHA-256 校验文件缺失、哈希不匹配或检测到路径穿越时抛出。
    /// </remarks>
    public async Task<string> DownloadVerifyAndExtractAsync(
        UpdateCheckResult update,
        IProgress<double>? progress = null,
        string? mirrorPrefix = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(update.AssetDownloadUrl) || string.IsNullOrWhiteSpace(update.AssetName))
        {
            throw new InvalidOperationException("Release asset download URL is missing.");
        }

        if (string.IsNullOrWhiteSpace(update.ChecksumsUrl))
        {
            throw new InvalidOperationException("SHA256SUMS.txt is missing from this release.");
        }

        var safeTag = string.Concat((update.TagName ?? "latest").Where(c => char.IsLetterOrDigit(c) || c is '.' or '-' or '_'));
        var workDir = Path.Combine(Path.GetTempPath(), "QuotaLensUpdate", safeTag);
        var stagedDir = Path.Combine(workDir, "staged");
        var zipPath = Path.Combine(workDir, update.AssetName);

        if (Directory.Exists(workDir))
        {
            Directory.Delete(workDir, recursive: true);
        }

        Directory.CreateDirectory(workDir);

        try
        {
            progress?.Report(2);
            var checksumUri = BuildMirroredUri(update.ChecksumsUrl, mirrorPrefix);
            var assetUri = BuildMirroredUri(update.AssetDownloadUrl, mirrorPrefix);

            var checksumsText = await _httpClient.GetStringAsync(checksumUri, cancellationToken).ConfigureAwait(false);
            var expectedHash = ParseSha256Sums(checksumsText, update.AssetName);
            if (string.IsNullOrWhiteSpace(expectedHash))
            {
                throw new InvalidOperationException($"Checksum entry not found for {update.AssetName}.");
            }

            await DownloadFileAsync(assetUri, zipPath, update.AssetSizeBytes, progress, cancellationToken).ConfigureAwait(false);
            progress?.Report(88);

            var actualHash = ComputeFileSha256(zipPath);
            if (!string.Equals(actualHash, expectedHash, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("SHA-256 verification failed. The downloaded package was discarded.");
            }

            progress?.Report(94);
            ExtractZipSafely(zipPath, stagedDir);
            progress?.Report(100);
            return stagedDir;
        }
        catch
        {
            TryDeleteFile(zipPath);
            throw;
        }
    }

    /// <summary>
    /// 解析 GitHub Release JSON 并判断是否高于当前版本。
    /// </summary>
    /// <remarks>
    /// Parameters
    /// ----------
    /// json : string
    ///     releases/latest 接口返回的 JSON 字符串。
    /// currentVersion : Version
    ///     当前运行版本号。
    /// isPortablePackage : bool
    ///     是否优先匹配独立单文件便携包。
    ///
    /// Returns
    /// -------
    /// UpdateCheckResult
    ///     解析后的更新状态结果。
    /// </remarks>
    public static UpdateCheckResult ParseLatestReleaseJson(
        string json,
        Version currentVersion,
        bool isPortablePackage)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return new UpdateCheckResult(UpdateCheckStatus.Error, currentVersion, ErrorMessage: "Invalid release payload.");
            }

            if (TryGetBool(root, "draft") == true || TryGetBool(root, "prerelease") == true)
            {
                return new UpdateCheckResult(UpdateCheckStatus.UpToDate, currentVersion);
            }

            var tagName = TryGetString(root, "tag_name");
            var latestVersion = ParseVersionTag(tagName);
            if (latestVersion is null)
            {
                return new UpdateCheckResult(UpdateCheckStatus.Error, currentVersion, ErrorMessage: "Invalid tag_name format.");
            }

            var normalizedCurrent = NormalizeVersion(currentVersion);
            if (latestVersion <= normalizedCurrent)
            {
                return new UpdateCheckResult(
                    UpdateCheckStatus.UpToDate,
                    currentVersion,
                    LatestVersion: latestVersion,
                    TagName: tagName,
                    ReleaseUrl: TryGetString(root, "html_url"));
            }

            var targetSuffix = isPortablePackage ? "-win-x64-portable.zip" : "-win-x64-fdd.zip";
            string? assetName = null;
            string? assetUrl = null;
            long? assetSize = null;
            string? checksumsUrl = null;

            if (root.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
            {
                foreach (var asset in assets.EnumerateArray())
                {
                    var name = TryGetString(asset, "name");
                    var url = TryGetString(asset, "browser_download_url");
                    if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(url))
                    {
                        continue;
                    }

                    if (name.EndsWith(targetSuffix, StringComparison.OrdinalIgnoreCase))
                    {
                        assetName = name;
                        assetUrl = url;
                        assetSize = asset.TryGetProperty("size", out var s) && s.TryGetInt64(out var size) ? size : null;
                    }
                    else if (string.Equals(name, ChecksumsFileName, StringComparison.OrdinalIgnoreCase))
                    {
                        checksumsUrl = url;
                    }
                }
            }

            var rawNotes = TryGetString(root, "body");
            var notes = string.IsNullOrWhiteSpace(rawNotes)
                ? null
                : rawNotes.Length > 400 ? rawNotes[..400].Trim() + "…" : rawNotes.Trim();

            return new UpdateCheckResult(
                UpdateCheckStatus.UpdateAvailable,
                currentVersion,
                LatestVersion: latestVersion,
                TagName: tagName,
                ReleaseUrl: TryGetString(root, "html_url"),
                AssetName: assetName,
                AssetDownloadUrl: assetUrl,
                AssetSizeBytes: assetSize,
                ChecksumsUrl: checksumsUrl,
                ReleaseNotes: notes);
        }
        catch (JsonException ex)
        {
            return new UpdateCheckResult(UpdateCheckStatus.Error, currentVersion, ErrorMessage: ex.Message);
        }
    }

    /// <summary>
    /// 从版本标签（如 v0.1.3、0.2.0+abc、v1.0-beta）提取可比较的三段或四段版本号。
    /// </summary>
    /// <remarks>
    /// Parameters
    /// ----------
    /// tag : string?
    ///     待解析的版本标签字符串。
    ///
    /// Returns
    /// -------
    /// Version?
    ///     归一化后的版本号对象；无法解析时返回 null。
    /// </remarks>
    public static Version? ParseVersionTag(string? tag)
    {
        if (string.IsNullOrWhiteSpace(tag))
        {
            return null;
        }

        var cleaned = tag.Trim().TrimStart('v', 'V');
        var plusIdx = cleaned.IndexOf('+');
        if (plusIdx >= 0)
        {
            cleaned = cleaned[..plusIdx];
        }

        var dashIdx = cleaned.IndexOf('-');
        if (dashIdx >= 0)
        {
            cleaned = cleaned[..dashIdx];
        }

        if (!Version.TryParse(cleaned, out var parsed))
        {
            return null;
        }

        return NormalizeVersion(parsed);
    }

    /// <summary>
    /// 从 SHA256SUMS.txt 文本中查找指定文件的期望哈希值。
    /// </summary>
    /// <remarks>
    /// Parameters
    /// ----------
    /// content : string
    ///     校验文件完整文本。
    /// targetFileName : string
    ///     目标压缩包文件名。
    ///
    /// Returns
    /// -------
    /// string?
    ///     小写的 64 位十六进制 SHA-256 字符串；未找到时返回 null。
    /// </remarks>
    public static string? ParseSha256Sums(string content, string targetFileName)
    {
        foreach (var rawLine in content.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            var line = rawLine.Trim().TrimStart('\uFEFF');
            if (line.Length < 65)
            {
                continue;
            }

            var parts = line.Split([' ', '\t'], 2, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2)
            {
                continue;
            }

            var hash = parts[0].Trim();
            var fileName = parts[1].Trim().TrimStart('*');
            if (hash.Length == 64 && string.Equals(fileName, targetFileName, StringComparison.OrdinalIgnoreCase))
            {
                return hash.ToLowerInvariant();
            }
        }

        return null;
    }

    /// <summary>
    /// 将 ZIP 文件安全解压到指定目录，拒绝任何试图越界写入的条目。
    /// </summary>
    /// <remarks>
    /// Parameters
    /// ----------
    /// zipPath : string
    ///     待解压 ZIP 文件路径。
    /// destinationDir : string
    ///     目标解压目录。
    ///
    /// Raises
    /// ------
    /// InvalidOperationException
    ///     检测到 Zip Slip 路径穿越条目时抛出。
    /// </remarks>
    public static void ExtractZipSafely(string zipPath, string destinationDir)
    {
        var fullDest = Path.GetFullPath(destinationDir);
        if (!fullDest.EndsWith(Path.DirectorySeparatorChar))
        {
            fullDest += Path.DirectorySeparatorChar;
        }

        Directory.CreateDirectory(fullDest);
        using var archive = ZipFile.OpenRead(zipPath);
        foreach (var entry in archive.Entries)
        {
            var destinationPath = Path.GetFullPath(Path.Combine(fullDest, entry.FullName));
            if (!destinationPath.StartsWith(fullDest, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException($"Unsafe archive entry detected: {entry.FullName}");
            }

            if (string.IsNullOrEmpty(entry.Name))
            {
                Directory.CreateDirectory(destinationPath);
                continue;
            }

            var parent = Path.GetDirectoryName(destinationPath);
            if (!string.IsNullOrEmpty(parent))
            {
                Directory.CreateDirectory(parent);
            }

            entry.ExtractToFile(destinationPath, overwrite: true);
        }
    }

    /// <summary>
    /// 按可选 HTTPS 镜像前缀构造下载地址；仅对 github.com 域名生效。
    /// </summary>
    /// <remarks>
    /// Parameters
    /// ----------
    /// originalUrl : string
    ///     原始 GitHub 资源地址。
    /// mirrorPrefix : string?
    ///     可选镜像前缀（如 https://gh-proxy.com）。
    ///
    /// Returns
    /// -------
    /// Uri
    ///     最终请求地址。
    /// </remarks>
    public static Uri BuildMirroredUri(string originalUrl, string? mirrorPrefix)
    {
        if (string.IsNullOrWhiteSpace(mirrorPrefix))
        {
            return new Uri(originalUrl);
        }

        var prefix = mirrorPrefix.Trim().TrimEnd('/');
        if (!prefix.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            return new Uri(originalUrl);
        }

        return originalUrl.StartsWith("https://github.com/", StringComparison.OrdinalIgnoreCase)
            ? new Uri($"{prefix}/{originalUrl}")
            : new Uri(originalUrl);
    }

    private async Task DownloadFileAsync(
        Uri url,
        string destinationPath,
        long? expectedSize,
        IProgress<double>? progress,
        CancellationToken cancellationToken)
    {
        using var response = await _httpClient.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();

        var totalBytes = response.Content.Headers.ContentLength ?? expectedSize ?? -1;
        await using var source = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        await using var target = new FileStream(destinationPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true);

        var buffer = new byte[81920];
        long totalRead = 0;
        int bytesRead;
        while ((bytesRead = await source.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
        {
            await target.WriteAsync(buffer.AsMemory(0, bytesRead), cancellationToken).ConfigureAwait(false);
            totalRead += bytesRead;
            if (totalBytes > 0)
            {
                var pct = 5.0 + (80.0 * totalRead / totalBytes);
                progress?.Report(Math.Clamp(pct, 5.0, 85.0));
            }
        }
    }

    private static string ComputeFileSha256(string filePath)
    {
        using var stream = File.OpenRead(filePath);
        var hash = SHA256.HashData(stream);
        return Convert.ToHexStringLower(hash);
    }

    private static Version NormalizeVersion(Version v)
    {
        var minor = Math.Max(0, v.Minor);
        var build = Math.Max(0, v.Build);
        var rev = Math.Max(0, v.Revision);
        return rev > 0 ? new Version(v.Major, minor, build, rev) : new Version(v.Major, minor, build);
    }

    private static string? TryGetString(JsonElement obj, string name) =>
        obj.TryGetProperty(name, out var prop) && prop.ValueKind == JsonValueKind.String ? prop.GetString() : null;

    private static bool? TryGetBool(JsonElement obj, string name) =>
        obj.TryGetProperty(name, out var prop)
            ? prop.ValueKind switch { JsonValueKind.True => true, JsonValueKind.False => false, _ => null }
            : null;

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
            // 清理临时文件失败不影响主错误传播
        }
    }

    private static HttpClient CreateDefaultClient()
    {
        var client = new HttpClient
        {
            Timeout = TimeSpan.FromMinutes(3),
        };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("QuotaLens-Updater/1.0");
        return client;
    }
}
