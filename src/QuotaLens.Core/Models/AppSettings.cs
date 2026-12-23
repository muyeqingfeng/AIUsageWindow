// 应用设置与提醒事件模型，不含任何明文 API Key 或 OAuth 令牌。
namespace QuotaLens.Core.Models;

/// <summary>
/// 用户可持久化的非敏感应用配置。
/// </summary>
/// <remarks>
/// Attributes
/// ----------
/// Language : AppLanguage
///     界面语言设置。
/// Theme : AppThemeMode
///     深浅主题模式。
/// EnabledModes : DisplayModeFlags
///     当前启用的桌面形态组合。
/// FloatingOpacity : double
///     悬浮窗不透明度（0.45 到 1.0）。
/// FloatingAlwaysOnTop : bool
///     悬浮窗是否置顶。
/// FloatingClickThrough : bool
///     悬浮窗是否开启鼠标穿透。
/// FloatingLeft : double?
///     悬浮窗上次保存的左侧位置（DIP）。
/// FloatingTop : double?
///     悬浮窗上次保存的顶部位置（DIP）。
/// DockEdge : DockEdge
///     贴边 Dock 吸附方向。
/// DockReserveWorkArea : bool
///     是否通过 AppBar 真正预留桌面工作区。
/// DockAutoHide : bool
///     鼠标移出后是否自动收起为边缘触发条。
/// TaskbarCompact : bool
///     任务栏嵌入条是否采用超紧凑单行排版。
/// HideInFullscreen : bool
///     检测到全屏游戏或演示时是否自动隐藏浮动窗口。
/// PollIntervalSeconds : int
///     常规后台轮询间隔（秒）。
/// LaunchAtStartup : bool
///     是否随 Windows 登录自动启动。
/// EnableNotifications : bool
///     是否开启桌面提醒通知。
/// LowQuotaThresholdPercent : double
///     低额度告警阈值（剩余百分比小于等于此值触发）。
/// IdleResetReminderHours : double
///     重置前多少小时开始检查闲置额度浪费。
/// IdleResetMinRemainingPercent : double
///     触发重置前闲置提醒的最小剩余百分比。
/// EnableDemoProviders : bool
///     无真实凭据或调试 UI 时是否展示演示数据。
/// AutoCheckUpdates : bool
///     是否自动静默检查 GitHub Releases 新版本。
/// EnabledProviders : HashSet&lt;string&gt;
///     允许后台轮询的服务商 ID 集合。
/// GeminiSource : GeminiSourceMode
///     Gemini 数据采集通道偏好。
/// </remarks>
public sealed class AppSettings
{
    public AppLanguage Language { get; set; } = AppLanguage.Auto;

    public AppThemeMode Theme { get; set; } = AppThemeMode.Dark;

    public DisplayModeFlags EnabledModes { get; set; } = DisplayModeFlags.Tray | DisplayModeFlags.Floating;

    public double FloatingOpacity { get; set; } = 0.94;

    public bool FloatingAlwaysOnTop { get; set; } = true;

    public bool FloatingClickThrough { get; set; }

    public double? FloatingLeft { get; set; }

    public double? FloatingTop { get; set; }

    public DockEdge DockEdge { get; set; } = DockEdge.Right;

    public bool DockReserveWorkArea { get; set; }

    public bool DockAutoHide { get; set; } = true;

    public bool TaskbarCompact { get; set; } = true;

    public bool HideInFullscreen { get; set; } = true;

    public int PollIntervalSeconds { get; set; } = 180;

    public bool LaunchAtStartup { get; set; }

    public bool EnableNotifications { get; set; } = true;

    public double LowQuotaThresholdPercent { get; set; } = 20.0;

    public double IdleResetReminderHours { get; set; } = 6.0;

    public double IdleResetMinRemainingPercent { get; set; } = 50.0;

    public bool EnableDemoProviders { get; set; }

    public bool AutoCheckUpdates { get; set; } = true;

    public HashSet<string> EnabledProviders { get; set; } = new(StringComparer.OrdinalIgnoreCase)
    {
        "chatgpt",
        "gemini",
    };

    public GeminiSourceMode GeminiSource { get; set; } = GeminiSourceMode.Auto;

    /// <summary>
    /// 修正异常配置值，确保运行时状态始终落在安全区间。
    /// </summary>
    /// <remarks>
    /// Notes
    /// -----
    /// 至少保留托盘模式，防止用户误关全部窗口后无法找回应用。
    /// </remarks>
    public void Normalize()
    {
        FloatingOpacity = Math.Clamp(FloatingOpacity, 0.45, 1.0);
        PollIntervalSeconds = Math.Clamp(PollIntervalSeconds, 30, 3600);
        LowQuotaThresholdPercent = Math.Clamp(LowQuotaThresholdPercent, 1.0, 60.0);
        IdleResetReminderHours = Math.Clamp(IdleResetReminderHours, 0.5, 48.0);
        IdleResetMinRemainingPercent = Math.Clamp(IdleResetMinRemainingPercent, 10.0, 95.0);

        if (EnabledModes == DisplayModeFlags.None)
        {
            EnabledModes = DisplayModeFlags.Tray;
        }
    }
}

/// <summary>
/// 描述一条待展示的提醒通知。
/// </summary>
/// <remarks>
/// Attributes
/// ----------
/// Key : string
///     用于冷却防抖的唯一键。
/// Kind : AlertKind
///     提醒类型。
/// ProviderName : string
///     关联服务商名称。
/// MeterLabel : string?
///     关联指标名称。
/// RemainingPercent : double?
///     触发时的剩余百分比。
/// TimeUntilReset : TimeSpan?
///     距离下次重置的剩余时间。
/// </remarks>
public sealed record QuotaAlert(
    string Key,
    AlertKind Kind,
    string ProviderName,
    string? MeterLabel = null,
    double? RemainingPercent = null,
    TimeSpan? TimeUntilReset = null);
