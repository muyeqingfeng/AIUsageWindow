// 桌面 AppBar 注册控制器，支持贴边 Dock 在需要时真正预留工作区并在退出时安全注销。
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using QuotaLens.Core.Models;
using QuotaLens.Platform.Win32.Interop;

namespace QuotaLens.Platform.Win32.Windowing;

/// <summary>
/// 封装 Windows SHAppBarMessage 生命周期管理。
/// </summary>
public sealed class AppBarController : IDisposable
{
    private IntPtr _hwnd;
    private bool _registered;

    /// <summary>
    /// 为目标窗口注册或更新屏幕边缘预留区域。
    /// </summary>
    /// <remarks>
    /// Parameters
    /// ----------
    /// window : Window
    ///     停靠窗口实例。
    /// edge : DockEdge
    ///     停靠方向。
    /// thicknessDip : double
    ///     要预留的宽度或高度（DIP）。
    /// </remarks>
    public void Apply(Window window, DockEdge edge, double thicknessDip)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero)
        {
            return;
        }

        if (_hwnd != hwnd)
        {
            Unregister();
            _hwnd = hwnd;
        }

        if (!_registered)
        {
            var newData = CreateData(_hwnd, edge);
            _ = NativeMethods.SHAppBarMessage(NativeMethods.ABM_NEW, ref newData);
            _registered = true;
        }

        var monitor = NativeMethods.MonitorFromWindow(_hwnd, NativeMethods.MONITOR_DEFAULTTONEAREST);
        var mi = new NativeMethods.MONITORINFO { cbSize = Marshal.SizeOf<NativeMethods.MONITORINFO>() };
        if (!NativeMethods.GetMonitorInfo(monitor, ref mi))
        {
            return;
        }

        var scale = WindowChromeHelper.GetDpiScale(_hwnd);
        var px = (int)Math.Ceiling(thicknessDip * scale);

        var data = CreateData(_hwnd, edge);
        data.rc = mi.rcMonitor;

        switch (edge)
        {
            case DockEdge.Left:
                data.rc.Right = data.rc.Left + px;
                break;
            case DockEdge.Right:
                data.rc.Left = data.rc.Right - px;
                break;
            case DockEdge.Top:
                data.rc.Bottom = data.rc.Top + px;
                break;
        }

        _ = NativeMethods.SHAppBarMessage(NativeMethods.ABM_QUERYPOS, ref data);

        switch (edge)
        {
            case DockEdge.Left:
                data.rc.Right = data.rc.Left + px;
                break;
            case DockEdge.Right:
                data.rc.Left = data.rc.Right - px;
                break;
            case DockEdge.Top:
                data.rc.Bottom = data.rc.Top + px;
                break;
        }

        _ = NativeMethods.SHAppBarMessage(NativeMethods.ABM_SETPOS, ref data);
        WindowChromeHelper.SetPhysicalBounds(
            window,
            data.rc.Left,
            data.rc.Top,
            Math.Max(1, data.rc.Width),
            Math.Max(1, data.rc.Height),
            show: true);
    }

    /// <summary>
    /// 注销 AppBar 并立即归还预留的桌面工作区。
    /// </summary>
    public void Unregister()
    {
        if (!_registered || _hwnd == IntPtr.Zero)
        {
            return;
        }

        var data = CreateData(_hwnd, DockEdge.Right);
        _ = NativeMethods.SHAppBarMessage(NativeMethods.ABM_REMOVE, ref data);
        _registered = false;
    }

    /// <summary>
    /// 释放资源并确保注销 AppBar。
    /// </summary>
    public void Dispose()
    {
        Unregister();
        GC.SuppressFinalize(this);
    }

    private static NativeMethods.APPBARDATA CreateData(IntPtr hwnd, DockEdge edge) => new()
    {
        cbSize = (uint)Marshal.SizeOf<NativeMethods.APPBARDATA>(),
        hWnd = hwnd,
        uEdge = edge switch
        {
            DockEdge.Left => NativeMethods.ABE_LEFT,
            DockEdge.Top => NativeMethods.ABE_TOP,
            _ => NativeMethods.ABE_RIGHT,
        },
    };
}
