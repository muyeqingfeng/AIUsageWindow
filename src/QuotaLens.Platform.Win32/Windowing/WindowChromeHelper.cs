// 窗口视觉与扩展样式辅助工具，提供 Win11 圆角/暗色标题栏渐进增强与鼠标穿透控制。
using System.Windows;
using System.Windows.Interop;
using QuotaLens.Platform.Win32.Interop;

namespace QuotaLens.Platform.Win32.Windowing;

/// <summary>
/// 封装 DWM 属性与 Win32 扩展窗口样式操作。
/// </summary>
public static class WindowChromeHelper
{
    public const int WindowPosChangingMessage = NativeMethods.WM_WINDOWPOSCHANGING;

    /// <summary>
    /// 按当前系统版本为窗口启用圆角与暗色/浅色沉浸标题栏（Win10 自动降级）。
    /// </summary>
    /// <remarks>
    /// Parameters
    /// ----------
    /// window : Window
    ///     目标 WPF 窗口。
    /// isDark : bool
    ///     是否启用暗色标题栏。
    /// enableRoundedCorners : bool
    ///     是否请求 Win11 原生圆角。
    /// </remarks>
    public static void ApplyDwmPreferences(Window window, bool isDark, bool enableRoundedCorners = true)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero)
        {
            return;
        }

        var build = Environment.OSVersion.Version.Build;
        if (build >= 19041)
        {
            var darkVal = isDark ? 1 : 0;
            _ = NativeMethods.DwmSetWindowAttribute(
                hwnd,
                NativeMethods.DWMWA_USE_IMMERSIVE_DARK_MODE,
                ref darkVal,
                sizeof(int));
        }

        // 圆角偏好属性仅在 Windows 11 (Build 22000+) 有效
        if (enableRoundedCorners && build >= 22000)
        {
            var corner = NativeMethods.DWMWCP_ROUND;
            _ = NativeMethods.DwmSetWindowAttribute(
                hwnd,
                NativeMethods.DWMWA_WINDOW_CORNER_PREFERENCE,
                ref corner,
                sizeof(int));
        }
    }

    /// <summary>
    /// 将窗口标记为工具窗口（隐藏于 Alt+Tab），并按需阻止获取焦点。
    /// </summary>
    /// <remarks>
    /// Parameters
    /// ----------
    /// window : Window
    ///     目标 WPF 窗口。
    /// noActivate : bool
    ///     是否附加 WS_EX_NOACTIVATE 防止点击抢占焦点。
    /// </remarks>
    public static void MarkAsToolWindow(Window window, bool noActivate)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero)
        {
            return;
        }

        var exStyle = NativeMethods.GetWindowLong(hwnd, NativeMethods.GWL_EXSTYLE);
        exStyle |= NativeMethods.WS_EX_TOOLWINDOW;
        if (noActivate)
        {
            exStyle |= NativeMethods.WS_EX_NOACTIVATE;
        }
        else
        {
            exStyle &= ~NativeMethods.WS_EX_NOACTIVATE;
        }

        _ = NativeMethods.SetWindowLong(hwnd, NativeMethods.GWL_EXSTYLE, exStyle);
        _ = NativeMethods.SetWindowPos(
            hwnd,
            IntPtr.Zero,
            0,
            0,
            0,
            0,
            NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOZORDER | NativeMethods.SWP_FRAMECHANGED);
    }

    /// <summary>
    /// 动态切换窗口鼠标点击穿透状态。
    /// </summary>
    /// <remarks>
    /// Parameters
    /// ----------
    /// window : Window
    ///     目标 WPF 窗口。
    /// enabled : bool
    ///     为 true 时开启鼠标穿透。
    /// </remarks>
    public static void SetClickThrough(Window window, bool enabled)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero)
        {
            return;
        }

        var exStyle = NativeMethods.GetWindowLong(hwnd, NativeMethods.GWL_EXSTYLE);
        if (enabled)
        {
            exStyle |= NativeMethods.WS_EX_TRANSPARENT;
        }
        else
        {
            exStyle &= ~NativeMethods.WS_EX_TRANSPARENT;
        }

        _ = NativeMethods.SetWindowLong(hwnd, NativeMethods.GWL_EXSTYLE, exStyle);
    }

    /// <summary>
    /// 使用物理像素坐标直接定位并置顶窗口，规避跨屏 DPI 转换漂移。
    /// </summary>
    /// <remarks>
    /// Parameters
    /// ----------
    /// window : Window
    ///     目标 WPF 窗口。
    /// x : int
    ///     物理像素左上角 X。
    /// y : int
    ///     物理像素左上角 Y。
    /// width : int
    ///     物理像素宽度。
    /// height : int
    ///     物理像素高度。
    /// show : bool
    ///     是否同时确保窗口可见。
    /// </remarks>
    public static void SetPhysicalBounds(Window window, int x, int y, int width, int height, bool show = true)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero)
        {
            return;
        }

        var flags = NativeMethods.SWP_NOACTIVATE | (show ? NativeMethods.SWP_SHOWWINDOW : NativeMethods.SWP_HIDEWINDOW);
        _ = NativeMethods.SetWindowPos(hwnd, NativeMethods.HWND_TOPMOST, x, y, width, height, flags);
    }

    /// <summary>
    /// 获取目标窗口所在显示器的 DPI 缩放比例。
    /// </summary>
    /// <remarks>
    /// Parameters
    /// ----------
    /// hwnd : IntPtr
    ///     参考窗口句柄。
    ///
    /// Returns
    /// -------
    /// double
    ///     缩放系数（如 96 DPI 返回 1.0，144 DPI 返回 1.5）。
    /// </remarks>
    public static double GetDpiScale(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero)
        {
            return 1.0;
        }

        try
        {
            var dpi = NativeMethods.GetDpiForWindow(hwnd);
            return dpi > 0 ? dpi / 96.0 : 1.0;
        }
        catch
        {
            return 1.0;
        }
    }

    /// <summary>
    /// 将窗口置于底层并按需挂靠至桌面 SHELLDLL_DefView 所有者，实现抗 Win+D 显示。
    /// </summary>
    /// <remarks>
    /// Parameters
    /// ----------
    /// window : Window
    ///     目标悬浮窗口。
    /// attachToDesktop : bool
    ///     为 true 时挂靠桌面层并置底，为 false 时解除挂靠。
    /// </remarks>
    public static void ApplyDesktopLayer(Window window, bool attachToDesktop)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero)
        {
            return;
        }

        if (attachToDesktop)
        {
            var progman = NativeMethods.FindWindow("Progman", null);
            var defView = progman != IntPtr.Zero
                ? NativeMethods.FindWindowEx(progman, IntPtr.Zero, "SHELLDLL_DefView", null)
                : IntPtr.Zero;
            var owner = defView != IntPtr.Zero ? defView : NativeMethods.GetDesktopWindow();
            _ = NativeMethods.SetWindowLongPtr(hwnd, NativeMethods.GWL_HWNDPARENT, owner);
            _ = NativeMethods.SetWindowPos(
                hwnd,
                NativeMethods.HWND_BOTTOM,
                0,
                0,
                0,
                0,
                NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOACTIVATE);
            return;
        }

        _ = NativeMethods.SetWindowLongPtr(hwnd, NativeMethods.GWL_HWNDPARENT, IntPtr.Zero);
        _ = NativeMethods.SetWindowPos(
            hwnd,
            NativeMethods.HWND_NOTOPMOST,
            0,
            0,
            0,
            0,
            NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOACTIVATE);
    }

    /// <summary>
    /// 在 WM_WINDOWPOSCHANGING 消息中将桌面层窗口强制维持在底层 Z 序。
    /// </summary>
    /// <remarks>
    /// Parameters
    /// ----------
    /// lParam : IntPtr
    ///     WINDOWPOS 结构体指针。
    /// </remarks>
    public static void EnforceBottomZOrder(IntPtr lParam)
    {
        if (lParam == IntPtr.Zero)
        {
            return;
        }

        var pos = System.Runtime.InteropServices.Marshal.PtrToStructure<NativeMethods.WINDOWPOS>(lParam);
        pos.hwndInsertAfter = NativeMethods.HWND_BOTTOM;
        pos.flags &= ~NativeMethods.SWP_NOZORDER;
        System.Runtime.InteropServices.Marshal.StructureToPtr(pos, lParam, fDeleteOld: false);
    }

    /// <summary>
    /// 将工具窗口的 Win32 Owner 绑定至目标窗口（如 Shell_TrayWnd），由系统内核原子维持在其上方 Z 序。
    /// </summary>
    /// <remarks>
    /// Parameters
    /// ----------
    /// window : Window
    ///     目标置顶工具窗口。
    /// ownerHwnd : IntPtr
    ///     所有者窗口句柄；传 IntPtr.Zero 时解除绑定。
    ///
    /// Returns
    /// -------
    /// bool
    ///     成功绑定或解除时返回 true。
    /// </remarks>
    public static bool SetOwnerWindow(Window window, IntPtr ownerHwnd)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero)
        {
            return false;
        }

        _ = NativeMethods.SetWindowLongPtr(hwnd, NativeMethods.GWL_HWNDPARENT, ownerHwnd);
        _ = NativeMethods.SetWindowPos(
            hwnd,
            NativeMethods.HWND_TOPMOST,
            0,
            0,
            0,
            0,
            NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOACTIVATE);
        return true;
    }

    /// <summary>
    /// 若目标窗口被指定参考窗口（如任务栏）压住，则无闪烁重新置顶，避免被遮挡。
    /// </summary>
    /// <remarks>
    /// Parameters
    /// ----------
    /// window : Window
    ///     目标置顶工具窗口。
    /// referenceHwnd : IntPtr
    ///     必须保持在其上方的参考窗口句柄（如 Shell_TrayWnd）。
    /// </remarks>
    public static void EnsureAboveWindow(Window window, IntPtr referenceHwnd)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero || referenceHwnd == IntPtr.Zero)
        {
            return;
        }

        // 向上遍历有限步 Z 序：若在上方遇到参考窗口，说明已被其盖住
        var covered = false;
        var cursor = NativeMethods.GetWindow(hwnd, NativeMethods.GW_HWNDPREV);
        for (var i = 0; i < 64 && cursor != IntPtr.Zero; i++)
        {
            if (cursor == referenceHwnd)
            {
                covered = true;
                break;
            }

            cursor = NativeMethods.GetWindow(cursor, NativeMethods.GW_HWNDPREV);
        }

        if (covered)
        {
            _ = NativeMethods.SetWindowPos(
                hwnd,
                NativeMethods.HWND_TOPMOST,
                0,
                0,
                0,
                0,
                NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOACTIVATE);
        }
    }

    /// <summary>
    /// 查找当前鼠标或主任务栏的物理像素布局，兼容 Win10/11。
    /// </summary>
    /// <remarks>
    /// Parameters
    /// ----------
    /// window : Window
    ///     参考窗口。
    ///
    /// Returns
    /// -------
    /// double
    ///     窗口所在显示器的 DPI 缩放比例。
    /// </remarks>
    public static double GetWindowDpiScale(Window window)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        return GetDpiScale(hwnd);
    }
}
