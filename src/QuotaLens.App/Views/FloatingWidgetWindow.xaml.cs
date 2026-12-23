// 桌面悬浮窗逻辑：支持拖拽、边缘磁吸、多屏越界保护、透明度与鼠标穿透。
using System.Windows;
using System.Windows.Input;
using QuotaLens.App.ViewModels;
using QuotaLens.Core.Models;
using QuotaLens.Platform.Win32.Windowing;

namespace QuotaLens.App.Views;

/// <summary>
/// 可自由拖放与置顶的透明无边框配额悬浮窗。
/// </summary>
public partial class FloatingWidgetWindow : Window
{
    private readonly Action<double, double> _onPositionChanged;
    private readonly Action<bool> _onTopmostChanged;
    private readonly Action<bool> _onClickThroughChanged;
    private readonly Action _onHideRequested;
    private readonly MainViewModel _viewModel;
    private bool _clickThrough;

    /// <summary>
    /// 初始化桌面悬浮窗。
    /// </summary>
    /// <remarks>
    /// Parameters
    /// ----------
    /// viewModel : MainViewModel
    ///     共享主视图模型。
    /// onPositionChanged : Action&lt;double, double&gt;
    ///     位置变更后用于持久化坐标的回调。
    /// onTopmostChanged : Action&lt;bool&gt;
    ///     右键切换置顶状态回调。
    /// onClickThroughChanged : Action&lt;bool&gt;
    ///     右键切换鼠标穿透回调。
    /// onHideRequested : Action
    ///     右键隐藏悬浮窗回调。
    /// </remarks>
    public FloatingWidgetWindow(
        MainViewModel viewModel,
        Action<double, double> onPositionChanged,
        Action<bool> onTopmostChanged,
        Action<bool> onClickThroughChanged,
        Action onHideRequested)
    {
        InitializeComponent();
        _viewModel = viewModel;
        _onPositionChanged = onPositionChanged;
        _onTopmostChanged = onTopmostChanged;
        _onClickThroughChanged = onClickThroughChanged;
        _onHideRequested = onHideRequested;
        DataContext = viewModel;
        SourceInitialized += OnSourceInitialized;
    }

    /// <summary>
    /// 应用最新悬浮窗外观与位置设置。
    /// </summary>
    /// <remarks>
    /// Parameters
    /// ----------
    /// settings : AppSettings
    ///     当前应用设置。
    /// </remarks>
    public void ApplySettings(AppSettings settings)
    {
        Opacity = settings.FloatingOpacity;
        Topmost = settings.FloatingAlwaysOnTop;
        _clickThrough = settings.FloatingClickThrough;
        TopmostMenuItem.IsChecked = Topmost;
        ClickThroughMenuItem.IsChecked = _clickThrough;

        WindowChromeHelper.SetClickThrough(this, _clickThrough);
        EnsureValidPosition(settings.FloatingLeft, settings.FloatingTop);
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        WindowChromeHelper.MarkAsToolWindow(this, noActivate: false);
        WindowChromeHelper.SetClickThrough(this, _clickThrough);
    }

    private void EnsureValidPosition(double? savedLeft, double? savedTop)
    {
        var virtLeft = SystemParameters.VirtualScreenLeft;
        var virtTop = SystemParameters.VirtualScreenTop;
        var virtRight = virtLeft + SystemParameters.VirtualScreenWidth;
        var virtBottom = virtTop + SystemParameters.VirtualScreenHeight;

        if (savedLeft is { } l && savedTop is { } t
            && l >= virtLeft - 50 && l <= virtRight - 100
            && t >= virtTop - 20 && t <= virtBottom - 80)
        {
            Left = l;
            Top = t;
            return;
        }

        // 首次启动或屏幕配置变动越界时，回落至主屏右上角
        var work = SystemParameters.WorkArea;
        Left = Math.Max(work.Left + 16, work.Right - Width - 20);
        Top = work.Top + 24;
    }

    private void OnSurfaceMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState != MouseButtonState.Pressed || _clickThrough)
        {
            return;
        }

        DragMove();
        SnapToWorkAreaEdges();
        _onPositionChanged(Left, Top);
    }

    private void SnapToWorkAreaEdges()
    {
        const double snapThreshold = 18.0;
        var work = SystemParameters.WorkArea;

        if (Math.Abs(Left - work.Left) <= snapThreshold)
        {
            Left = work.Left;
        }
        else if (Math.Abs((Left + ActualWidth) - work.Right) <= snapThreshold)
        {
            Left = work.Right - ActualWidth;
        }

        if (Math.Abs(Top - work.Top) <= snapThreshold)
        {
            Top = work.Top;
        }
        else if (Math.Abs((Top + ActualHeight) - work.Bottom) <= snapThreshold)
        {
            Top = work.Bottom - ActualHeight;
        }
    }

    private void OnRefreshClick(object sender, RoutedEventArgs e) => _viewModel.RefreshCommand.Execute(null);

    private void OnSettingsClick(object sender, RoutedEventArgs e) => _viewModel.OpenSettingsCommand.Execute(null);

    private void OnToggleTopmostClick(object sender, RoutedEventArgs e) => _onTopmostChanged(TopmostMenuItem.IsChecked);

    private void OnToggleClickThroughClick(object sender, RoutedEventArgs e) => _onClickThroughChanged(ClickThroughMenuItem.IsChecked);

    private void OnHideClick(object sender, RoutedEventArgs e) => _onHideRequested();
}
