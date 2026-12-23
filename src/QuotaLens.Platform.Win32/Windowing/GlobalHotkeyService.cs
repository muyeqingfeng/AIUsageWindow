// 全局热键注册服务，挂载于隐藏消息窗口，避免随主悬浮窗显隐而失效。
using System.Windows.Interop;
using QuotaLens.Platform.Win32.Interop;

namespace QuotaLens.Platform.Win32.Windowing;

/// <summary>
/// 管理系统级快捷键（默认 Ctrl+Alt+Shift+Q），用于快速切换显隐或解除穿透。
/// </summary>
public sealed class GlobalHotkeyService : IDisposable
{
    private const int HotkeyId = 0x514C;
    private const uint VirtualKeyQ = 0x51;

    private HwndSource? _source;
    private bool _registered;

    /// <summary>
    /// 当全局热键被用户按下时触发。
    /// </summary>
    public event EventHandler? HotkeyPressed;

    /// <summary>
    /// 注册 Ctrl+Alt+Shift+Q 全局热键。
    /// </summary>
    /// <remarks>
    /// Returns
    /// -------
    /// bool
    ///     注册成功返回 true；若热键已被其他应用占用则返回 false。
    /// </remarks>
    public bool RegisterDefault()
    {
        if (_registered)
        {
            return true;
        }

        if (_source is null)
        {
            var parameters = new HwndSourceParameters("QuotaLensHotkeyHost")
            {
                Width = 0,
                Height = 0,
                WindowStyle = 0,
            };
            _source = new HwndSource(parameters);
            _source.AddHook(WndProc);
        }

        var modifiers = NativeMethods.MOD_CONTROL | NativeMethods.MOD_ALT | NativeMethods.MOD_SHIFT | NativeMethods.MOD_NOREPEAT;
        _registered = NativeMethods.RegisterHotKey(_source.Handle, HotkeyId, modifiers, VirtualKeyQ);
        return _registered;
    }

    /// <summary>
    /// 注销热键并销毁隐藏消息宿主。
    /// </summary>
    public void Dispose()
    {
        if (_source is not null)
        {
            if (_registered)
            {
                _ = NativeMethods.UnregisterHotKey(_source.Handle, HotkeyId);
                _registered = false;
            }

            _source.RemoveHook(WndProc);
            _source.Dispose();
            _source = null;
        }
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == NativeMethods.WM_HOTKEY && wParam.ToInt32() == HotkeyId)
        {
            handled = true;
            HotkeyPressed?.Invoke(this, EventArgs.Empty);
        }

        return IntPtr.Zero;
    }
}
