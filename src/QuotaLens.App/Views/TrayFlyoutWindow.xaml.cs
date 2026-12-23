// 系统托盘与任务栏点击弹出的飞出面板，失焦自动收起并防抖。
using System.Windows;
using QuotaLens.App.ViewModels;
using QuotaLens.Platform.Win32.Windowing;

namespace QuotaLens.App.Views;

/// <summary>
/// 贴近系统托盘通知区域弹出的配额详情面板。
/// </summary>
public partial class TrayFlyoutWindow : Window
{
    private DateTimeOffset _lastDeactivatedUtc = DateTimeOffset.MinValue;

    /// <summary>
    /// 初始化托盘飞出面板。
    /// </summary>
    /// <remarks>
    /// Parameters
    /// ----------
    /// viewModel : MainViewModel
    ///     共享主视图模型。
    /// </remarks>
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
    /// 切换飞出面板显隐状态，并在弹出时贴合通知区域定位。
    /// </summary>
    public void ToggleNearTray()
    {
        if (IsVisible)
        {
            Hide();
            return;
        }

        // 防止左键再点托盘图标时失焦隐藏后立刻重弹
        if (DateTimeOffset.UtcNow - _lastDeactivatedUtc < TimeSpan.FromMilliseconds(220))
        {
            return;
        }

        var work = SystemParameters.WorkArea;
        UpdateLayout();
        var width = ActualWidth > 0 ? ActualWidth : Width;
        var height = ActualHeight > 0 ? ActualHeight : 320;

        Left = Math.Max(work.Left + 8, work.Right - width - 8);
        Top = Math.Max(work.Top + 8, work.Bottom - height - 6);

        Show();
        Activate();
    }
}
