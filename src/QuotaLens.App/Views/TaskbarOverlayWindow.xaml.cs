// Win32 任务栏嵌入条窗口：贴紧通知区域左侧显示，兼容 Win10/11 并支持 Explorer 重启恢复。
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using QuotaLens.App.ViewModels;
using QuotaLens.Platform.Win32.Windowing;

namespace QuotaLens.App.Views;

/// <summary>
/// 替代已失效 IDeskBand 的轻量任务栏通知区旁覆盖工具条。
/// </summary>
public sealed partial class TaskbarOverlayWindow : Window, IDisposable
{
    private readonly MainViewModel _viewModel;
    private readonly Action _onClicked;
    private readonly Action _onEnsureTray;
    private readonly Action _onExit;
    private readonly DispatcherTimer _trackTimer;
    private readonly uint _taskbarCreatedMsg;
    private HwndSource? _hwndSource;
    private bool _enabled;
    private bool _hideInFullscreen = true;
    private bool _compact = true;

    /// <summary>
    /// 初始化任务栏嵌入条窗口。
    /// </summary>
    /// <remarks>
    /// Parameters
    /// ----------
    /// viewModel : MainViewModel
    ///     共享主视图模型。
    /// onClicked : Action
    ///     单击嵌入条时展开详情面板的回调。
    /// onEnsureTray : Action
    ///     右键恢复系统托盘回调。
    /// onExit : Action
    ///     右键退出程序回调。
    /// </remarks>
    public TaskbarOverlayWindow(MainViewModel viewModel, Action onClicked, Action onEnsureTray, Action onExit)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = viewModel;
        _onClicked = onClicked;
        _onEnsureTray = onEnsureTray;
        _onExit = onExit;
        _taskbarCreatedMsg = TaskbarAndScreenService.GetTaskbarCreatedMessageId();

        _trackTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1500) };
        _trackTimer.Tick += (_, _) => RepositionOnTaskbar();

        SourceInitialized += OnSourceInitialized;
    }

    /// <summary>
    /// 更新任务栏嵌入条的开关与显示选项。
    /// </summary>
    /// <remarks>
    /// Parameters
    /// ----------
    /// enabled : bool
    ///     是否启用任务栏嵌入条。
    /// compact : bool
    ///     是否使用更紧凑的宽度。
    /// hideInFullscreen : bool
    ///     全屏应用运行时是否自动退避隐藏。
    /// </remarks>
    public void Configure(bool enabled, bool compact, bool hideInFullscreen)
    {
        _enabled = enabled;
        _compact = compact;
        _hideInFullscreen = hideInFullscreen;

        if (!_enabled)
        {
            _trackTimer.Stop();
            Hide();
            return;
        }

        if (!IsVisible)
        {
            Show();
        }

        RepositionOnTaskbar();
        _trackTimer.Start();
    }

    /// <summary>
    /// 释放定时器与窗口消息钩子。
    /// </summary>
    public void Dispose()
    {
        _trackTimer.Stop();
        if (_hwndSource is not null)
        {
            _hwndSource.RemoveHook(WndProc);
            _hwndSource = null;
        }
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        WindowChromeHelper.MarkAsToolWindow(this, noActivate: true);
        _hwndSource = PresentationSource.FromVisual(this) as HwndSource;
        _hwndSource?.AddHook(WndProc);
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        // 资源管理器重启后重新校准并置顶嵌入条
        if (msg == _taskbarCreatedMsg && _enabled)
        {
            Dispatcher.BeginInvoke(RepositionOnTaskbar);
        }

        return IntPtr.Zero;
    }

    private void RepositionOnTaskbar()
    {
        if (!_enabled)
        {
            return;
        }

        if (_hideInFullscreen && TaskbarAndScreenService.IsFullscreenAppActive())
        {
            if (IsVisible)
            {
                Hide();
            }

            return;
        }

        var layout = TaskbarAndScreenService.QueryPrimaryTaskbar();
        if (layout is null || !layout.IsHorizontal || layout.IsAutoHide)
        {
            if (IsVisible)
            {
                Hide();
            }

            return;
        }

        var scale = layout.DpiScale;
        var barHeight = Math.Max(26, (int)Math.Round((layout.Bottom - layout.Top) * 0.72));
        var desiredWidthDip = _compact ? 210 : 280;
        var barWidth = (int)Math.Round(desiredWidthDip * scale);
        var marginPx = (int)Math.Round(8 * scale);

        var x = Math.Max(layout.Left + marginPx, layout.NotifyLeft - barWidth - marginPx);
        var y = layout.Top + ((layout.Bottom - layout.Top) - barHeight) / 2;

        if (!IsVisible)
        {
            Show();
        }

        WindowChromeHelper.SetPhysicalBounds(this, x, y, barWidth, barHeight, show: true);
    }

    private void OnStripClick(object sender, MouseButtonEventArgs e)
    {
        _onClicked();
    }

    private void OnRefreshClick(object sender, RoutedEventArgs e) => _viewModel.RefreshCommand.Execute(null);

    private void OnShowTrayClick(object sender, RoutedEventArgs e) => _onEnsureTray();

    private void OnSettingsClick(object sender, RoutedEventArgs e) => _viewModel.OpenSettingsCommand.Execute(null);

    private void OnExitClick(object sender, RoutedEventArgs e) => _onExit();
}
