// Win32 任务栏融入条：默认最左侧，支持三种透明风格、Shift 拖拽微调与脏矩形缓存防闪烁。
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using QuotaLens.App.ViewModels;
using QuotaLens.Core.Models;
using QuotaLens.Platform.Win32.Windowing;

namespace QuotaLens.App.Views;

/// <summary>
/// 替代已失效 IDeskBand 的原生感无边框透明任务栏配额条。
/// </summary>
public sealed partial class TaskbarOverlayWindow : Window, IDisposable
{
    private readonly MainViewModel _viewModel;
    private readonly Action<Point> _onClicked;
    private readonly Action _onEnsureTray;
    private readonly Action _onExit;
    private readonly Action<TaskbarStyle> _onStyleChanged;
    private readonly Action<int> _onOffsetChanged;
    private readonly DispatcherTimer _trackTimer;
    private readonly uint _taskbarCreatedMsg;

    private HwndSource? _hwndSource;
    private bool _enabled;
    private bool _fullscreenSuppressed;
    private TaskbarAnchor _anchor = TaskbarAnchor.Left;
    private TaskbarStyle _style = TaskbarStyle.Rings;
    private int _offsetPx;

    private (int X, int Y, int W, int H) _lastBounds;
    private IntPtr _attachedTaskbarHwnd;
    private bool _repositionPending;
    private bool _isDragging;
    private double _dragStartScreenX;
    private int _dragStartOffsetPx;
    private bool _dragMoved;

    /// <summary>
    /// 初始化任务栏嵌入条窗口。
    /// </summary>
    public TaskbarOverlayWindow(
        MainViewModel viewModel,
        Action<Point> onClicked,
        Action onEnsureTray,
        Action onExit,
        Action<TaskbarStyle> onStyleChanged,
        Action<int> onOffsetChanged)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = viewModel;
        _onClicked = onClicked;
        _onEnsureTray = onEnsureTray;
        _onExit = onExit;
        _onStyleChanged = onStyleChanged;
        _onOffsetChanged = onOffsetChanged;
        _taskbarCreatedMsg = TaskbarAndScreenService.GetTaskbarCreatedMessageId();

        _trackTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        _trackTimer.Tick += (_, _) => RepositionOnTaskbar(force: false);

        SourceInitialized += OnSourceInitialized;
        viewModel.TaskbarItems.CollectionChanged += (_, _) => ScheduleReposition();
    }

    private void ScheduleReposition()
    {
        // 合并 Clear+Add 连续变更，避免单次刷新重复计算并抖动窗口位置
        if (!_enabled || _repositionPending)
        {
            return;
        }

        _repositionPending = true;
        _ = Dispatcher.BeginInvoke(() =>
        {
            _repositionPending = false;
            // 仅在尺寸或位置确实变化时重定位，避免同坐标 SetWindowPos 闪帧
            RepositionOnTaskbar(force: false);
        }, DispatcherPriority.Loaded);
    }

    /// <summary>
    /// 配置任务栏嵌入条的位置锚点、视觉风格、水平偏移与全屏退避状态。
    /// </summary>
    public void Configure(
        bool enabled,
        TaskbarAnchor anchor,
        TaskbarStyle style,
        int offsetPx,
        bool fullscreenSuppressed)
    {
        _enabled = enabled;
        _anchor = anchor;
        _style = style;
        _offsetPx = offsetPx;
        _fullscreenSuppressed = fullscreenSuppressed;

        ApplyStyleVisuals();

        if (!_enabled || _fullscreenSuppressed)
        {
            _trackTimer.Stop();
            Hide();
            _lastBounds = default;
            return;
        }

        if (!IsVisible)
        {
            Show();
        }

        RepositionOnTaskbar(force: true);
        _trackTimer.Start();
    }

    /// <summary>
    /// 同步主程序统一检测到的全屏退避状态，避免重复调用 Win32 检测。
    /// </summary>
    public void SetFullscreenSuppressed(bool suppressed)
    {
        if (_fullscreenSuppressed == suppressed)
        {
            return;
        }

        _fullscreenSuppressed = suppressed;
        if (!_enabled)
        {
            return;
        }

        if (suppressed)
        {
            Hide();
            _lastBounds = default;
        }
        else
        {
            Show();
            RepositionOnTaskbar(force: true);
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _trackTimer.Stop();
        if (_attachedTaskbarHwnd != IntPtr.Zero)
        {
            _ = WindowChromeHelper.SetOwnerWindow(this, IntPtr.Zero);
            _attachedTaskbarHwnd = IntPtr.Zero;
        }

        if (_hwndSource is not null)
        {
            _hwndSource.RemoveHook(WndProc);
            _hwndSource = null;
        }
    }

    private void ApplyStyleVisuals()
    {
        RingsView.Visibility = _style == TaskbarStyle.Rings ? Visibility.Visible : Visibility.Collapsed;
        MicroBarsView.Visibility = _style == TaskbarStyle.MicroBars ? Visibility.Visible : Visibility.Collapsed;
        ClockStackedView.Visibility = _style == TaskbarStyle.ClockStacked ? Visibility.Visible : Visibility.Collapsed;

        MenuStyleRings.IsChecked = _style == TaskbarStyle.Rings;
        MenuStyleMicro.IsChecked = _style == TaskbarStyle.MicroBars;
        MenuStyleClock.IsChecked = _style == TaskbarStyle.ClockStacked;
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        WindowChromeHelper.MarkAsToolWindow(this, noActivate: true);
        _hwndSource = PresentationSource.FromVisual(this) as HwndSource;
        _hwndSource?.AddHook(WndProc);
        if (_enabled && !_fullscreenSuppressed)
        {
            RepositionOnTaskbar(force: true);
        }
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == _taskbarCreatedMsg && _enabled && !_fullscreenSuppressed)
        {
            // Explorer 重启后任务栏句柄会更换，需重新绑定 Owner
            _attachedTaskbarHwnd = IntPtr.Zero;
            Dispatcher.BeginInvoke(() => RepositionOnTaskbar(force: true));
        }

        return IntPtr.Zero;
    }

    private void RepositionOnTaskbar(bool force)
    {
        if (!_enabled || _fullscreenSuppressed)
        {
            return;
        }

        var layout = TaskbarAndScreenService.QueryPrimaryTaskbar();
        if (layout is null || !layout.IsHorizontal || layout.IsAutoHide)
        {
            if (IsVisible)
            {
                Hide();
                _lastBounds = default;
            }

            return;
        }

        if (_attachedTaskbarHwnd != layout.TaskbarHandle)
        {
            // 绑定至 Shell_TrayWnd 为 Owner，杜绝任务栏抬升时盖住嵌入条的 200ms 盲窗期
            if (WindowChromeHelper.SetOwnerWindow(this, layout.TaskbarHandle))
            {
                _attachedTaskbarHwnd = layout.TaskbarHandle;
            }
        }

        var scale = layout.DpiScale;
        var itemCount = Math.Max(1, _viewModel.TaskbarItems.Count);
        var desiredWidthDip = _style switch
        {
            TaskbarStyle.ClockStacked => 82,
            TaskbarStyle.MicroBars => Math.Max(72, itemCount * 58 + 16),
            _ => Math.Max(78, itemCount * 62 + 18),
        };

        var barHeight = Math.Max(30, (int)Math.Round((layout.Bottom - layout.Top) * 0.80));
        var barWidth = (int)Math.Round(desiredWidthDip * scale);
        var edgeGap = (int)Math.Round(10 * scale);

        var baseX = _anchor == TaskbarAnchor.Left
            ? layout.Left + edgeGap
            : layout.NotifyLeft - barWidth - edgeGap;

        var minX = layout.Left + 4;
        var maxX = Math.Max(minX, layout.NotifyLeft - barWidth - 4);
        var x = Math.Clamp(baseX + _offsetPx, minX, maxX);
        var y = layout.Top + ((layout.Bottom - layout.Top) - barHeight) / 2;

        // 坐标未变时仅校验 Z 序是否被任务栏盖住，零闪烁保活置顶
        var nextBounds = (x, y, barWidth, barHeight);
        if (!force && IsVisible && nextBounds == _lastBounds)
        {
            WindowChromeHelper.EnsureAboveWindow(this, layout.TaskbarHandle);
            return;
        }

        _lastBounds = nextBounds;
        if (!IsVisible)
        {
            Show();
        }

        WindowChromeHelper.SetPhysicalBounds(this, x, y, barWidth, barHeight, show: true);
    }

    /// <summary>
    /// 立即确保任务栏嵌入条保持在 Shell_TrayWnd 上方（供弹出或关闭面板后调用）。
    /// </summary>
    public void EnsureAboveTaskbar()
    {
        if (!_enabled || _fullscreenSuppressed || !IsVisible)
        {
            return;
        }

        var layout = TaskbarAndScreenService.QueryPrimaryTaskbar();
        if (layout is not null)
        {
            WindowChromeHelper.EnsureAboveWindow(this, layout.TaskbarHandle);
        }
    }

    private void OnStripMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))
        {
            _isDragging = true;
            _dragMoved = false;
            _dragStartScreenX = PointToScreen(e.GetPosition(this)).X;
            _dragStartOffsetPx = _offsetPx;
            CaptureMouse();
            e.Handled = true;
        }
    }

    private void OnStripMouseMove(object sender, MouseEventArgs e)
    {
        if (!_isDragging)
        {
            return;
        }

        var currentScreenX = PointToScreen(e.GetPosition(this)).X;
        var delta = (int)Math.Round(currentScreenX - _dragStartScreenX);
        if (Math.Abs(delta) > 2)
        {
            _dragMoved = true;
            _offsetPx = Math.Clamp(_dragStartOffsetPx + delta, -1200, 1200);
            RepositionOnTaskbar(force: true);
        }
    }

    private void OnStripMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (_isDragging)
        {
            _isDragging = false;
            ReleaseMouseCapture();
            if (_dragMoved)
            {
                _onOffsetChanged(_offsetPx);
                e.Handled = true;
                return;
            }
        }

        var anchorPoint = PointToScreen(new Point(ActualWidth / 2.0, 0));
        _onClicked(anchorPoint);
        _ = Dispatcher.BeginInvoke(EnsureAboveTaskbar, DispatcherPriority.Background);
        e.Handled = true;
    }

    private void OnRefreshClick(object sender, RoutedEventArgs e) => _viewModel.RefreshCommand.Execute(null);

    private void OnStyleRingsClick(object sender, RoutedEventArgs e) => _onStyleChanged(TaskbarStyle.Rings);

    private void OnStyleMicroClick(object sender, RoutedEventArgs e) => _onStyleChanged(TaskbarStyle.MicroBars);

    private void OnStyleClockClick(object sender, RoutedEventArgs e) => _onStyleChanged(TaskbarStyle.ClockStacked);

    private void OnResetOffsetClick(object sender, RoutedEventArgs e)
    {
        _offsetPx = 0;
        _onOffsetChanged(0);
        RepositionOnTaskbar(force: true);
    }

    private void OnShowTrayClick(object sender, RoutedEventArgs e) => _onEnsureTray();

    private void OnSettingsClick(object sender, RoutedEventArgs e) => _viewModel.OpenSettingsCommand.Execute(null);

    private void OnExitClick(object sender, RoutedEventArgs e) => _onExit();
}
