// 全局快捷键字符串解析器，支持 Ctrl/Alt/Shift/Win 与常见字母、数字及功能键。
namespace QuotaLens.Core.Services;

/// <summary>
/// 解析后的跨平台快捷键修饰符与虚拟键码结果。
/// </summary>
/// <remarks>
/// Attributes
/// ----------
/// Ctrl : bool
///     是否包含 Ctrl。
/// Alt : bool
///     是否包含 Alt。
/// Shift : bool
///     是否包含 Shift。
/// Win : bool
///     是否包含 Win 键。
/// VirtualKey : uint
///     Windows 虚拟键码。
/// DisplayText : string
///     规范化展示字符串。
/// </remarks>
public sealed record ParsedHotkey(bool Ctrl, bool Alt, bool Shift, bool Win, uint VirtualKey, string DisplayText);

/// <summary>
/// 提供跨平台可单测的快捷键组合解析与格式化方法。
/// </summary>
public static class HotkeyParser
{
    /// <summary>
    /// 尝试解析快捷键文本（如 "Ctrl+Alt+Shift+Q" 或 "Alt+F12"）。
    /// </summary>
    /// <remarks>
    /// Parameters
    /// ----------
    /// text : string?
    ///     待解析的快捷键表达式。
    ///
    /// Returns
    /// -------
    /// ParsedHotkey?
    ///     合法且至少包含一个修饰键时返回解析结果，否则返回 null。
    /// </remarks>
    public static ParsedHotkey? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        bool ctrl = false, alt = false, shift = false, win = false;
        uint vk = 0;
        string? keyLabel = null;

        var parts = text.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        foreach (var raw in parts)
        {
            var token = raw.ToUpperInvariant();
            switch (token)
            {
                case "CTRL":
                case "CONTROL":
                    ctrl = true;
                    break;
                case "ALT":
                    alt = true;
                    break;
                case "SHIFT":
                    shift = true;
                    break;
                case "WIN":
                    win = true;
                    break;
                default:
                    if (vk != 0 || !TryMapVirtualKey(token, out vk, out keyLabel))
                    {
                        return null;
                    }
                    break;
            }
        }

        if (vk == 0 || (!ctrl && !alt && !shift && !win) || keyLabel is null)
        {
            return null;
        }

        var labels = new List<string>(5);
        if (ctrl) labels.Add("Ctrl");
        if (alt) labels.Add("Alt");
        if (shift) labels.Add("Shift");
        if (win) labels.Add("Win");
        labels.Add(keyLabel);

        return new ParsedHotkey(ctrl, alt, shift, win, vk, string.Join("+", labels));
    }

    private static bool TryMapVirtualKey(string token, out uint vk, out string label)
    {
        vk = 0;
        label = string.Empty;

        if (token.Length == 1)
        {
            var ch = token[0];
            if (ch is >= 'A' and <= 'Z' or >= '0' and <= '9')
            {
                vk = ch;
                label = token;
                return true;
            }
        }

        if (token.StartsWith('F') && int.TryParse(token[1..], out var fn) && fn is >= 1 and <= 24)
        {
            vk = (uint)(0x6F + fn);
            label = $"F{fn}";
            return true;
        }

        switch (token)
        {
            case "SPACE":
                vk = 0x20;
                label = "Space";
                return true;
            case "BACKQUOTE":
            case "`":
                vk = 0xC0;
                label = "`";
                return true;
            default:
                return false;
        }
    }
}
