// 设置窗口逻辑：负责非敏感配置编辑与 DPAPI 敏感凭据加密写入，不回显已有密钥明文。
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using QuotaLens.App.Services;
using QuotaLens.Core.Abstractions;
using QuotaLens.Core.Models;
using QuotaLens.Platform.Win32.Windowing;
using QuotaLens.Providers.ChatGpt;

namespace QuotaLens.App.Views;

/// <summary>
/// QuotaLens 集中配置与凭据管理窗口。
/// </summary>
public partial class SettingsWindow : Window
{
    private readonly AppSettings _settings;
    private readonly ISecretStore _secretStore;
    private readonly LocalizationService _loc;
    private readonly ThemeService _theme;
    private readonly Action<AppSettings> _onSaved;

    /// <summary>
    /// 初始化设置窗口并回填当前配置值。
    /// </summary>
    /// <remarks>
    /// Parameters
    /// ----------
    /// settings : AppSettings
    ///     当前内存中的应用设置实例。
    /// secretStore : ISecretStore
    ///     DPAPI 安全凭据存储。
    /// loc : LocalizationService
    ///     本地化服务。
    /// theme : ThemeService
    ///     主题服务。
    /// onSaved : Action&lt;AppSettings&gt;
    ///     保存后触发的即时应用回调。
    /// </remarks>
    public SettingsWindow(
        AppSettings settings,
        ISecretStore secretStore,
        LocalizationService loc,
        ThemeService theme,
        Action<AppSettings> onSaved)
    {
        InitializeComponent();
        _settings = settings;
        _secretStore = secretStore;
        _loc = loc;
        _theme = theme;
        _onSaved = onSaved;

        SourceInitialized += (_, _) => WindowChromeHelper.ApplyDwmPreferences(this, _theme.IsDark);
        _theme.ThemeChanged += OnThemeChanged;
        Closed += (_, _) => _theme.ThemeChanged -= OnThemeChanged;

        LoadFromSettings();
    }

    private void OnThemeChanged(object? sender, EventArgs e)
    {
        WindowChromeHelper.ApplyDwmPreferences(this, _theme.IsDark);
    }

    private bool _isLoading;

    private void LoadFromSettings()
    {
        _isLoading = true;
        try
        {
            SyncModeCheckBoxes(_settings.EnabledModes);
            UpdateModeGuard();

            SelectComboByTag(CmbLanguage, _settings.Language.ToString());
        SelectComboByTag(CmbTheme, _settings.Theme.ToString());
        SelectComboByTag(CmbDockEdge, _settings.DockEdge.ToString());
        SelectComboByTag(CmbGeminiSource, _settings.GeminiSource.ToString());

        SldOpacity.Value = _settings.FloatingOpacity;
        TxtOpacityValue.Text = $"{_settings.FloatingOpacity:P0}";

        ChkAlwaysOnTop.IsChecked = _settings.FloatingAlwaysOnTop;
        ChkClickThrough.IsChecked = _settings.FloatingClickThrough;
        ChkDockAutoHide.IsChecked = _settings.DockAutoHide;
        ChkDockReserve.IsChecked = _settings.DockReserveWorkArea;
        ChkTaskbarCompact.IsChecked = _settings.TaskbarCompact;
        ChkHideFullscreen.IsChecked = _settings.HideInFullscreen;

        TxtPollInterval.Text = _settings.PollIntervalSeconds.ToString(CultureInfo.InvariantCulture);
        TxtLowThreshold.Text = _settings.LowQuotaThresholdPercent.ToString("0.#", CultureInfo.InvariantCulture);
        TxtIdleHours.Text = _settings.IdleResetReminderHours.ToString("0.#", CultureInfo.InvariantCulture);

        ChkNotifications.IsChecked = _settings.EnableNotifications;
        ChkStartup.IsChecked = _settings.LaunchAtStartup;
        ChkDemo.IsChecked = _settings.EnableDemoProviders;

            ChkChatGpt.IsChecked = _settings.EnabledProviders.Contains("chatgpt");
            ChkGemini.IsChecked = _settings.EnabledProviders.Contains("gemini");
        }
        finally
        {
            _isLoading = false;
        }
    }

    private void SyncModeCheckBoxes(DisplayModeFlags modes)
    {
        ChkModeTray.IsChecked = modes.HasFlag(DisplayModeFlags.Tray);
        ChkModeFloating.IsChecked = modes.HasFlag(DisplayModeFlags.Floating);
        ChkModeDock.IsChecked = modes.HasFlag(DisplayModeFlags.EdgeDock);
        ChkModeTaskbar.IsChecked = modes.HasFlag(DisplayModeFlags.TaskbarOverlay);
    }

    private CheckBox[] ModeCheckBoxes => [ChkModeTray, ChkModeFloating, ChkModeDock, ChkModeTaskbar];

    private void OnModeCheckChanged(object sender, RoutedEventArgs e)
    {
        if (_isLoading)
        {
            return;
        }

        UpdateModeGuard();
    }

    private void UpdateModeGuard()
    {
        // 只剩最后一项时禁用取消勾选，避免保存后无任何可见入口
        var boxes = ModeCheckBoxes;
        var checkedBoxes = boxes.Where(b => b.IsChecked == true).ToArray();
        var lockLast = checkedBoxes.Length <= 1;
        var hint = _loc.GetString("ModeAtLeastOneHint");

        foreach (var box in boxes)
        {
            var isLocked = lockLast && box.IsChecked == true;
            box.IsEnabled = !isLocked;
            box.ToolTip = isLocked ? hint : null;
        }
    }

    private void OnOpacitySliderChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (TxtOpacityValue is not null)
        {
            TxtOpacityValue.Text = $"{e.NewValue:P0}";
        }
    }

    private void OnSaveClick(object sender, RoutedEventArgs e)
    {
        var modes = DisplayModeFlags.None;
        if (ChkModeTray.IsChecked == true) modes |= DisplayModeFlags.Tray;
        if (ChkModeFloating.IsChecked == true) modes |= DisplayModeFlags.Floating;
        if (ChkModeDock.IsChecked == true) modes |= DisplayModeFlags.EdgeDock;
        if (ChkModeTaskbar.IsChecked == true) modes |= DisplayModeFlags.TaskbarOverlay;
        _settings.EnabledModes = modes;

        _settings.Language = ParseComboEnum(CmbLanguage, AppLanguage.Auto);
        _settings.Theme = ParseComboEnum(CmbTheme, AppThemeMode.Dark);
        _settings.DockEdge = ParseComboEnum(CmbDockEdge, DockEdge.Right);
        _settings.GeminiSource = ParseComboEnum(CmbGeminiSource, GeminiSourceMode.Auto);

        _settings.FloatingOpacity = SldOpacity.Value;
        _settings.FloatingAlwaysOnTop = ChkAlwaysOnTop.IsChecked == true;
        _settings.FloatingClickThrough = ChkClickThrough.IsChecked == true;
        _settings.DockAutoHide = ChkDockAutoHide.IsChecked == true;
        _settings.DockReserveWorkArea = ChkDockReserve.IsChecked == true;
        _settings.TaskbarCompact = ChkTaskbarCompact.IsChecked == true;
        _settings.HideInFullscreen = ChkHideFullscreen.IsChecked == true;

        if (int.TryParse(TxtPollInterval.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var poll))
        {
            _settings.PollIntervalSeconds = poll;
        }

        if (double.TryParse(TxtLowThreshold.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var low))
        {
            _settings.LowQuotaThresholdPercent = low;
        }

        if (double.TryParse(TxtIdleHours.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var idle))
        {
            _settings.IdleResetReminderHours = idle;
        }

        _settings.EnableNotifications = ChkNotifications.IsChecked == true;
        _settings.LaunchAtStartup = ChkStartup.IsChecked == true;
        _settings.EnableDemoProviders = ChkDemo.IsChecked == true;

        _settings.EnabledProviders.Clear();
        if (ChkChatGpt.IsChecked == true) _settings.EnabledProviders.Add("chatgpt");
        if (ChkGemini.IsChecked == true) _settings.EnabledProviders.Add("gemini");

        // 仅当用户主动输入新值时覆盖 DPAPI 密钥，避免留空误删
        if (!string.IsNullOrWhiteSpace(PwdChatGptToken.Password))
        {
            _secretStore.SetSecret(ChatGptQuotaParser.SecretTokenKey, PwdChatGptToken.Password.Trim());
            PwdChatGptToken.Clear();
        }

        if (!string.IsNullOrWhiteSpace(TxtChatGptAccount.Text))
        {
            _secretStore.SetSecret(ChatGptQuotaParser.SecretAccountIdKey, TxtChatGptAccount.Text.Trim());
            TxtChatGptAccount.Clear();
        }

        _settings.Normalize();
        _isLoading = true;
        try
        {
            SyncModeCheckBoxes(_settings.EnabledModes);
            UpdateModeGuard();
        }
        finally
        {
            _isLoading = false;
        }

        _onSaved(_settings);
        TxtSavedHint.Text = _loc.GetString("LabelSavedTip");
    }

    private void OnCloseClick(object sender, RoutedEventArgs e) => Close();

    private static void SelectComboByTag(ComboBox combo, string tag)
    {
        foreach (var item in combo.Items.OfType<ComboBoxItem>())
        {
            if (string.Equals(item.Tag?.ToString(), tag, StringComparison.OrdinalIgnoreCase))
            {
                combo.SelectedItem = item;
                return;
            }
        }

        combo.SelectedIndex = 0;
    }

    private static TEnum ParseComboEnum<TEnum>(ComboBox combo, TEnum fallback)
        where TEnum : struct, Enum
    {
        if (combo.SelectedItem is ComboBoxItem item
            && Enum.TryParse<TEnum>(item.Tag?.ToString(), ignoreCase: true, out var parsed))
        {
            return parsed;
        }

        return fallback;
    }
}
