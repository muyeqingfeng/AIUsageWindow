// 贴边 Dock 窗口：支持左/右/上边缘吸附、移出自动收起与可选 AppBar 工作区预留。
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using QuotaLens.App.ViewModels;
using QuotaLens.Core.Models;
using QuotaLens.Platform.Win32.Windowing;

namespace QuotaLens.App.Views;

/// <summary>
/// 吸附屏幕边缘的配额停靠栏，支持软停靠自动隐藏与 AppBar 模式。
/// </summary>
public sealed partial class EdgeDockWindow : Window, IDisposable
{
    private const double ExpandedWidth = 288;
    private const double ExpandedTopHeight = 200;
    private const double CollapsedThickness = 8;

    private readonly MainViewModel _viewModel;
    private readonly Action _onEnsureTray;
    private readonly Action _onExit;
    private readonly AppBarController _appBar = new();
    private readonly DispatcherTimer _collapseTimer;
    private DockEdge _edge = DockEdge.Right;
    private bool _autoHide = true;
    private bool _reserveWorkArea;
    private bool _isCollapsed;

    /// <summary>
    /// 初始化贴边 Dock 窗口。
    /// </summary>
    /// <remarks>
    /// Parameters
    /// ----------
    /// viewModel : MainViewModel
    ///     共享主视图模型。
    /// onEnsureTray : Action
    ///     右键恢复系统托盘回调。
    /// onExit : Action
    ///     右键退出程序回调。
    /// </remarks>
    public EdgeDockWindow(MainViewModel viewModel, Action onEnsureTray, Action onExit)
    {
        InitializeComponent();
        _viewModel = viewModel;
        _onEnsureTray = onEnsureTray;
        _onExit = onExit;
        DataContext = viewModel;
        _collapseTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(450) };
        _collapseTimer.Tick += (_, _) =>
        {
            _collapseTimer.Stop();
            if (_autoHide && !_reserveWorkArea)
            {
                SetCollapsed(true);
            }
        };

        SourceInitialized += (_, _) => WindowChromeHelper.MarkAsToolWindow(this, noActivate: true);
    }

    /// <summary>
    /// 按配置更新停靠方向、自动收起行为与 AppBar 状态。
    /// </summary>
    /// <remarks>
    /// Parameters
    /// ----------
    /// settings : AppSettings
    ///     当前应用设置。
    /// </remarks>
    public void ApplySettings(AppSettings settings)
    {
        _edge = settings.DockEdge;
        _autoHide = settings.DockAutoHide;
        _reserveWorkArea = settings.DockReserveWorkArea;

        if (!IsVisible)
        {
            Show();
        }

        if (_reserveWorkArea)
        {
            SetCollapsed(false);
            var thickness = _edge == DockEdge.Top ? ExpandedTopHeight : ExpandedWidth;
            _appBar.Apply(this, _edge, thickness);
            return;
        }

        _appBar.Unregister();
        SetCollapsed(_autoHide);
    }

    /// <summary>
    /// 隐藏停靠栏并释放可能存在的 AppBar 预留空间。
    /// </summary>
    public void DeactivateDock()
    {
        _collapseTimer.Stop();
        _appBar.Unregister();
        Hide();
    }

    /// <summary>
    /// 释放 AppBar 与定时器资源。
    /// </summary>
    public void Dispose()
    {
        _collapseTimer.Stop();
        _appBar.Dispose();
    }

    private void SetCollapsed(bool collapsed)
    {
        _isCollapsed = collapsed;
        CollapsedHandle.Visibility = collapsed ? Visibility.Visible : Visibility.Collapsed;
        ExpandedPanel.Visibility = collapsed ? Visibility.Collapsed : Visibility.Visible;

        var work = SystemParameters.WorkArea;
        if (_edge == DockEdge.Top)
        {
            Width = collapsed ? 160 : Math.Min(work.Width - 24, 620);
            Height = collapsed ? CollapsedThickness : ExpandedTopHeight;
            Left = work.Left + (work.Width - Width) / 2.0;
            Top = work.Top;
            return;
        }

        Width = collapsed ? CollapsedThickness : ExpandedWidth;
        Height = collapsed ? 140 : Math.Min(work.Height - 40, 480);
        Top = work.Top + (work.Height - Height) / 2.0;
        Left = _edge == DockEdge.Left ? work.Left : work.Right - Width;
    }

    private void OnDockMouseEnter(object sender, MouseEventArgs e)
    {
        _collapseTimer.Stop();
        if (_isCollapsed)
        {
            SetCollapsed(false);
        }
    }

    private void OnDockMouseLeave(object sender, MouseEventArgs e)
    {
        if (_autoHide && !_reserveWorkArea)
        {
            _collapseTimer.Stop();
            _collapseTimer.Start();
        }
    }

    private void OnRefreshClick(object sender, RoutedEventArgs e) => _viewModel.RefreshCommand.Execute(null);

    private void OnShowTrayClick(object sender, RoutedEventArgs e) => _onEnsureTray();

    private void OnSettingsClick(object sender, RoutedEventArgs e) => _viewModel.OpenSettingsCommand.Execute(null);

    private void OnExitClick(object sender, RoutedEventArgs e) => _onExit();
}
