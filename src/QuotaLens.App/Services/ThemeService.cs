// 深浅色主题动态切换服务，支持跟随 Windows 系统个性化设置。
using System.Windows;
using Microsoft.Win32;
using QuotaLens.Core.Models;

namespace QuotaLens.App.Services;

/// <summary>
/// 管理应用深色/浅色主题资源字典的热替换。
/// </summary>
public sealed class ThemeService
{
    private const string DarkUri = "pack://application:,,,/Resources/Theme.Dark.xaml";
    private const string LightUri = "pack://application:,,,/Resources/Theme.Light.xaml";

    /// <summary>
    /// 主题切换完成后触发。
    /// </summary>
    public event EventHandler? ThemeChanged;

    /// <summary>
    /// 当前实际生效是否为深色主题。
    /// </summary>
    public bool IsDark { get; private set; } = true;

    /// <summary>
    /// 应用指定的主题设置。
    /// </summary>
    /// <remarks>
    /// Parameters
    /// ----------
    /// mode : AppThemeMode
    ///     主题模式设置。
    /// </remarks>
    public void Apply(AppThemeMode mode)
    {
        var isDark = mode switch
        {
            AppThemeMode.Dark => true,
            AppThemeMode.Light => false,
            _ => DetectSystemPrefersDark(),
        };

        var targetUri = new Uri(isDark ? DarkUri : LightUri, UriKind.Absolute);
        var merged = Application.Current.Resources.MergedDictionaries;
        var existing = merged.FirstOrDefault(
            d => d.Source is not null && d.Source.OriginalString.Contains("/Theme.", StringComparison.OrdinalIgnoreCase));

        var newDict = new ResourceDictionary { Source = targetUri };
        if (existing is not null)
        {
            var idx = merged.IndexOf(existing);
            merged[idx] = newDict;
        }
        else
        {
            merged.Add(newDict);
        }

        IsDark = isDark;
        ThemeChanged?.Invoke(this, EventArgs.Empty);
    }

    private static bool DetectSystemPrefersDark()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            if (key?.GetValue("AppsUseLightTheme") is int value)
            {
                return value == 0;
            }
        }
        catch
        {
            // 读取失败默认回退至深色主题
        }

        return true;
    }
}
