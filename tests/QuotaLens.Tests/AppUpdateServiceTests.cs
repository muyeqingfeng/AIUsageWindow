// 自动更新服务单元测试：覆盖版本解析、Release 资产匹配、SHA-256 核验与防路径穿越解压。
using System.IO.Compression;
using System.Net;
using System.Text;
using QuotaLens.Core.Services;
using Xunit;

namespace QuotaLens.Tests;

/// <summary>
/// 验证 AppUpdateService 的版本比较、校验解析与解压安全性。
/// </summary>
public sealed class AppUpdateServiceTests
{
    /// <summary>
    /// 验证常见版本标签格式的解析与归一化结果。
    /// </summary>
    [Fact]
    public void ParseVersionTag_HandlesCommonFormats()
    {
        Assert.Equal(new Version(0, 1, 3), AppUpdateService.ParseVersionTag("v0.1.3"));
        Assert.Equal(new Version(1, 2, 0), AppUpdateService.ParseVersionTag("1.2.0+abc1234"));
        Assert.Equal(new Version(2, 0, 1), AppUpdateService.ParseVersionTag("V2.0.1-beta.1"));
        Assert.Null(AppUpdateService.ParseVersionTag("invalid-tag"));
        Assert.Null(AppUpdateService.ParseVersionTag(null));
    }

    /// <summary>
    /// 验证 Release JSON 解析能按包类型精确匹配资产并过滤预发布版。
    /// </summary>
    [Fact]
    public void ParseLatestReleaseJson_MatchesPortableAndFddAssets()
    {
        const string releaseJson = """
        {
          "tag_name": "v0.2.0",
          "html_url": "https://github.com/example/repo/releases/tag/v0.2.0",
          "draft": false,
          "prerelease": false,
          "body": "Bug fixes and improvements",
          "assets": [
            {
              "name": "QuotaLens-v0.2.0-win-x64-portable.zip",
              "browser_download_url": "https://example.com/portable.zip",
              "size": 75000000
            },
            {
              "name": "QuotaLens-v0.2.0-win-x64-fdd.zip",
              "browser_download_url": "https://example.com/fdd.zip",
              "size": 500000
            },
            {
              "name": "SHA256SUMS.txt",
              "browser_download_url": "https://example.com/SHA256SUMS.txt"
            }
          ]
        }
        """;

        var portable = AppUpdateService.ParseLatestReleaseJson(releaseJson, new Version(0, 1, 2), isPortablePackage: true);
        Assert.Equal(UpdateCheckStatus.UpdateAvailable, portable.Status);
        Assert.Equal("QuotaLens-v0.2.0-win-x64-portable.zip", portable.AssetName);
        Assert.Equal("https://example.com/SHA256SUMS.txt", portable.ChecksumsUrl);

        var fdd = AppUpdateService.ParseLatestReleaseJson(releaseJson, new Version(0, 1, 2), isPortablePackage: false);
        Assert.Equal("QuotaLens-v0.2.0-win-x64-fdd.zip", fdd.AssetName);

        var sameVer = AppUpdateService.ParseLatestReleaseJson(releaseJson, new Version(0, 2, 0), isPortablePackage: true);
        Assert.Equal(UpdateCheckStatus.UpToDate, sameVer.Status);
    }

    /// <summary>
    /// 验证草稿与预发布版本不会被误判为正式更新。
    /// </summary>
    [Fact]
    public void ParseLatestReleaseJson_IgnoresPrereleaseAndDraft()
    {
        const string preJson = """{ "tag_name": "v9.9.9", "prerelease": true, "draft": false }""";
        var result = AppUpdateService.ParseLatestReleaseJson(preJson, new Version(0, 1, 0), isPortablePackage: true);
        Assert.Equal(UpdateCheckStatus.UpToDate, result.Status);
    }

    /// <summary>
    /// 验证 SHA256SUMS.txt 解析支持大小写与二进制星号前缀。
    /// </summary>
    [Fact]
    public void ParseSha256Sums_FindsMatchingHash()
    {
        var hash = new string('A', 64);
        var sums = $"{hash}  *QuotaLens-v0.2.0-win-x64-fdd.zip\n{new string('b', 64)}  other.zip";
        var parsed = AppUpdateService.ParseSha256Sums(sums, "QuotaLens-v0.2.0-win-x64-fdd.zip");
        Assert.Equal(hash.ToLowerInvariant(), parsed);
        Assert.Null(AppUpdateService.ParseSha256Sums(sums, "missing.zip"));
    }

    /// <summary>
    /// 验证安全解压能拦截试图逃逸目标目录的 Zip Slip 恶意条目。
    /// </summary>
    [Fact]
    public void ExtractZipSafely_RejectsPathTraversalEntry()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"quotalens-zip-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        var zipPath = Path.Combine(tempDir, "malicious.zip");
        var destDir = Path.Combine(tempDir, "out");

        try
        {
            using (var zip = ZipFile.Open(zipPath, ZipArchiveMode.Create))
            {
                var entry = zip.CreateEntry("../evil.txt");
                using var writer = new StreamWriter(entry.Open(), Encoding.UTF8);
                writer.Write("blocked");
            }

            Assert.Throws<InvalidOperationException>(() => AppUpdateService.ExtractZipSafely(zipPath, destDir));
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    /// <summary>
    /// 验证 HTTP 403 限速响应被优雅封装为 Error 状态而非抛出异常。
    /// </summary>
    [Fact]
    public async Task CheckForUpdateAsync_HandlesRateLimitGracefully()
    {
        using var client = new HttpClient(new StubHandler(HttpStatusCode.Forbidden, "{}"));
        var service = new AppUpdateService(client);
        var result = await service.CheckForUpdateAsync(new Version(0, 1, 0), isPortablePackage: true);
        Assert.Equal(UpdateCheckStatus.Error, result.Status);
        Assert.NotNull(result.ErrorMessage);
    }

    private sealed class StubHandler(HttpStatusCode code, string body) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(code) { Content = new StringContent(body) });
    }
}
