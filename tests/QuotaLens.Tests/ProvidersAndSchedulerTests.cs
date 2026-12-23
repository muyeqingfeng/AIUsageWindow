// 服务商 JSON 解析器与调度器隔离性单元测试（全部使用虚构脱敏样例数据）。
using QuotaLens.Core.Abstractions;
using QuotaLens.Core.Models;
using QuotaLens.Core.Services;
using QuotaLens.Providers.ChatGpt;
using QuotaLens.Providers.Gemini;
using Xunit;

namespace QuotaLens.Tests;

/// <summary>
/// 验证 ChatGPT / Gemini 解析器与 QuotaScheduler 退避隔离逻辑。
/// </summary>
public sealed class ProvidersAndSchedulerTests
{
    private static readonly DateTimeOffset BaseNow = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);

    /// <summary>
    /// 验证 ChatGPT usage 标准双窗口与点数余额解析。
    /// </summary>
    [Fact]
    public void ChatGptParser_ParsesDualWindowsAndCredits()
    {
        var resetUnix = BaseNow.AddHours(3).ToUnixTimeSeconds();
        var weeklyResetUnix = BaseNow.AddDays(5).ToUnixTimeSeconds();
        var sampleJson = $$"""
        {
          "plan_type": "plus",
          "rate_limit": {
            "allowed": true,
            "limit_reached": false,
            "primary_window": {
              "used_percent": 32.5,
              "limit_window_seconds": 18000,
              "reset_at": {{resetUnix}}
            },
            "secondary_window": {
              "used_percent": 58,
              "limit_window_seconds": 604800,
              "reset_at": {{weeklyResetUnix}}
            }
          },
          "credits": {
            "has_credits": true,
            "unlimited": false,
            "balance": "12.50"
          }
        }
        """;

        var snap = ChatGptQuotaParser.ParseUsageResponse(sampleJson, BaseNow, "test");
        Assert.Equal(ProviderFetchStatus.Ok, snap.Status);
        Assert.Equal("Plus", snap.PlanName);
        Assert.Equal(3, snap.Meters.Count);
        Assert.Equal("5h", snap.Meters[0].Label);
        Assert.Equal(32.5, snap.Meters[0].UsedPercent);
        Assert.Equal("Weekly", snap.Meters[1].Label);
        Assert.Equal(12.50m, snap.Meters[2].BalanceAmount);
    }

    /// <summary>
    /// 验证 Codex auth.json 解析能正确区分 OAuth 令牌与纯 API Key。
    /// </summary>
    [Fact]
    public void ChatGptParser_ParsesCodexAuthJson()
    {
        const string authJson = """
        {
          "auth_mode": "chatgpt",
          "OPENAI_API_KEY": null,
          "tokens": {
            "access_token": "fake-token-for-unit-test",
            "account_id": "fake-account-id"
          }
        }
        """;

        var creds = ChatGptQuotaParser.ParseCodexAuthJson(authJson);
        Assert.NotNull(creds);
        Assert.Equal("fake-token-for-unit-test", creds.AccessToken);
        Assert.Equal("fake-account-id", creds.AccountId);
        Assert.False(creds.HasApiKey);
    }

    /// <summary>
    /// 验证官方 agy usage --json 解析及短窗口优先排序。
    /// </summary>
    [Fact]
    public void GeminiParser_ParsesAgyUsageJsonAndSortsShortWindowFirst()
    {
        const string sampleJson = """
        {
          "status": "SUCCESS",
          "command": {
            "name": "usage",
            "data": {
              "groups": [
                {
                  "name": "Gemini Models",
                  "buckets": [
                    {
                      "id": "weekly-bucket",
                      "name": "Weekly Limit Remaining",
                      "window": "weekly",
                      "remaining_fraction": 0.60,
                      "reset_time": "2026-06-06T00:00:00Z"
                    },
                    {
                      "id": "five-hour-bucket",
                      "name": "Five Hour Limit Remaining",
                      "window": "five_hour",
                      "remaining_fraction": 0.85,
                      "reset_time": "2026-06-01T15:00:00Z"
                    }
                  ]
                }
              ]
            }
          }
        }
        """;

        var snap = GeminiQuotaParser.ParseAgyUsageJson(sampleJson, BaseNow);
        Assert.Equal(ProviderFetchStatus.Ok, snap.Status);
        Assert.Equal(2, snap.Meters.Count);
        Assert.Equal("5h", snap.Meters[0].Label);
        Assert.Equal(15.0, snap.Meters[0].UsedPercent!.Value, precision: 2);
        Assert.Equal("Weekly", snap.Meters[1].Label);
        Assert.Equal(40.0, snap.Meters[1].UsedPercent!.Value, precision: 2);
    }

    /// <summary>
    /// 验证 agy 多分组输出先按分组聚拢且自动去重重复桶 ID。
    /// </summary>
    [Fact]
    public void GeminiParser_GroupsMultipleModelGroupsAndDeduplicatesIds()
    {
        const string sampleJson = """
        {
          "status": "SUCCESS",
          "command": {
            "name": "usage",
            "data": {
              "groups": [
                {
                  "name": "Other Models",
                  "buckets": [
                    { "id": "other-w", "window": "weekly", "remaining_fraction": 1.0 },
                    { "id": "other-5h", "window": "5h", "remaining_fraction": 1.0 }
                  ]
                },
                {
                  "name": "Gemini Models",
                  "buckets": [
                    { "id": "gem-w", "window": "weekly", "remaining_fraction": 0.59, "reset_time": "2026-06-06T00:00:00Z" },
                    { "id": "gem-5h", "window": "5h", "remaining_fraction": 0.83, "reset_time": "2026-06-01T15:00:00Z" },
                    { "id": "gem-5h", "window": "5h", "remaining_fraction": 0.83, "reset_time": "2026-06-01T15:00:00Z" }
                  ]
                }
              ]
            }
          }
        }
        """;

        var snap = GeminiQuotaParser.ParseAgyUsageJson(sampleJson, BaseNow);
        Assert.Equal(ProviderFetchStatus.Ok, snap.Status);
        Assert.Equal(4, snap.Meters.Count);
        Assert.Equal("Gemini Models", snap.Meters[0].GroupName);
        Assert.Equal("5h", snap.Meters[0].Label);
        Assert.Equal("Gemini Models", snap.Meters[1].GroupName);
        Assert.Equal("Weekly", snap.Meters[1].Label);
        Assert.Equal("Other Models", snap.Meters[2].GroupName);
        Assert.Equal("5h", snap.Meters[2].Label);
        Assert.Equal("Other Models", snap.Meters[3].GroupName);
        Assert.Equal("Weekly", snap.Meters[3].Label);
    }

    /// <summary>
    /// 验证 Cloud Code retrieveUserQuota 响应解析。
    /// </summary>
    [Fact]
    public void GeminiParser_ParsesCloudCodeQuotaJson()
    {
        const string sampleJson = """
        {
          "buckets": [
            {
              "modelId": "gemini-2.5-pro",
              "remainingFraction": 0.4,
              "resetTime": "2026-06-02T00:00:00Z"
            }
          ]
        }
        """;

        var snap = GeminiQuotaParser.ParseCloudCodeQuotaJson(sampleJson, "Standard", BaseNow);
        Assert.Equal(ProviderFetchStatus.Ok, snap.Status);
        Assert.Equal("Standard", snap.PlanName);
        Assert.Single(snap.Meters);
        Assert.Equal(60.0, snap.Meters[0].UsedPercent!.Value, precision: 2);
    }

    /// <summary>
    /// 验证调度器指数退避封顶与单服务商异常隔离。
    /// </summary>
    [Fact]
    public async Task Scheduler_IsolatesProviderFailureAndCapsBackoff()
    {
        Assert.Equal(TimeSpan.FromSeconds(30), QuotaScheduler.CalculateBackoff(1));
        Assert.Equal(TimeSpan.FromSeconds(60), QuotaScheduler.CalculateBackoff(2));
        Assert.Equal(TimeSpan.FromSeconds(900), QuotaScheduler.CalculateBackoff(10));

        var settings = new AppSettings
        {
            EnabledProviders = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "failing", "healthy" },
        };

        await using var scheduler = new QuotaScheduler(
            [
                new StubProvider("failing", _ => throw new InvalidOperationException("boom")),
                new StubProvider("healthy", now => Task.FromResult(new QuotaSnapshot
                {
                    ProviderId = "healthy",
                    DisplayName = "Healthy",
                    Status = ProviderFetchStatus.Ok,
                    FetchedAtUtc = now,
                })),
            ],
            new EmptySecretStore(),
            () => settings,
            () => BaseNow);

        await scheduler.RefreshAllAsync();
        var snapshots = scheduler.GetSnapshots();
        Assert.Contains(snapshots, s => s.ProviderId == "failing" && s.Status == ProviderFetchStatus.Unavailable);
        Assert.Contains(snapshots, s => s.ProviderId == "healthy" && s.Status == ProviderFetchStatus.Ok);
    }

    private sealed class StubProvider(string id, Func<DateTimeOffset, Task<QuotaSnapshot>> handler) : IQuotaProvider
    {
        public ProviderDescriptor Descriptor { get; } = new(id, id, "Subscription", "#38BDF8");

        public Task<QuotaSnapshot> FetchQuotaAsync(ProviderFetchContext context, CancellationToken cancellationToken) =>
            handler(context.NowUtc);
    }

    private sealed class EmptySecretStore : ISecretStore
    {
        public string? GetSecret(string key) => null;

        public void SetSecret(string key, string? value)
        {
        }

        public bool HasSecret(string key) => false;
    }
}
