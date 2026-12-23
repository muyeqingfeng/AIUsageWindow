// 全局热键注册服务，挂载于隐藏消息窗口，支持自定义组合键与冲突检测。
using System.Windows.Interop;
using QuotaLens.Core.Services;
using QuotaLens.Platform.Win32.Interop;

namespace QuotaLens.Platform.Win32.Windowing;

/// <summary>
/// 管理系统级快捷键，用于快速显隐或解除悬浮窗点击穿透。
/// </summary>
public sealed class GlobalHotkeyService : IDisposable
{
    private const int HotkeyId = 0x514C;
    private HwndSource? _source;
    private bool _registered;

    /// <summary>
    /// 当前是否已成功注册热键。
    /// </summary>
    public bool IsRegistered => _registered;

    /// <summary>
    /// 当前生效的快捷键展示文本。
    /// </summary>
    public string ActiveHotkeyText { get; private set; } = "Ctrl+Alt+Shift+Q";

    /// <summary>
    /// 当全局热键被用户按下时触发。
    /// </summary>
    public event EventHandler? HotkeyPressed;

    /// <summary>
    /// 注册指定的快捷键表达式（失败时保留未注册状态，绝不抛出）。
    /// </summary>
    /// <remarks>
    /// Parameters
    /// ----------
    /// hotkeyText : string?
    ///     形如 "Ctrl+Alt+Shift+Q" 的快捷键表达式。
    ///
    /// Returns
    /// -------
    /// bool
    ///     注册成功返回 true；格式无效或已被占用返回 false。
    /// </remarks>
    public bool Register(string? hotkeyText)
    {
        EnsureSource();
        if (_registered && _source is not null)
        {
            _ = NativeMethods.UnregisterHotKey(_source.Handle, HotkeyId);
            _registered = false;
        }

        var parsed = HotkeyParser.Parse(hotkeyText) ?? HotkeyParser.Parse("Ctrl+Alt+Shift+Q");
        if (parsed is null || _source is null)
        {
            return false;
        }

        uint modifiers = NativeMethods.MOD_NOREPEAT;
        if (parsed.Ctrl) modifiers |= NativeMethods.MOD_CONTROL;
        if (parsed.Alt) modifiers |= NativeMethods.MOD_ALT;
        if (parsed.Shift) modifiers |= NativeMethods.MOD_SHIFT;
        if (parsed.Win) modifiers |= NativeMethods.MOD_WIN;

        _registered = NativeMethods.RegisterHotKey(_source.Handle, HotkeyId, modifiers, parsed.VirtualKey);
        ActiveHotkeyText = parsed.DisplayText;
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

    private void EnsureSource()
    {
        if (_source is not null)
        {
            return;
        }

        var parameters = new HwndSourceParameters("QuotaLensHotkeyHost")
        {
            Width = 0,
            Height = 0,
            WindowStyle = 0,
        };
        _source = new HwndSource(parameters);
        _source.AddHook(WndProc);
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
