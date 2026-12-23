// QuotaLens 核心枚举定义，统一描述配额类型、节奏、抓取状态、桌面形态与视觉偏好。
namespace QuotaLens.Core.Models;

/// <summary>
/// 配额计量指标的类型分类。
/// </summary>
public enum QuotaMeterKind
{
    RollingWindow,
    FixedCycle,
    CreditBalance,
    RateLimit,
}

/// <summary>
/// 根据时间窗口进度与已用比例评估出的消耗节奏等级。
/// </summary>
public enum QuotaPaceLevel
{
    Unknown,
    Comfortable,
    OnPace,
    Fast,
    Exhausted,
}

/// <summary>
/// 服务商配额拉取结果状态。
/// </summary>
public enum ProviderFetchStatus
{
    Pending,
    Ok,
    MissingCredentials,
    Unauthorized,
    RateLimited,
    NetworkError,
    ParseError,
    Unavailable,
}

/// <summary>
/// 可自由组合或切换的桌面显示形态标识。
/// </summary>
[Flags]
[System.Diagnostics.CodeAnalysis.SuppressMessage("Naming", "CA1711", Justification = "明确表达该枚举为可按位组合的标志位。")]
public enum DisplayModeFlags
{
    None = 0,
    Tray = 1 << 0,
    Floating = 1 << 1,
    EdgeDock = 1 << 2,
    TaskbarOverlay = 1 << 3,
}

/// <summary>
/// 桌面悬浮窗的窗口层级定位策略。
/// </summary>
public enum FloatingWindowLayer
{
    Desktop,
    Normal,
    Topmost,
}

/// <summary>
/// 任务栏嵌入条的水平停靠锚点。
/// </summary>
public enum TaskbarAnchor
{
    Left,
    TrayLeft,
}

/// <summary>
/// 任务栏嵌入条的视觉排版风格。
/// </summary>
public enum TaskbarStyle
{
    Rings,
    MicroBars,
    ClockStacked,
}

/// <summary>
/// 贴边 Dock 吸附的屏幕边缘方向。
/// </summary>
public enum DockEdge
{
    Left,
    Right,
    Top,
}

/// <summary>
/// 界面语言设置选项。
/// </summary>
public enum AppLanguage
{
    Auto,
    ZhCn,
    EnUs,
}

/// <summary>
/// 界面主题模式选项。
/// </summary>
public enum AppThemeMode
{
    System,
    Dark,
    Light,
}

/// <summary>
/// 系统提醒事件类型。
/// </summary>
public enum AlertKind
{
    LowQuota,
    IdleResetWaste,
    AuthExpired,
}

/// <summary>
/// Gemini 数据采集通道选择策略。
/// </summary>
public enum GeminiSourceMode
{
    Auto,
    AntigravityCli,
    GeminiCliOAuth,
}
