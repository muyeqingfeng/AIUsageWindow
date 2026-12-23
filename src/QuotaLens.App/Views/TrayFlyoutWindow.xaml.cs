// 系统托盘与任务栏触发的飞出详情面板，智能适配四向任务栏与点击锚点。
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

    /// <summary>
    /// 初始化托盘飞出面板。
    /// </summary>
    public TrayFlyoutWindow(MainViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
        SourceInitialized += (_, _) => WindowChromeHelper.MarkAsToolWindow(this, noActivate: false);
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

        var work = SystemParameters.WorkArea;
        var layout = TaskbarAndScreenService.QueryPrimaryTaskbar();
        var scale = layout?.DpiScale ?? 1.0;

        // 预先度量面板尺寸，避免首次 Show 前 ActualHeight 为 0 导致定位偏移
        Measure(new Size(Width, MaxHeight));
        var width = DesiredSize.Width > 0 ? Math.Max(Width, DesiredSize.Width) : Width;
        var height = DesiredSize.Height > 0 ? Math.Min(MaxHeight, DesiredSize.Height) : 340;

        if (anchorScreenPx is { } pt)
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

        // 若任务栏在屏幕顶部，则在顶部下方弹出
        if (layout is not null && layout.IsHorizontal && layout.Top <= 8)
        {
            Top = work.Top + 6;
        }
        else
        {
            Top = Math.Max(work.Top + 8, work.Bottom - height - 6);
        }

        Show();
        Activate();
    }
}
