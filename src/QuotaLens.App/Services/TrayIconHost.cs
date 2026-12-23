// 系统托盘宿主：隔离 WinForms NotifyIcon 依赖，提供 GDI 动态百分比进度环与原生通知。
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using QuotaLens.Core.Abstractions;
using QuotaLens.Core.Models;

namespace QuotaLens.App.Services;

/// <summary>
/// 封装系统托盘图标、右键快捷菜单与动态进度环图标绘制。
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

    private Icon? _currentIcon;
    private int _lastRenderedPercent = int.MinValue;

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

        _menu = new ContextMenuStrip();
        _notifyIcon = new NotifyIcon
        {
            ContextMenuStrip = _menu,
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
    /// 依据当前最紧缺的剩余百分比重绘托盘图标并更新悬停提示。
    /// </summary>
    /// <remarks>
    /// Parameters
    /// ----------
    /// remainingPercent : double?
    ///     最紧缺指标的剩余百分比（0 到 100）。
    /// tooltip : string
    ///     悬停提示文本（自动裁剪至 NotifyIcon 限制长度）。
    /// </remarks>
    public void UpdateMetric(double? remainingPercent, string tooltip)
    {
        var safeTip = tooltip.Length > 63 ? tooltip[..63] : tooltip;
        _notifyIcon.Text = safeTip;

        var rounded = remainingPercent is { } p ? (int)Math.Round(Math.Clamp(p, 0, 100)) : -1;
        if (rounded == _lastRenderedPercent)
        {
            return;
        }

        _lastRenderedPercent = rounded;
        var nextIcon = RenderRingIcon(rounded);
        _notifyIcon.Icon = nextIcon;
        _currentIcon?.Dispose();
        _currentIcon = nextIcon;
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
        _currentIcon?.Dispose();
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

    private static Icon RenderRingIcon(int remainingPercent)
    {
        const int size = 32;
        using var bmp = new Bitmap(size, size);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            g.Clear(Color.Transparent);

            using var bgBrush = new SolidBrush(Color.FromArgb(240, 20, 26, 36));
            g.FillEllipse(bgBrush, 1, 1, size - 2, size - 2);

            using var trackPen = new Pen(Color.FromArgb(75, 255, 255, 255), 3.2f);
            g.DrawEllipse(trackPen, 3, 3, size - 6, size - 6);

            var arcColor = remainingPercent switch
            {
                < 0 => Color.FromArgb(148, 163, 184),
                <= 20 => Color.FromArgb(239, 68, 68),
                <= 45 => Color.FromArgb(245, 158, 11),
                <= 75 => Color.FromArgb(56, 189, 248),
                _ => Color.FromArgb(34, 197, 94),
            };

            if (remainingPercent >= 0)
            {
                var sweep = Math.Max(4f, 360f * remainingPercent / 100f);
                using var arcPen = new Pen(arcColor, 3.2f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
                g.DrawArc(arcPen, 3, 3, size - 6, size - 6, -90f, sweep);
            }

            var label = remainingPercent switch
            {
                < 0 => "AI",
                100 => "99",
                _ => remainingPercent.ToString(System.Globalization.CultureInfo.InvariantCulture),
            };

            using var font = new Font("Segoe UI", remainingPercent < 0 ? 9f : 9.5f, FontStyle.Bold, GraphicsUnit.Pixel);
            using var textBrush = new SolidBrush(Color.White);
            var format = new StringFormat
            {
                Alignment = StringAlignment.Center,
                LineAlignment = StringAlignment.Center,
            };
            g.DrawString(label, font, textBrush, new RectangleF(0, 0.5f, size, size), format);
        }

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

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyIcon(IntPtr hIcon);
}
