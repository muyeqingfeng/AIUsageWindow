// 内置演示数据服务商与工厂方法，供开源贡献者调试 UI 及新用户零凭据体验。
using QuotaLens.Core.Abstractions;
using QuotaLens.Core.Models;
using QuotaLens.Providers.ChatGpt;
using QuotaLens.Providers.Claude;
using QuotaLens.Providers.DeepSeek;
using QuotaLens.Providers.Gemini;
using QuotaLens.Providers.Glm;
using QuotaLens.Providers.Kimi;
using QuotaLens.Providers.OpenRouter;

namespace QuotaLens.Providers.Demo;

/// <summary>
/// 生成纯虚构的多平台配额快照，覆盖海外订阅、国内 Coding Plan 与按量 API 余额。
/// </summary>
public sealed class DemoQuotaProvider : IQuotaProvider
{
    /// <summary>
    /// 初始化演示服务商适配器。
    /// </summary>
    /// <remarks>
    /// Parameters
    /// ----------
    /// descriptor : ProviderDescriptor
    ///     演示服务商描述符（Category 应为 Demo）。
    /// factory : Func&lt;DateTimeOffset, QuotaSnapshot&gt;
    ///     基于当前时间生成虚构快照的委托。
    /// </remarks>
    public DemoQuotaProvider(ProviderDescriptor descriptor, Func<DateTimeOffset, QuotaSnapshot> factory)
    {
        Descriptor = descriptor;
        _factory = factory;
    }

    private readonly Func<DateTimeOffset, QuotaSnapshot> _factory;

    /// <summary>
    /// 获取演示服务商元信息。
    /// </summary>
    public ProviderDescriptor Descriptor { get; }

    /// <summary>
    /// 返回一份基于当前时间的虚构配额快照。
    /// </summary>
    /// <remarks>
    /// Parameters
    /// ----------
    /// context : ProviderFetchContext
    ///     拉取上下文。
    /// cancellationToken : CancellationToken
    ///     取消令牌。
    ///
    /// Returns
    /// -------
    /// Task&lt;QuotaSnapshot&gt;
    ///     虚构的演示快照。
    /// </remarks>
    public Task<QuotaSnapshot> FetchQuotaAsync(ProviderFetchContext context, CancellationToken cancellationToken)
    {
        return Task.FromResult(_factory(context.NowUtc));
    }
}

/// <summary>
/// 集中创建内置的真实与演示服务商列表，方便后续插件化扩展。
/// </summary>
public static class QuotaProviderRegistry
{
    /// <summary>
    /// 构建默认注册的全部服务商适配器实例。
    /// </summary>
    /// <remarks>
    /// Returns
    /// -------
    /// IReadOnlyList&lt;IQuotaProvider&gt;
    ///     包含真实适配器与可选演示适配器的集合。
    /// </remarks>
    public static IReadOnlyList<IQuotaProvider> CreateDefaultProviders() =>
    [
        new ChatGptCodexProvider(),
        new GeminiQuotaProvider(),
        new ClaudeCodeProvider(),
        new DeepSeekProvider(),
        new OpenRouterProvider(),
        new GlmProvider(),
        new KimiProvider(),
        new DemoQuotaProvider(
            new ProviderDescriptor("demo-claude", "Claude Code", "Demo", "#D97757"),
            now => new QuotaSnapshot
            {
                ProviderId = "demo-claude",
                DisplayName = "Claude Code",
                PlanName = "Max (Demo)",
                Status = ProviderFetchStatus.Ok,
                SourceChannel = "Demo",
                FetchedAtUtc = now,
                IsDemoData = true,
                AccentColorHex = "#D97757",
                Meters =
                [
                    new QuotaMeter
                    {
                        Id = "5h",
                        Label = "5h",
                        Kind = QuotaMeterKind.RollingWindow,
                        UsedPercent = 72.0,
                        WindowDuration = TimeSpan.FromHours(5),
                        ResetAtUtc = now.AddHours(2).AddMinutes(15),
                    },
                    new QuotaMeter
                    {
                        Id = "weekly",
                        Label = "Weekly",
                        Kind = QuotaMeterKind.RollingWindow,
                        UsedPercent = 41.0,
                        WindowDuration = TimeSpan.FromDays(7),
                        ResetAtUtc = now.AddDays(3).AddHours(10),
                    },
                ],
            }),
        new DemoQuotaProvider(
            new ProviderDescriptor("demo-deepseek", "DeepSeek API", "Demo", "#4F6BED"),
            now => new QuotaSnapshot
            {
                ProviderId = "demo-deepseek",
                DisplayName = "DeepSeek API",
                PlanName = "Balance (Demo)",
                Status = ProviderFetchStatus.Ok,
                SourceChannel = "Demo",
                FetchedAtUtc = now,
                IsDemoData = true,
                AccentColorHex = "#4F6BED",
                Meters =
                [
                    new QuotaMeter
                    {
                        Id = "balance",
                        Label = "Balance",
                        Kind = QuotaMeterKind.CreditBalance,
                        BalanceAmount = 38.45m,
                        BalanceUnit = "CNY",
                        UsedPercent = 23.0,
                    },
                ],
            }),
        new DemoQuotaProvider(
            new ProviderDescriptor("demo-glm", "GLM Coding Plan", "Demo", "#0EA5E9"),
            now => new QuotaSnapshot
            {
                ProviderId = "demo-glm",
                DisplayName = "GLM Coding Plan",
                PlanName = "Pro (Demo)",
                Status = ProviderFetchStatus.Ok,
                SourceChannel = "Demo",
                FetchedAtUtc = now,
                IsDemoData = true,
                AccentColorHex = "#0EA5E9",
                Meters =
                [
                    new QuotaMeter
                    {
                        Id = "5h",
                        Label = "5h",
                        Kind = QuotaMeterKind.FixedCycle,
                        UsedPercent = 18.0,
                        WindowDuration = TimeSpan.FromHours(5),
                        ResetAtUtc = now.AddHours(1).AddMinutes(40),
                    },
                ],
            }),
    ];
}
