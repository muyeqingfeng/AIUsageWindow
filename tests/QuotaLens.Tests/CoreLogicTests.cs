// 核心配额节奏预测与提醒评估器单元测试。
using QuotaLens.Core.Models;
using QuotaLens.Core.Services;
using Xunit;

namespace QuotaLens.Tests;

/// <summary>
/// 验证 QuotaPaceCalculator 与 AlertEvaluator 的边界行为与业务语义。
/// </summary>
public sealed class CoreLogicTests
{
    private static readonly DateTimeOffset BaseNow = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);

    /// <summary>
    /// 验证窗口时间流逝百分比与节奏评级。
    /// </summary>
    [Fact]
    public void PaceCalculator_EvaluatesElapsedAndPaceCorrectly()
    {
        var fastMeter = new QuotaMeter
        {
            Id = "5h",
            Label = "5h",
            Kind = QuotaMeterKind.RollingWindow,
            UsedPercent = 70.0,
            WindowDuration = TimeSpan.FromHours(5),
            ResetAtUtc = BaseNow.AddHours(2.5),
        };

        var elapsed = QuotaPaceCalculator.CalculateElapsedPercent(fastMeter, BaseNow);
        Assert.NotNull(elapsed);
        Assert.Equal(50.0, elapsed.Value, precision: 2);
        Assert.Equal(QuotaPaceLevel.Fast, QuotaPaceCalculator.EvaluatePace(fastMeter, BaseNow));

        var eta = QuotaPaceCalculator.EstimateTimeToExhaustion(fastMeter, BaseNow);
        Assert.NotNull(eta);
        Assert.True(eta.Value.TotalHours < 1.2 && eta.Value.TotalHours > 0.9);
    }

    /// <summary>
    /// 验证耗尽率低于时间推进时返回富余评级且不误报 ETA。
    /// </summary>
    [Fact]
    public void PaceCalculator_ComfortableMeterHasNoExhaustionEta()
    {
        var meter = new QuotaMeter
        {
            Id = "weekly",
            Label = "Weekly",
            Kind = QuotaMeterKind.RollingWindow,
            UsedPercent = 15.0,
            WindowDuration = TimeSpan.FromDays(7),
            ResetAtUtc = BaseNow.AddDays(3.5),
        };

        Assert.Equal(QuotaPaceLevel.Comfortable, QuotaPaceCalculator.EvaluatePace(meter, BaseNow));
        Assert.Null(QuotaPaceCalculator.EstimateTimeToExhaustion(meter, BaseNow));
    }

    /// <summary>
    /// 验证中英文倒计时格式化。
    /// </summary>
    [Fact]
    public void FormatCompactDuration_SupportsZhAndEn()
    {
        Assert.Equal("2天3小时", QuotaPaceCalculator.FormatCompactDuration(TimeSpan.FromHours(51), isChinese: true));
        Assert.Equal("2d 3h", QuotaPaceCalculator.FormatCompactDuration(TimeSpan.FromHours(51), isChinese: false));
        Assert.Equal("即将", QuotaPaceCalculator.FormatCompactDuration(TimeSpan.Zero, isChinese: true));
        Assert.Equal("now", QuotaPaceCalculator.FormatCompactDuration(TimeSpan.Zero, isChinese: false));
    }

    /// <summary>
    /// 验证低额度与临重置闲置提醒的触发及冷却防抖。
    /// </summary>
    [Fact]
    public void AlertEvaluator_FiresAndRespectsCooldown()
    {
        var evaluator = new AlertEvaluator(TimeSpan.FromHours(2));
        var settings = new AppSettings
        {
            EnableNotifications = true,
            LowQuotaThresholdPercent = 20,
            IdleResetReminderHours = 6,
            IdleResetMinRemainingPercent = 50,
        };

        var snap = new QuotaSnapshot
        {
            ProviderId = "chatgpt",
            DisplayName = "ChatGPT",
            Status = ProviderFetchStatus.Ok,
            FetchedAtUtc = BaseNow,
            Meters =
            [
                new QuotaMeter
                {
                    Id = "5h",
                    Label = "5h",
                    Kind = QuotaMeterKind.RollingWindow,
                    UsedPercent = 85,
                    ResetAtUtc = BaseNow.AddHours(2),
                },
                new QuotaMeter
                {
                    Id = "weekly",
                    Label = "Weekly",
                    Kind = QuotaMeterKind.RollingWindow,
                    UsedPercent = 20,
                    ResetAtUtc = BaseNow.AddHours(3),
                },
            ],
        };

        var first = evaluator.Evaluate(snap, settings, BaseNow);
        Assert.Contains(first, a => a.Kind == AlertKind.LowQuota);
        Assert.Contains(first, a => a.Kind == AlertKind.IdleResetWaste);

        // 冷却期内不应重复触发
        var second = evaluator.Evaluate(snap, settings, BaseNow.AddMinutes(30));
        Assert.Empty(second);

        // 超过冷却期后恢复触发
        var third = evaluator.Evaluate(snap, settings, BaseNow.AddHours(3));
        Assert.NotEmpty(third);
    }

    /// <summary>
    /// 验证推荐算法挑选剩余额度最充裕的真实健康账号。
    /// </summary>
    [Fact]
    public void RecommendBestAccount_PrefersHighestRemainingAndIgnoresDemo()
    {
        var candidates = new[]
        {
            new QuotaSnapshot
            {
                ProviderId = "demo",
                DisplayName = "Demo",
                Status = ProviderFetchStatus.Ok,
                IsDemoData = true,
                FetchedAtUtc = BaseNow,
                Meters = [new QuotaMeter { Id = "m", Label = "5h", Kind = QuotaMeterKind.RollingWindow, UsedPercent = 1 }],
            },
            new QuotaSnapshot
            {
                ProviderId = "chatgpt",
                DisplayName = "ChatGPT",
                Status = ProviderFetchStatus.Ok,
                FetchedAtUtc = BaseNow,
                Meters = [new QuotaMeter { Id = "m", Label = "5h", Kind = QuotaMeterKind.RollingWindow, UsedPercent = 60 }],
            },
            new QuotaSnapshot
            {
                ProviderId = "gemini",
                DisplayName = "Gemini",
                Status = ProviderFetchStatus.Ok,
                FetchedAtUtc = BaseNow,
                Meters = [new QuotaMeter { Id = "m", Label = "5h", Kind = QuotaMeterKind.RollingWindow, UsedPercent = 25 }],
            },
        };

        var best = QuotaPaceCalculator.RecommendBestAccount(candidates);
        Assert.NotNull(best);
        Assert.Equal("gemini", best.ProviderId);
    }
}
