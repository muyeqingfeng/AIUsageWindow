// 新增服务商 JSON 解析器、快捷键解析器与镜像 URL 构造单元测试（全部使用脱敏虚构数据）。
using QuotaLens.Core.Models;
using QuotaLens.Core.Services;
using QuotaLens.Providers.Claude;
using QuotaLens.Providers.DeepSeek;
using QuotaLens.Providers.Glm;
using QuotaLens.Providers.Kimi;
using QuotaLens.Providers.OpenRouter;
using Xunit;

namespace QuotaLens.Tests;

/// <summary>
/// 验证 Claude/DeepSeek/OpenRouter/GLM/Kimi 解析与 HotkeyParser、镜像地址逻辑。
/// </summary>
public sealed class NewProvidersAndHotkeyTests
{
    private static readonly DateTimeOffset BaseNow = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);

    /// <summary>
    /// 验证 DeepSeek 官方余额接口解析。
    /// </summary>
    [Fact]
    public void DeepSeekParser_ParsesBalanceInfos()
    {
        const string json = """
        {
          "is_available": true,
          "balance_infos": [
            { "currency": "CNY", "total_balance": "42.80", "granted_balance": "10.00", "topped_up_balance": "32.80" }
          ]
        }
        """;

        var snap = DeepSeekProvider.ParseBalanceJson(json, BaseNow);
        Assert.Equal(ProviderFetchStatus.Ok, snap.Status);
        Assert.Single(snap.Meters);
        Assert.Equal(42.80m, snap.Meters[0].BalanceAmount);
        Assert.Equal("CNY", snap.Meters[0].BalanceUnit);
    }

    /// <summary>
    /// 验证 OpenRouter 余额与已用百分比计算。
    /// </summary>
    [Fact]
    public void OpenRouterParser_CalculatesRemainingAndUsedPercent()
    {
        const string json = """{ "data": { "total_credits": 20.0, "total_usage": 5.0 } }""";
        var snap = OpenRouterProvider.ParseCreditsJson(json, BaseNow);
        Assert.Equal(ProviderFetchStatus.Ok, snap.Status);
        Assert.Equal(15.0m, snap.Meters[0].BalanceAmount);
        Assert.Equal(25.0, snap.Meters[0].UsedPercent!.Value, precision: 2);
    }

    /// <summary>
    /// 验证 Claude Code OAuth usage 双窗口解析。
    /// </summary>
    [Fact]
    public void ClaudeParser_ParsesFiveHourAndWeeklyWindows()
    {
        const string json = """
        {
          "five_hour": { "utilization": 34.5, "resets_at": "2026-06-01T15:00:00Z" },
          "seven_day": { "utilization": 62.0, "resets_at": "2026-06-05T00:00:00Z" }
        }
        """;

        var snap = ClaudeCodeProvider.ParseUsageJson(json, BaseNow, "test");
        Assert.Equal(ProviderFetchStatus.Ok, snap.Status);
        Assert.Equal(2, snap.Meters.Count);
        Assert.Equal("5h", snap.Meters[0].Label);
        Assert.Equal(34.5, snap.Meters[0].UsedPercent!.Value, precision: 2);
        Assert.Equal("Weekly", snap.Meters[1].Label);
    }

    /// <summary>
    /// 验证 GLM Coding Plan 限额列表解析。
    /// </summary>
    [Fact]
    public void GlmParser_ParsesTokenAndTimeLimits()
    {
        var resetMs = BaseNow.AddHours(3).ToUnixTimeMilliseconds();
        var json = $$"""
        {
          "data": {
            "limits": [
              { "type": "TOKENS_LIMIT", "percentage": 28.0, "nextResetTime": {{resetMs}} },
              { "type": "TIME_LIMIT", "percentage": 55.0, "nextResetTime": {{resetMs}} }
            ]
          }
        }
        """;

        var snap = GlmProvider.ParseQuotaJson(json, BaseNow);
        Assert.Equal(ProviderFetchStatus.Ok, snap.Status);
        Assert.Equal(2, snap.Meters.Count);
        Assert.Equal("5h", snap.Meters[0].Label);
        Assert.Equal(28.0, snap.Meters[0].UsedPercent!.Value, precision: 2);
    }

    /// <summary>
    /// 验证 Kimi 余额接口解析。
    /// </summary>
    [Fact]
    public void KimiParser_ParsesAvailableBalance()
    {
        const string json = """{ "data": { "available_balance": 18.75, "voucher_balance": 5.0, "cash_balance": 13.75 } }""";
        var snap = KimiProvider.ParseBalanceJson(json, BaseNow);
        Assert.Equal(ProviderFetchStatus.Ok, snap.Status);
        Assert.Equal(18.75m, snap.Meters[0].BalanceAmount);
        Assert.Equal("CNY", snap.Meters[0].BalanceUnit);
    }

    /// <summary>
    /// 验证快捷键组合解析与非法输入拒绝。
    /// </summary>
    [Fact]
    public void HotkeyParser_ParsesValidAndRejectsInvalid()
    {
        var parsed = HotkeyParser.Parse("ctrl+alt+shift+q");
        Assert.NotNull(parsed);
        Assert.True(parsed.Ctrl && parsed.Alt && parsed.Shift);
        Assert.Equal("Ctrl+Alt+Shift+Q", parsed.DisplayText);

        var fn = HotkeyParser.Parse("Alt+F12");
        Assert.NotNull(fn);
        Assert.Equal((uint)0x7B, fn.VirtualKey);

        Assert.Null(HotkeyParser.Parse("Q"));
        Assert.Null(HotkeyParser.Parse("Ctrl+Alt"));
        Assert.Null(HotkeyParser.Parse("Ctrl+UnknownKey"));
    }

    /// <summary>
    /// 验证 GitHub 镜像前缀仅作用于 HTTPS github.com 下载链接。
    /// </summary>
    [Fact]
    public void BuildMirroredUri_AppliesHttpsMirrorSafely()
    {
        var orig = "https://github.com/muyeqingfeng/AIUsageWindow/releases/download/v0.2.0/app.zip";
        var mirrored = AppUpdateService.BuildMirroredUri(orig, "https://mirror.example.com/");
        Assert.Equal($"https://mirror.example.com/{orig}", mirrored.AbsoluteUri);

        // 非 HTTPS 前缀必须被忽略以防降级劫持
        var unsafeIgnored = AppUpdateService.BuildMirroredUri(orig, "http://insecure.example.com");
        Assert.Equal(orig, unsafeIgnored.AbsoluteUri);
    }

    /// <summary>
    /// 验证旧版 FloatingAlwaysOnTop 配置会自动迁移至 FloatingLayer。
    /// </summary>
    [Fact]
    public void AppSettings_MigratesLegacyAlwaysOnTopFlag()
    {
        var settings = new AppSettings { FloatingAlwaysOnTop = true };
        settings.Normalize();
        Assert.Equal(FloatingWindowLayer.Topmost, settings.FloatingLayer);
        Assert.Null(settings.FloatingAlwaysOnTop);

        settings.FloatingAlwaysOnTop = false;
        settings.Normalize();
        Assert.Equal(FloatingWindowLayer.Desktop, settings.FloatingLayer);
    }
}
