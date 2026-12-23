// 系统托盘宿主：隔离 WinForms NotifyIcon 依赖，使用统一品牌图标 QuotaLens.ico 与原生通知。
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using System.Windows.Media.Imaging;
using QuotaLens.Core.Abstractions;
using QuotaLens.Core.Models;

namespace QuotaLens.App.Services;

/// <summary>
/// 封装系统托盘品牌图标、右键快捷菜单与气泡通知。
/// </summary>
public sealed class TrayIconHost : IAlertNotifier, IDisposable
{
    private readonly LocalizationService _loc;
    private readonly NotifyIcon _notifyIcon;
    private readonly ContextMenuStrip _menu;
    private readonly Func<DisplayModeFlags> _getModes;
    private readonly Action<DisplayModeFlags> _toggleMode;
    private readonly Action _onLeftClick;
    private readonly Action _onRefresh;
    private readonly Action _onOpenSettings;
    private readonly Action<AppLanguage> _onSwitchLanguage;
    private readonly Action _onExit;
    private readonly Func<string?> _getAvailableUpdateTag;

    private readonly Icon _brandIcon;

    /// <summary>
    /// 初始化系统托盘宿主。
    /// </summary>
    /// <remarks>
    /// Parameters
    /// ----------
    /// loc : LocalizationService
    ///     本地化服务。
    /// getModes : Func&lt;DisplayModeFlags&gt;
    ///     获取当前启用形态组合的委托。
    /// toggleMode : Action&lt;DisplayModeFlags&gt;
    ///     切换指定形态开关的回调。
    /// onLeftClick : Action
    ///     左键单击托盘图标回调。
    /// onRefresh : Action
    ///     菜单刷新回调。
    /// onOpenSettings : Action
    ///     菜单打开设置回调。
    /// onSwitchLanguage : Action&lt;AppLanguage&gt;
    ///     菜单快速切换语言回调。
    /// onExit : Action
    ///     菜单退出程序回调。
    /// </remarks>
    public TrayIconHost(
        LocalizationService loc,
        Func<DisplayModeFlags> getModes,
        Action<DisplayModeFlags> toggleMode,
        Action onLeftClick,
        Action onRefresh,
        Action onOpenSettings,
        Action<AppLanguage> onSwitchLanguage,
        Action onExit,
        Func<string?>? getAvailableUpdateTag = null)
    {
        _loc = loc;
        _getModes = getModes;
        _toggleMode = toggleMode;
        _onLeftClick = onLeftClick;
        _onRefresh = onRefresh;
        _onOpenSettings = onOpenSettings;
        _onSwitchLanguage = onSwitchLanguage;
        _onExit = onExit;
        _getAvailableUpdateTag = getAvailableUpdateTag ?? (() => null);

        _brandIcon = LoadBrandIcon();
        _menu = new ContextMenuStrip();
        _notifyIcon = new NotifyIcon
        {
            ContextMenuStrip = _menu,
            Icon = _brandIcon,
            Visible = false,
            Text = "QuotaLens",
        };
        _notifyIcon.MouseClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left)
            {
                _onLeftClick();
            }
        };

        UpdateMetric(null, "QuotaLens");
        RebuildMenu();
    }

    /// <summary>
    /// 控制托盘图标是否可见。
    /// </summary>
    public bool IsVisible
    {
        get => _notifyIcon.Visible;
        set => _notifyIcon.Visible = value;
    }

    /// <summary>
    /// 更新系统托盘悬停提示（图标统一使用 QuotaLens.ico 品牌图标）。
    /// </summary>
    /// <remarks>
    /// Parameters
    /// ----------
    /// remainingPercent : double?
    ///     最紧缺指标的剩余百分比（保留签名以兼容调用方）。
    /// tooltip : string
    ///     悬停提示文本（自动裁剪至 NotifyIcon 限制长度）。
    /// </remarks>
    public void UpdateMetric(double? remainingPercent, string tooltip)
    {
        _ = remainingPercent;
        var safeTip = tooltip.Length > 63 ? tooltip[..63] : tooltip;
        _notifyIcon.Text = safeTip;
    }

    /// <summary>
    /// 按最新语言与当前形态状态重建托盘右键菜单。
    /// </summary>
    public void RebuildMenu()
    {
        _menu.Items.Clear();
        var modes = _getModes();

        var openItem = new ToolStripMenuItem(_loc.GetString("ActionOpenPanel"));
        openItem.Click += (_, _) => _onLeftClick();
        _menu.Items.Add(openItem);

        var refreshItem = new ToolStripMenuItem(_loc.GetString("ActionRefresh"));
        refreshItem.Click += (_, _) => _onRefresh();
        _menu.Items.Add(refreshItem);

        _menu.Items.Add(new ToolStripSeparator());

        AddModeItem(DisplayModeFlags.Floating, _loc.GetString("ModeFloating"), modes);
        AddModeItem(DisplayModeFlags.EdgeDock, _loc.GetString("ModeEdgeDock"), modes);
        AddModeItem(DisplayModeFlags.TaskbarOverlay, _loc.GetString("ModeTaskbar"), modes);

        _menu.Items.Add(new ToolStripSeparator());

        var langMenu = new ToolStripMenuItem(_loc.GetString("LabelLanguage"));
        var zhItem = new ToolStripMenuItem("简体中文") { Checked = _loc.IsChinese };
        zhItem.Click += (_, _) => _onSwitchLanguage(AppLanguage.ZhCn);
        var enItem = new ToolStripMenuItem("English") { Checked = !_loc.IsChinese };
        enItem.Click += (_, _) => _onSwitchLanguage(AppLanguage.EnUs);
        langMenu.DropDownItems.Add(zhItem);
        langMenu.DropDownItems.Add(enItem);
        _menu.Items.Add(langMenu);

        var settingsItem = new ToolStripMenuItem(_loc.GetString("ActionSettings"));
        settingsItem.Click += (_, _) => _onOpenSettings();
        _menu.Items.Add(settingsItem);

        var updateTag = _getAvailableUpdateTag();
        if (!string.IsNullOrWhiteSpace(updateTag))
        {
            var updateText = string.Format(
                System.Globalization.CultureInfo.CurrentCulture,
                _loc.GetString("UpdateMenuFmt"),
                updateTag);
            var updateItem = new ToolStripMenuItem(updateText);
            updateItem.Click += (_, _) => _onOpenSettings();
            _menu.Items.Add(updateItem);
        }

        _menu.Items.Add(new ToolStripSeparator());

        var exitItem = new ToolStripMenuItem(_loc.GetString("ActionExit"));
        exitItem.Click += (_, _) => _onExit();
        _menu.Items.Add(exitItem);
    }

    /// <summary>
    /// 通过系统托盘气泡发送通知提醒。
    /// </summary>
    /// <remarks>
    /// Parameters
    /// ----------
    /// title : string
    ///     通知标题。
    /// message : string
    ///     通知正文。
    /// isWarning : bool
    ///     是否显示警告图标。
    /// </remarks>
    public void Notify(string title, string message, bool isWarning = false)
    {
        if (!_notifyIcon.Visible)
        {
            return;
        }

        _notifyIcon.BalloonTipTitle = title;
        _notifyIcon.BalloonTipText = message;
        _notifyIcon.BalloonTipIcon = isWarning ? ToolTipIcon.Warning : ToolTipIcon.Info;
        _notifyIcon.ShowBalloonTip(5000);
    }

    /// <summary>
    /// 销毁托盘图标与关联 GDI 资源。
    /// </summary>
    public void Dispose()
    {
        _notifyIcon.Visible = false;
        _notifyIcon.Dispose();
        _brandIcon.Dispose();
        _menu.Dispose();
    }

    private void AddModeItem(DisplayModeFlags flag, string text, DisplayModeFlags currentModes)
    {
        var item = new ToolStripMenuItem(text)
        {
            Checked = currentModes.HasFlag(flag),
        };
        item.Click += (_, _) => _toggleMode(flag);
        _menu.Items.Add(item);
    }

    private static Icon LoadBrandIcon()
    {
        try
        {
            var resource = System.Windows.Application.GetResourceStream(
                new Uri("pack://application:,,,/Resources/QuotaLens.ico"));
            if (resource?.Stream is { } stream)
            {
                using (stream)
                {
                    // 用 WPF 解码 PNG 压缩 ICO 帧，避免 GDI+ 直接转换出现花屏
                    var decoder = BitmapDecoder.Create(
                        stream,
                        BitmapCreateOptions.PreservePixelFormat,
                        BitmapCacheOption.OnLoad);
                    var targetSize = Math.Clamp(SystemInformation.SmallIconSize.Width, 16, 64);
                    var frame = decoder.Frames
                        .OrderBy(f => f.PixelWidth)
                        .FirstOrDefault(f => f.PixelWidth >= targetSize)
                        ?? decoder.Frames[^1];

                    var encoder = new PngBitmapEncoder();
                    encoder.Frames.Add(BitmapFrame.Create(frame));
                    using var pngStream = new MemoryStream();
                    encoder.Save(pngStream);
                    pngStream.Position = 0;

                    using var bmp = new Bitmap(pngStream);
                    var hIcon = bmp.GetHicon();
                    try
                    {
                        using var temp = Icon.FromHandle(hIcon);
                        return (Icon)temp.Clone();
                    }
                    finally
                    {
                        // 复制托管 Icon 后立刻释放原始 HICON 避免句柄泄漏
                        _ = DestroyIcon(hIcon);
                    }
                }
            }
        }
        catch
        {
            // 资源读取异常时回退至可执行文件内嵌图标
        }

        var exePath = Environment.ProcessPath;
        if (!string.IsNullOrWhiteSpace(exePath) && Icon.ExtractAssociatedIcon(exePath) is { } associated)
        {
            return associated;
        }

        return (Icon)SystemIcons.Application.Clone();
    }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyIcon(IntPtr hIcon);
}
