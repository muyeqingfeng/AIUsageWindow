// 桌面悬浮窗：支持桌面底层（抗 Win+D）、普通与置顶三种层级、拖拽磁吸与点击穿透。
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using QuotaLens.App.ViewModels;
using QuotaLens.Core.Models;
using QuotaLens.Platform.Win32.Windowing;

namespace QuotaLens.App.Views;

/// <summary>
/// 可切换桌面底层/普通/置顶层级的透明无边框配额悬浮窗。
/// </summary>
public sealed partial class FloatingWidgetWindow : Window, IDisposable
{
    private readonly Action<double, double> _onPositionChanged;
    private readonly Action<FloatingWindowLayer> _onLayerChanged;
    private readonly Action<bool> _onClickThroughChanged;
    private readonly Action _onEnsureTray;
    private readonly Action _onHideRequested;
    private readonly MainViewModel _viewModel;
    private HwndSource? _hwndSource;
    private FloatingWindowLayer _layer = FloatingWindowLayer.Desktop;
    private bool _clickThrough;

    /// <summary>
    /// 初始化桌面悬浮窗。
    /// </summary>
    public FloatingWidgetWindow(
        MainViewModel viewModel,
        Action<double, double> onPositionChanged,
        Action<FloatingWindowLayer> onLayerChanged,
        Action<bool> onClickThroughChanged,
        Action onEnsureTray,
        Action onHideRequested)
    {
        InitializeComponent();
        _viewModel = viewModel;
        _onPositionChanged = onPositionChanged;
        _onLayerChanged = onLayerChanged;
        _onClickThroughChanged = onClickThroughChanged;
        _onEnsureTray = onEnsureTray;
        _onHideRequested = onHideRequested;
        DataContext = viewModel;
        SourceInitialized += OnSourceInitialized;
    }

    /// <summary>
    /// 应用最新悬浮窗层级、透明度、点击穿透与位置。
    /// </summary>
    public void ApplySettings(AppSettings settings)
    {
        Opacity = settings.FloatingOpacity;
        _layer = settings.FloatingLayer;
        _clickThrough = settings.FloatingClickThrough;

        Topmost = _layer == FloatingWindowLayer.Topmost;
        LayerDesktopItem.IsChecked = _layer == FloatingWindowLayer.Desktop;
        LayerNormalItem.IsChecked = _layer == FloatingWindowLayer.Normal;
        LayerTopmostItem.IsChecked = _layer == FloatingWindowLayer.Topmost;
        ClickThroughMenuItem.IsChecked = _clickThrough;

        WindowChromeHelper.SetClickThrough(this, _clickThrough);
        if (_layer != FloatingWindowLayer.Topmost)
        {
            WindowChromeHelper.ApplyDesktopLayer(this, attachToDesktop: _layer == FloatingWindowLayer.Desktop);
        }
        else
        {
            WindowChromeHelper.ApplyDesktopLayer(this, attachToDesktop: false);
            Topmost = true;
        }

        EnsureValidPosition(settings.FloatingLeft, settings.FloatingTop);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_hwndSource is not null)
        {
            _hwndSource.RemoveHook(WndProc);
            _hwndSource = null;
        }
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        WindowChromeHelper.MarkAsToolWindow(this, noActivate: false);
        WindowChromeHelper.SetClickThrough(this, _clickThrough);
        _hwndSource = PresentationSource.FromVisual(this) as HwndSource;
        _hwndSource?.AddHook(WndProc);

        if (_layer == FloatingWindowLayer.Desktop)
        {
            WindowChromeHelper.ApplyDesktopLayer(this, attachToDesktop: true);
        }
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        // 桌面层模式下锁死 Z 序在底层，保证普通应用始终覆盖其上
        if (_layer == FloatingWindowLayer.Desktop && msg == WindowChromeHelper.WindowPosChangingMessage)
        {
            WindowChromeHelper.EnforceBottomZOrder(lParam);
        }

        return IntPtr.Zero;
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

        if (Math.Abs(Left - work.Left) <= snapThreshold) Left = work.Left;
        else if (Math.Abs((Left + ActualWidth) - work.Right) <= snapThreshold) Left = work.Right - ActualWidth;

        if (Math.Abs(Top - work.Top) <= snapThreshold) Top = work.Top;
        else if (Math.Abs((Top + ActualHeight) - work.Bottom) <= snapThreshold) Top = work.Bottom - ActualHeight;
    }

    private void OnRefreshClick(object sender, RoutedEventArgs e) => _viewModel.RefreshCommand.Execute(null);

    private void OnLayerDesktopClick(object sender, RoutedEventArgs e) => _onLayerChanged(FloatingWindowLayer.Desktop);

    private void OnLayerNormalClick(object sender, RoutedEventArgs e) => _onLayerChanged(FloatingWindowLayer.Normal);

    private void OnLayerTopmostClick(object sender, RoutedEventArgs e) => _onLayerChanged(FloatingWindowLayer.Topmost);

    private void OnToggleClickThroughClick(object sender, RoutedEventArgs e) => _onClickThroughChanged(ClickThroughMenuItem.IsChecked);

    private void OnShowTrayClick(object sender, RoutedEventArgs e) => _onEnsureTray();

    private void OnSettingsClick(object sender, RoutedEventArgs e) => _viewModel.OpenSettingsCommand.Execute(null);

    private void OnHideClick(object sender, RoutedEventArgs e) => _onHideRequested();
}
