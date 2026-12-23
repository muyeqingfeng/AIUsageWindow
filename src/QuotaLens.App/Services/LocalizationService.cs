// 运行时中英文语言热切换服务，支持自动跟随系统与手动指定。
using System.Globalization;
using System.Windows;
using QuotaLens.Core.Models;

namespace QuotaLens.App.Services;

/// <summary>
/// 管理 WPF 资源字典的动态语言切换与文本读取。
/// </summary>
public sealed class LocalizationService
{
    private const string ZhUri = "pack://application:,,,/Resources/Strings.zh-CN.xaml";
    private const string EnUri = "pack://application:,,,/Resources/Strings.en-US.xaml";
    private ResourceDictionary? _activeDictionary;

    /// <summary>
    /// 语言发生切换时触发。
    /// </summary>
    public event EventHandler? LanguageChanged;

    /// <summary>
    /// 当前实际生效的是否为简体中文。
    /// </summary>
    public bool IsChinese { get; private set; } = true;

    /// <summary>
    /// 应用指定语言策略并即时更新合并资源字典。
    /// </summary>
    /// <remarks>
    /// Parameters
    /// ----------
    /// language : AppLanguage
    ///     用户选择的语言设置。
    /// </remarks>
    public void Apply(AppLanguage language)
    {
        var targetChinese = language switch
        {
            AppLanguage.ZhCn => true,
            AppLanguage.EnUs => false,
            _ => CultureInfo.CurrentUICulture.Name.StartsWith("zh", StringComparison.OrdinalIgnoreCase),
        };

        var targetUri = new Uri(targetChinese ? ZhUri : EnUri, UriKind.Absolute);
        var merged = Application.Current.Resources.MergedDictionaries;
        var existing = merged.FirstOrDefault(
            d => d.Source is not null && d.Source.OriginalString.Contains("/Strings.", StringComparison.OrdinalIgnoreCase));

        var newDict = new ResourceDictionary { Source = targetUri };
        _activeDictionary = newDict;
        if (existing is not null)
        {
            var idx = merged.IndexOf(existing);
            merged[idx] = newDict;
        }
        else
        {
            merged.Add(newDict);
        }

        IsChinese = targetChinese;
        LanguageChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// 读取当前语言字典中的字符串资源，缺失时回退为键名。
    /// </summary>
    /// <remarks>
    /// Parameters
    /// ----------
    /// key : string
    ///     资源键名。
    ///
    /// Returns
    /// -------
    /// string
    ///     本地化后的文本。
    /// </remarks>
    public string GetString(string key)
    {
        if (_activeDictionary is not null && _activeDictionary.Contains(key) && _activeDictionary[key] is string localText)
        {
            return localText;
        }

        if (Application.Current?.TryFindResource(key) is string text)
        {
            return text;
        }

        return key;
    }
}
