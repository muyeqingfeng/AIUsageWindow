// 应用设置与提醒事件模型，不含任何明文 API Key 或 OAuth 令牌。
namespace QuotaLens.Core.Models;

/// <summary>
/// 用户可持久化的非敏感应用配置。
/// </summary>
public sealed class AppSettings
{
    public AppLanguage Language { get; set; } = AppLanguage.Auto;

    public AppThemeMode Theme { get; set; } = AppThemeMode.Dark;

    public DisplayModeFlags EnabledModes { get; set; } = DisplayModeFlags.Tray | DisplayModeFlags.Floating;

    public FloatingWindowLayer FloatingLayer { get; set; } = FloatingWindowLayer.Desktop;

    /// <summary>
    /// 兼容旧版配置字段；仅在读取旧 JSON 时用于迁移至 FloatingLayer。
    /// </summary>
    public bool? FloatingAlwaysOnTop { get; set; }

    public double FloatingOpacity { get; set; } = 0.94;

    public bool FloatingClickThrough { get; set; }

    public double? FloatingLeft { get; set; }

    public double? FloatingTop { get; set; }

    public DockEdge DockEdge { get; set; } = DockEdge.Right;

    public bool DockReserveWorkArea { get; set; }

    public bool DockAutoHide { get; set; } = true;

    public TaskbarAnchor TaskbarAnchor { get; set; } = TaskbarAnchor.Left;

    public TaskbarStyle TaskbarStyle { get; set; } = TaskbarStyle.Rings;

    public int TaskbarOffsetPx { get; set; }

    public bool TaskbarCompact { get; set; } = true;

    public bool HideInFullscreen { get; set; } = true;

    public bool ShowZeroCredits { get; set; }

    public string? TrayProviderId { get; set; }

    public string GlobalHotkey { get; set; } = "Ctrl+Alt+Shift+Q";

    public int PollIntervalSeconds { get; set; } = 180;

    public bool LaunchAtStartup { get; set; }

    public bool EnableNotifications { get; set; } = true;

    public double LowQuotaThresholdPercent { get; set; } = 20.0;

    public double IdleResetReminderHours { get; set; } = 6.0;

    public double IdleResetMinRemainingPercent { get; set; } = 50.0;

    public bool EnableDemoProviders { get; set; }

    public bool AutoCheckUpdates { get; set; } = true;

    public string? GitHubMirrorPrefix { get; set; }

    public string? SkippedUpdateTag { get; set; }

    public HashSet<string> EnabledProviders { get; set; } = new(StringComparer.OrdinalIgnoreCase)
    {
        "chatgpt",
        "gemini",
    };

    public GeminiSourceMode GeminiSource { get; set; } = GeminiSourceMode.Auto;

    /// <summary>
    /// 修正异常配置值并迁移旧字段，确保运行时状态始终落在安全区间。
    /// </summary>
    /// <remarks>
    /// Notes
    /// -----
    /// 至少保留一项显示形态，防止用户误关全部窗口后无法找回应用。
    /// </remarks>
    public void Normalize()
    {
        if (FloatingAlwaysOnTop is { } legacyTopmost)
        {
            FloatingLayer = legacyTopmost ? FloatingWindowLayer.Topmost : FloatingWindowLayer.Desktop;
            FloatingAlwaysOnTop = null;
        }

        FloatingOpacity = Math.Clamp(FloatingOpacity, 0.45, 1.0);
        TaskbarOffsetPx = Math.Clamp(TaskbarOffsetPx, -1200, 1200);
        PollIntervalSeconds = Math.Clamp(PollIntervalSeconds, 30, 3600);
        LowQuotaThresholdPercent = Math.Clamp(LowQuotaThresholdPercent, 1.0, 60.0);
        IdleResetReminderHours = Math.Clamp(IdleResetReminderHours, 0.5, 48.0);
        IdleResetMinRemainingPercent = Math.Clamp(IdleResetMinRemainingPercent, 10.0, 95.0);

        if (string.IsNullOrWhiteSpace(GlobalHotkey))
        {
            GlobalHotkey = "Ctrl+Alt+Shift+Q";
        }

        if (!string.IsNullOrWhiteSpace(GitHubMirrorPrefix))
        {
            var trimmed = GitHubMirrorPrefix.Trim();
            GitHubMirrorPrefix = trimmed.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
                ? trimmed.TrimEnd('/')
                : null;
        }

        if (EnabledModes == DisplayModeFlags.None)
        {
            EnabledModes = DisplayModeFlags.Tray;
        }
    }
}

/// <summary>
/// 描述一条待展示的提醒通知。
/// </summary>
public sealed record QuotaAlert(
    string Key,
    AlertKind Kind,
    string ProviderName,
    string? MeterLabel = null,
    double? RemainingPercent = null,
    TimeSpan? TimeUntilReset = null);
