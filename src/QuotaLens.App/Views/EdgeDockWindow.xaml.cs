// 贴边 Dock 窗口：修复右键菜单误收起、手柄防误触与自适应滚动高度。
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
    private const double ExpandedWidth = 292;
    private const double ExpandedTopHeight = 230;
    private const double CollapsedThickness = 11;

    private readonly MainViewModel _viewModel;
    private readonly Action _onEnsureTray;
    private readonly Action _onExit;
    private readonly AppBarController _appBar = new();
    private readonly DispatcherTimer _collapseTimer;
    private readonly DispatcherTimer _expandTimer;
    private DockEdge _edge = DockEdge.Right;
    private bool _autoHide = true;
    private bool _reserveWorkArea;
    private bool _isCollapsed;

    /// <summary>
    /// 初始化贴边 Dock 窗口。
    /// </summary>
    public EdgeDockWindow(MainViewModel viewModel, Action onEnsureTray, Action onExit)
    {
        InitializeComponent();
        _viewModel = viewModel;
        _onEnsureTray = onEnsureTray;
        _onExit = onExit;
        DataContext = viewModel;

        _collapseTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        _collapseTimer.Tick += (_, _) =>
        {
            _collapseTimer.Stop();
            // 右键菜单展开期间禁止收起，避免选项被突然收回
            if (_autoHide && !_reserveWorkArea && !DockContextMenu.IsOpen)
            {
                SetCollapsed(true);
            }
        };

        // 悬停 140ms 后展开，降低滑过右侧滚动条时的误触率
        _expandTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(140) };
        _expandTimer.Tick += (_, _) =>
        {
            _expandTimer.Stop();
            if (_isCollapsed && IsMouseOver)
            {
                SetCollapsed(false);
            }
        };

        SourceInitialized += (_, _) => WindowChromeHelper.MarkAsToolWindow(this, noActivate: true);
    }

    /// <summary>
    /// 按配置更新停靠方向、自动收起行为与 AppBar 状态。
    /// </summary>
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
    /// 隐藏停靠栏并释放 AppBar 预留工作区。
    /// </summary>
    public void DeactivateDock()
    {
        _collapseTimer.Stop();
        _expandTimer.Stop();
        _appBar.Unregister();
        Hide();
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _collapseTimer.Stop();
        _expandTimer.Stop();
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
            Width = collapsed ? 120 : Math.Min(work.Width - 24, 620);
            Height = collapsed ? CollapsedThickness : ExpandedTopHeight;
            Left = work.Left + (work.Width - Width) / 2.0;
            Top = work.Top;
            return;
        }

        Width = collapsed ? CollapsedThickness : ExpandedWidth;
        Height = collapsed ? 88 : Math.Min(work.Height - 40, 560);
        Top = work.Top + (work.Height - Height) / 2.0;
        Left = _edge == DockEdge.Left ? work.Left : work.Right - Width;
    }

    private void OnDockMouseEnter(object sender, MouseEventArgs e)
    {
        _collapseTimer.Stop();
        if (_isCollapsed)
        {
            _expandTimer.Stop();
            _expandTimer.Start();
        }
    }

    private void OnDockMouseLeave(object sender, MouseEventArgs e)
    {
        _expandTimer.Stop();
        if (_autoHide && !_reserveWorkArea && !DockContextMenu.IsOpen)
        {
            _collapseTimer.Stop();
            _collapseTimer.Start();
        }
    }

    private void OnContextMenuClosed(object sender, RoutedEventArgs e)
    {
        if (_autoHide && !_reserveWorkArea && !IsMouseOver)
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
