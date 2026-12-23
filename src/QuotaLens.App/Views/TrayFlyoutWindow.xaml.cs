// 系统托盘与任务栏触发的飞出详情面板：首弹先隐形精确度量再贴边显形，彻底杜绝位置偏移。
using System.Windows;
using QuotaLens.App.ViewModels;
using QuotaLens.Platform.Win32.Windowing;

namespace QuotaLens.App.Views;

/// <summary>
/// 贴近托盘或任务栏触发点弹出的配额详情面板。
/// </summary>
public partial class TrayFlyoutWindow : Window
{
    private DateTimeOffset _lastDeactivatedUtc = DateTimeOffset.MinValue;
    private Point? _currentAnchorScreenPx;

    /// <summary>
    /// 初始化托盘飞出面板。
    /// </summary>
    public TrayFlyoutWindow(MainViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
        SourceInitialized += (_, _) => WindowChromeHelper.MarkAsToolWindow(this, noActivate: false);
        SizeChanged += (_, _) =>
        {
            // 首次渲染或卡片增减引起高度变化时自动重新贴齐任务栏边缘
            if (IsVisible)
            {
                PositionRelativeToTaskbar();
            }
        };
        Deactivated += (_, _) =>
        {
            _lastDeactivatedUtc = DateTimeOffset.UtcNow;
            Hide();
        };
    }

    /// <summary>
    /// 切换飞出面板显隐并智能贴合任务栏或指定物理锚点定位。
    /// </summary>
    /// <remarks>
    /// Parameters
    /// ----------
    /// anchorScreenPx : Point?
    ///     可选的物理像素锚点（来自任务栏嵌入条点击位置）；为空时贴近系统托盘。
    /// </remarks>
    public void ToggleAt(Point? anchorScreenPx = null)
    {
        if (IsVisible)
        {
            Hide();
            return;
        }

        if (DateTimeOffset.UtcNow - _lastDeactivatedUtc < TimeSpan.FromMilliseconds(220))
        {
            return;
        }

        _currentAnchorScreenPx = anchorScreenPx;

        // 首次 Show 前 WPF 尚未完成视觉树测量，先以 Opacity=0 渲染后精准贴边再显示
        var wasOpacity = Opacity;
        Opacity = 0;
        Show();
        UpdateLayout();
        PositionRelativeToTaskbar();
        Opacity = wasOpacity > 0 ? wasOpacity : 1;
        Activate();
    }

    private void PositionRelativeToTaskbar()
    {
        var work = SystemParameters.WorkArea;
        var layout = TaskbarAndScreenService.QueryPrimaryTaskbar();
        var scale = layout?.DpiScale ?? 1.0;

        var width = ActualWidth > 0 ? ActualWidth : Width;
        var height = ActualHeight > 0 ? ActualHeight : 340;

        if (_currentAnchorScreenPx is { } pt)
        {
            var anchorDipX = pt.X / scale;
            var left = anchorDipX - width / 2.0;
            Left = Math.Clamp(left, work.Left + 8, Math.Max(work.Left + 8, work.Right - width - 8));
        }
        else if (layout is not null && !layout.IsHorizontal && layout.Left < 100)
        {
            Left = work.Left + 8;
        }
        else
        {
            Left = Math.Max(work.Left + 8, work.Right - width - 8);
        }

        if (layout is not null && layout.IsHorizontal && layout.Top <= 8)
        {
            Top = work.Top + 6;
        }
        else
        {
            Top = Math.Max(work.Top + 8, work.Bottom - height - 6);
        }
    }
}
