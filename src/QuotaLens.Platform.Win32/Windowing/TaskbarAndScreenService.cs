// 任务栏几何追踪与全屏检测服务，支撑 Win10/11 任务栏嵌入条与全屏自动退避。
using System.Runtime.InteropServices;
using QuotaLens.Platform.Win32.Interop;

namespace QuotaLens.Platform.Win32.Windowing;

/// <summary>
/// 描述当前主任务栏的物理像素布局与停靠状态。
/// </summary>
/// <remarks>
/// Attributes
/// ----------
/// TaskbarHandle : IntPtr
///     Shell_TrayWnd 句柄。
/// Left : int
///     任务栏物理像素左边界。
/// Top : int
///     任务栏物理像素上边界。
/// Right : int
///     任务栏物理像素右边界。
/// Bottom : int
///     任务栏物理像素下边界。
/// NotifyLeft : int
///     系统托盘通知区域物理像素左边界。
/// IsHorizontal : bool
///     是否为水平任务栏（底部或顶部）。
/// IsAutoHide : bool
///     任务栏是否启用了自动隐藏。
/// DpiScale : double
///     任务栏所在显示器的 DPI 缩放系数。
/// </remarks>
public sealed record TaskbarLayout(
    IntPtr TaskbarHandle,
    int Left,
    int Top,
    int Right,
    int Bottom,
    int NotifyLeft,
    bool IsHorizontal,
    bool IsAutoHide,
    double DpiScale);

/// <summary>
/// 提供任务栏坐标探测、Explorer 重启消息 ID 获取与全屏状态识别。
/// </summary>
public static class TaskbarAndScreenService
{
    private static uint _taskbarCreatedMsg;

    /// <summary>
    /// 获取资源管理器重启后广播的 TaskbarCreated 系统消息编号。
    /// </summary>
    /// <remarks>
    /// Returns
    /// -------
    /// uint
    ///     注册后的消息编号。
    /// </remarks>
    public static uint GetTaskbarCreatedMessageId()
    {
        if (_taskbarCreatedMsg == 0)
        {
            _taskbarCreatedMsg = NativeMethods.RegisterWindowMessage("TaskbarCreated");
        }

        return _taskbarCreatedMsg;
    }

    /// <summary>
    /// 查询当前主任务栏与通知区域的物理像素布局。
    /// </summary>
    /// <remarks>
    /// Returns
    /// -------
    /// TaskbarLayout?
    ///     成功定位任务栏时返回布局信息，否则返回 null。
    /// </remarks>
    public static TaskbarLayout? QueryPrimaryTaskbar()
    {
        var trayWnd = NativeMethods.FindWindow("Shell_TrayWnd", null);
        if (trayWnd == IntPtr.Zero || !NativeMethods.GetWindowRect(trayWnd, out var trayRect))
        {
            return null;
        }

        var notifyWnd = NativeMethods.FindWindowEx(trayWnd, IntPtr.Zero, "TrayNotifyWnd", null);
        var notifyLeft = trayRect.Right;
        if (notifyWnd != IntPtr.Zero && NativeMethods.GetWindowRect(notifyWnd, out var notifyRect))
        {
            notifyLeft = notifyRect.Left;
        }

        var data = new NativeMethods.APPBARDATA
        {
            cbSize = (uint)Marshal.SizeOf<NativeMethods.APPBARDATA>(),
            hWnd = trayWnd,
        };
        var state = NativeMethods.SHAppBarMessage(NativeMethods.ABM_GETSTATE, ref data).ToInt64();
        var isAutoHide = (state & NativeMethods.ABS_AUTOHIDE) != 0;
        var isHorizontal = trayRect.Width >= trayRect.Height;
        var dpiScale = WindowChromeHelper.GetDpiScale(trayWnd);

        return new TaskbarLayout(
            trayWnd,
            trayRect.Left,
            trayRect.Top,
            trayRect.Right,
            trayRect.Bottom,
            notifyLeft,
            isHorizontal,
            isAutoHide,
            dpiScale);
    }

    /// <summary>
    /// 判断当前是否存在全屏应用（游戏、视频或演示文稿模式）。
    /// </summary>
    /// <remarks>
    /// Returns
    /// -------
    /// bool
    ///     检测到全屏前台应用时返回 true。
    /// </remarks>
    public static bool IsFullscreenAppActive()
    {
        if (NativeMethods.SHQueryUserNotificationState(out var state) == 0)
        {
            if (state is NativeMethods.QUNS_BUSY
                or NativeMethods.QUNS_RUNNING_D3D_FULL_SCREEN
                or NativeMethods.QUNS_PRESENTATION_MODE)
            {
                return true;
            }
        }

        var fg = NativeMethods.GetForegroundWindow();
        if (fg == IntPtr.Zero)
        {
            return false;
        }

        var classBuf = new char[128];
        var len = NativeMethods.GetClassName(fg, classBuf, classBuf.Length);
        var className = len > 0 ? new string(classBuf, 0, len) : string.Empty;
        // 排除桌面外壳窗口，避免空闲桌面被误判为全屏程序
        if (className is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd")
        {
            return false;
        }

        if (!NativeMethods.GetWindowRect(fg, out var rect))
        {
            return false;
        }

        var monitor = NativeMethods.MonitorFromWindow(fg, NativeMethods.MONITOR_DEFAULTTONEAREST);
        var mi = new NativeMethods.MONITORINFO { cbSize = Marshal.SizeOf<NativeMethods.MONITORINFO>() };
        if (!NativeMethods.GetMonitorInfo(monitor, ref mi))
        {
            return false;
        }

        return rect.Left <= mi.rcMonitor.Left
            && rect.Top <= mi.rcMonitor.Top
            && rect.Right >= mi.rcMonitor.Right
            && rect.Bottom >= mi.rcMonitor.Bottom;
    }
}
