// 四标签设置中心逻辑：支持全套凭据状态与清除、输入校验、语言实时重译、镜像更新与运行诊断。
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using QuotaLens.App.Services;
using QuotaLens.Core.Abstractions;
using QuotaLens.Core.Models;
using QuotaLens.Core.Services;
using QuotaLens.Platform.Win32.SystemIntegration;
using QuotaLens.Platform.Win32.Windowing;
using QuotaLens.Providers.ChatGpt;
using QuotaLens.Providers.Claude;
using QuotaLens.Providers.DeepSeek;
using QuotaLens.Providers.Glm;
using QuotaLens.Providers.Kimi;
using QuotaLens.Providers.OpenRouter;

namespace QuotaLens.App.Views;

/// <summary>
/// QuotaLens 集中配置、凭据管理、更新与诊断窗口。
/// </summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1001", Justification = "_updateCts 已在窗口 Closed 事件中取消并释放。")]
public partial class SettingsWindow : Window
{
    private readonly AppSettings _settings;
    private readonly ISecretStore _secretStore;
    private readonly LocalizationService _loc;
    private readonly ThemeService _theme;
    private readonly Action<AppSettings> _onSaved;
    private readonly Func<CancellationToken, Task<UpdateCheckResult>> _checkUpdateAsync;
    private readonly Func<UpdateCheckResult, IProgress<double>, CancellationToken, Task<bool>> _installUpdateAsync;
    private readonly Action<string> _onSkipVersion;
    private readonly Func<string> _getDiagnostics;
    private readonly Func<bool> _isHotkeyRegistered;
    private readonly Version _currentVersion;
    private readonly bool _isPortableBuild;

    private UpdateCheckResult? _latestResult;
    private CancellationTokenSource? _updateCts;
    private bool _isLoading;

    /// <summary>
    /// 初始化设置窗口并加载当前配置、凭据状态与诊断快照。
    /// </summary>
    public SettingsWindow(
        AppSettings settings,
        ISecretStore secretStore,
        LocalizationService loc,
        ThemeService theme,
        Action<AppSettings> onSaved,
        Version currentVersion,
        bool isPortableBuild,
        UpdateCheckResult? initialUpdate,
        Func<CancellationToken, Task<UpdateCheckResult>> checkUpdateAsync,
        Func<UpdateCheckResult, IProgress<double>, CancellationToken, Task<bool>> installUpdateAsync,
        Action<string> onSkipVersion,
        Func<string> getDiagnostics,
        Func<bool> isHotkeyRegistered)
    {
        InitializeComponent();
        _settings = settings;
        _secretStore = secretStore;
        _loc = loc;
        _theme = theme;
        _onSaved = onSaved;
        _currentVersion = currentVersion;
        _isPortableBuild = isPortableBuild;
        _latestResult = initialUpdate;
        _checkUpdateAsync = checkUpdateAsync;
        _installUpdateAsync = installUpdateAsync;
        _onSkipVersion = onSkipVersion;
        _getDiagnostics = getDiagnostics;
        _isHotkeyRegistered = isHotkeyRegistered;

        SourceInitialized += (_, _) => WindowChromeHelper.ApplyDwmPreferences(this, _theme.IsDark);
        _theme.ThemeChanged += OnThemeChanged;
        _loc.LanguageChanged += OnLanguageChanged;
        Closed += (_, _) =>
        {
            _theme.ThemeChanged -= OnThemeChanged;
            _loc.LanguageChanged -= OnLanguageChanged;
            _updateCts?.Cancel();
            _updateCts?.Dispose();
        };

        LoadFromSettings();
        RefreshDynamicTexts();
    }

    private void OnThemeChanged(object? sender, EventArgs e) =>
        WindowChromeHelper.ApplyDwmPreferences(this, _theme.IsDark);

    private void OnLanguageChanged(object? sender, EventArgs e) =>
        RefreshDynamicTexts();

    private void RefreshDynamicTexts()
    {
        RenderVersionInfo();
        RenderCredentialStates();
        RenderHotkeyStatus();
        UpdateModeGuard();
        TxtDiagnostics.Text = _getDiagnostics();
        if (_latestResult is not null)
        {
            RenderUpdateResult(_latestResult);
        }
    }

    private void LoadFromSettings()
    {
        _isLoading = true;
        try
        {
            SyncModeCheckBoxes(_settings.EnabledModes);
            SelectComboByTag(CmbLanguage, _settings.Language.ToString());
            SelectComboByTag(CmbTheme, _settings.Theme.ToString());
            SelectComboByTag(CmbTrayProvider, _settings.TrayProviderId ?? string.Empty);
            SelectComboByTag(CmbFloatingLayer, _settings.FloatingLayer.ToString());
            SelectComboByTag(CmbDockEdge, _settings.DockEdge.ToString());
            SelectComboByTag(CmbTaskbarAnchor, _settings.TaskbarAnchor.ToString());
            SelectComboByTag(CmbTaskbarStyle, _settings.TaskbarStyle.ToString());
            SelectComboByTag(CmbGeminiSource, _settings.GeminiSource.ToString());

            SldOpacity.Value = _settings.FloatingOpacity;
            TxtOpacityValue.Text = $"{_settings.FloatingOpacity:P0}";
            TxtTaskbarOffset.Text = _settings.TaskbarOffsetPx.ToString(CultureInfo.InvariantCulture);
            TxtGlobalHotkey.Text = _settings.GlobalHotkey;

            ChkShowZeroCredits.IsChecked = _settings.ShowZeroCredits;
            ChkClickThrough.IsChecked = _settings.FloatingClickThrough;
            ChkDockAutoHide.IsChecked = _settings.DockAutoHide;
            ChkDockReserve.IsChecked = _settings.DockReserveWorkArea;
            ChkHideFullscreen.IsChecked = _settings.HideInFullscreen;

            TxtPollInterval.Text = _settings.PollIntervalSeconds.ToString(CultureInfo.InvariantCulture);
            TxtLowThreshold.Text = _settings.LowQuotaThresholdPercent.ToString("0.#", CultureInfo.InvariantCulture);
            TxtIdleHours.Text = _settings.IdleResetReminderHours.ToString("0.#", CultureInfo.InvariantCulture);

            ChkNotifications.IsChecked = _settings.EnableNotifications;
            ChkStartup.IsChecked = _settings.LaunchAtStartup;
            ChkDemo.IsChecked = _settings.EnableDemoProviders;
            ChkAutoUpdate.IsChecked = _settings.AutoCheckUpdates;
            TxtMirrorPrefix.Text = _settings.GitHubMirrorPrefix ?? string.Empty;

            ChkChatGpt.IsChecked = _settings.EnabledProviders.Contains("chatgpt");
            ChkGemini.IsChecked = _settings.EnabledProviders.Contains("gemini");
            ChkClaude.IsChecked = _settings.EnabledProviders.Contains("claude");
            ChkDeepSeek.IsChecked = _settings.EnabledProviders.Contains("deepseek");
            ChkOpenRouter.IsChecked = _settings.EnabledProviders.Contains("openrouter");
            ChkGlm.IsChecked = _settings.EnabledProviders.Contains("glm");
            ChkKimi.IsChecked = _settings.EnabledProviders.Contains("kimi");
        }
        finally
        {
            _isLoading = false;
        }
    }

    private void RenderCredentialStates()
    {
        SetCredBadge(TxtChatGptCredState, _secretStore.HasSecret(ChatGptQuotaParser.SecretTokenKey));
        SetCredBadge(TxtClaudeCredState, _secretStore.HasSecret(ClaudeCodeProvider.SecretTokenKey));
        SetCredBadge(TxtDeepSeekCredState, _secretStore.HasSecret(DeepSeekProvider.SecretApiKey));
        SetCredBadge(TxtOpenRouterCredState, _secretStore.HasSecret(OpenRouterProvider.SecretApiKey));
        SetCredBadge(TxtGlmCredState, _secretStore.HasSecret(GlmProvider.SecretApiKey));
        SetCredBadge(TxtKimiCredState, _secretStore.HasSecret(KimiProvider.SecretApiKey));
    }

    private void SetCredBadge(TextBlock block, bool hasSecret)
    {
        block.Text = _loc.GetString(hasSecret ? "CredSaved" : "CredNotSet");
        block.Foreground = QuotaLens.App.ViewModels.QuotaMeterItemViewModel.CreateFrozenBrush(hasSecret ? "#22C55E" : "#94A3B8");
    }

    private void RenderHotkeyStatus()
    {
        var ok = _isHotkeyRegistered();
        TxtHotkeyStatus.Text = _loc.GetString(ok ? "HotkeyRegistered" : "HotkeyFailed");
        TxtHotkeyStatus.Foreground = QuotaLens.App.ViewModels.QuotaMeterItemViewModel.CreateFrozenBrush(ok ? "#22C55E" : "#EF4444");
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
        if (!_isLoading)
        {
            UpdateModeGuard();
        }
    }

    private void UpdateModeGuard()
    {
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

    private void OnResetOffsetClick(object sender, RoutedEventArgs e)
    {
        TxtTaskbarOffset.Text = "0";
    }

    private void OnSaveClick(object sender, RoutedEventArgs e)
    {
        // 严格校验数值输入，无效时给用户明确提示而非静默吞掉
        var pollValid = int.TryParse(TxtPollInterval.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var poll) && poll is >= 30 and <= 3600;
        var lowValid = double.TryParse(TxtLowThreshold.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var low) && low is >= 1 and <= 60;
        var idleValid = double.TryParse(TxtIdleHours.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var idle) && idle is >= 0.5 and <= 48;
        var offsetValid = int.TryParse(TxtTaskbarOffset.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var offset) && offset is >= -1200 and <= 1200;

        if (!pollValid || !lowValid || !idleValid || !offsetValid)
        {
            TxtValidationError.Text = _loc.GetString("ValidationNumberError");
            TxtValidationError.Visibility = Visibility.Visible;
            TxtSavedHint.Text = string.Empty;
            return;
        }

        TxtValidationError.Visibility = Visibility.Collapsed;

        var modes = DisplayModeFlags.None;
        if (ChkModeTray.IsChecked == true) modes |= DisplayModeFlags.Tray;
        if (ChkModeFloating.IsChecked == true) modes |= DisplayModeFlags.Floating;
        if (ChkModeDock.IsChecked == true) modes |= DisplayModeFlags.EdgeDock;
        if (ChkModeTaskbar.IsChecked == true) modes |= DisplayModeFlags.TaskbarOverlay;
        _settings.EnabledModes = modes;

        _settings.Language = ParseComboEnum(CmbLanguage, AppLanguage.Auto);
        _settings.Theme = ParseComboEnum(CmbTheme, AppThemeMode.Dark);
        var trayTag = (CmbTrayProvider.SelectedItem as ComboBoxItem)?.Tag?.ToString();
        _settings.TrayProviderId = string.IsNullOrWhiteSpace(trayTag) ? null : trayTag;
        _settings.FloatingLayer = ParseComboEnum(CmbFloatingLayer, FloatingWindowLayer.Desktop);
        _settings.DockEdge = ParseComboEnum(CmbDockEdge, DockEdge.Right);
        _settings.TaskbarAnchor = ParseComboEnum(CmbTaskbarAnchor, TaskbarAnchor.Left);
        _settings.TaskbarStyle = ParseComboEnum(CmbTaskbarStyle, TaskbarStyle.Rings);
        _settings.GeminiSource = ParseComboEnum(CmbGeminiSource, GeminiSourceMode.Auto);

        _settings.FloatingOpacity = SldOpacity.Value;
        _settings.TaskbarOffsetPx = offset;
        _settings.GlobalHotkey = TxtGlobalHotkey.Text.Trim();
        _settings.ShowZeroCredits = ChkShowZeroCredits.IsChecked == true;
        _settings.FloatingClickThrough = ChkClickThrough.IsChecked == true;
        _settings.DockAutoHide = ChkDockAutoHide.IsChecked == true;
        _settings.DockReserveWorkArea = ChkDockReserve.IsChecked == true;
        _settings.HideInFullscreen = ChkHideFullscreen.IsChecked == true;

        _settings.PollIntervalSeconds = poll;
        _settings.LowQuotaThresholdPercent = low;
        _settings.IdleResetReminderHours = idle;
        _settings.EnableNotifications = ChkNotifications.IsChecked == true;
        _settings.LaunchAtStartup = ChkStartup.IsChecked == true;
        _settings.EnableDemoProviders = ChkDemo.IsChecked == true;
        _settings.AutoCheckUpdates = ChkAutoUpdate.IsChecked == true;
        _settings.GitHubMirrorPrefix = string.IsNullOrWhiteSpace(TxtMirrorPrefix.Text) ? null : TxtMirrorPrefix.Text.Trim();

        _settings.EnabledProviders.Clear();
        if (ChkChatGpt.IsChecked == true) _settings.EnabledProviders.Add("chatgpt");
        if (ChkGemini.IsChecked == true) _settings.EnabledProviders.Add("gemini");
        if (ChkClaude.IsChecked == true) _settings.EnabledProviders.Add("claude");
        if (ChkDeepSeek.IsChecked == true) _settings.EnabledProviders.Add("deepseek");
        if (ChkOpenRouter.IsChecked == true) _settings.EnabledProviders.Add("openrouter");
        if (ChkGlm.IsChecked == true) _settings.EnabledProviders.Add("glm");
        if (ChkKimi.IsChecked == true) _settings.EnabledProviders.Add("kimi");

        SavePasswordIfProvided(PwdChatGptToken, ChatGptQuotaParser.SecretTokenKey);
        if (!string.IsNullOrWhiteSpace(TxtChatGptAccount.Text))
        {
            _secretStore.SetSecret(ChatGptQuotaParser.SecretAccountIdKey, TxtChatGptAccount.Text.Trim());
            TxtChatGptAccount.Clear();
        }

        SavePasswordIfProvided(PwdClaudeToken, ClaudeCodeProvider.SecretTokenKey);
        SavePasswordIfProvided(PwdDeepSeekKey, DeepSeekProvider.SecretApiKey);
        SavePasswordIfProvided(PwdOpenRouterKey, OpenRouterProvider.SecretApiKey);
        SavePasswordIfProvided(PwdGlmKey, GlmProvider.SecretApiKey);
        SavePasswordIfProvided(PwdKimiKey, KimiProvider.SecretApiKey);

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
        RefreshDynamicTexts();
        TxtSavedHint.Text = _loc.GetString("LabelSavedTip");
    }

    private void SavePasswordIfProvided(PasswordBox box, string secretKey)
    {
        if (!string.IsNullOrWhiteSpace(box.Password))
        {
            _secretStore.SetSecret(secretKey, box.Password.Trim());
            box.Clear();
        }
    }

    private void OnClearChatGptClick(object sender, RoutedEventArgs e)
    {
        _secretStore.SetSecret(ChatGptQuotaParser.SecretTokenKey, null);
        _secretStore.SetSecret(ChatGptQuotaParser.SecretAccountIdKey, null);
        RenderCredentialStates();
    }

    private void OnClearClaudeClick(object sender, RoutedEventArgs e) => ClearSecret(ClaudeCodeProvider.SecretTokenKey);

    private void OnClearDeepSeekClick(object sender, RoutedEventArgs e) => ClearSecret(DeepSeekProvider.SecretApiKey);

    private void OnClearOpenRouterClick(object sender, RoutedEventArgs e) => ClearSecret(OpenRouterProvider.SecretApiKey);

    private void OnClearGlmClick(object sender, RoutedEventArgs e) => ClearSecret(GlmProvider.SecretApiKey);

    private void OnClearKimiClick(object sender, RoutedEventArgs e) => ClearSecret(KimiProvider.SecretApiKey);

    private void ClearSecret(string key)
    {
        _secretStore.SetSecret(key, null);
        RenderCredentialStates();
    }

    private void OnCloseClick(object sender, RoutedEventArgs e) => Close();

    private void RenderVersionInfo()
    {
        var pkgLabel = _loc.GetString(_isPortableBuild ? "PkgPortable" : "PkgFdd");
        TxtVersionInfo.Text = $"{_loc.GetString("LabelCurrentVersion")}: v{_currentVersion.ToString(3)} · {pkgLabel}";
    }

    private void RenderUpdateResult(UpdateCheckResult result)
    {
        _latestResult = result;
        BtnOpenRelease.Visibility = !string.IsNullOrWhiteSpace(result.ReleaseUrl) ? Visibility.Visible : Visibility.Collapsed;

        switch (result.Status)
        {
            case UpdateCheckStatus.UpToDate:
                BtnInstallUpdate.Visibility = Visibility.Collapsed;
                BtnSkipVersion.Visibility = Visibility.Collapsed;
                TxtReleaseNotes.Visibility = Visibility.Collapsed;
                TxtUpdateStatus.Text = _loc.GetString("UpdateUpToDate");
                break;

            case UpdateCheckStatus.UpdateAvailable:
                var baseMsg = string.Format(CultureInfo.CurrentCulture, _loc.GetString("UpdateAvailableFmt"), result.TagName);
                var hasAsset = !string.IsNullOrWhiteSpace(result.AssetDownloadUrl) && !string.IsNullOrWhiteSpace(result.ChecksumsUrl);
                var writable = SelfUpdater.IsInstallDirectoryWritable();

                BtnSkipVersion.Visibility = !string.IsNullOrWhiteSpace(result.TagName) ? Visibility.Visible : Visibility.Collapsed;
                if (!hasAsset)
                {
                    BtnInstallUpdate.Visibility = Visibility.Collapsed;
                    TxtUpdateStatus.Text = $"{baseMsg} · {_loc.GetString("UpdateNoAssetHint")}";
                }
                else if (!writable)
                {
                    BtnInstallUpdate.Visibility = Visibility.Collapsed;
                    TxtUpdateStatus.Text = $"{baseMsg} · {_loc.GetString("UpdateReadOnlyHint")}";
                }
                else
                {
                    BtnInstallUpdate.Visibility = Visibility.Visible;
                    TxtUpdateStatus.Text = baseMsg;
                }

                if (!string.IsNullOrWhiteSpace(result.ReleaseNotes))
                {
                    TxtReleaseNotes.Text = result.ReleaseNotes;
                    TxtReleaseNotes.Visibility = Visibility.Visible;
                }
                else
                {
                    TxtReleaseNotes.Visibility = Visibility.Collapsed;
                }
                break;

            case UpdateCheckStatus.Error:
                BtnInstallUpdate.Visibility = Visibility.Collapsed;
                BtnSkipVersion.Visibility = Visibility.Collapsed;
                TxtReleaseNotes.Visibility = Visibility.Collapsed;
                TxtUpdateStatus.Text = string.Format(CultureInfo.CurrentCulture, _loc.GetString("UpdateFailedFmt"), result.ErrorMessage);
                break;
        }
    }

    private async void OnCheckUpdateClick(object sender, RoutedEventArgs e)
    {
        _updateCts?.Cancel();
        _updateCts?.Dispose();
        _updateCts = new CancellationTokenSource();

        BtnCheckUpdate.IsEnabled = false;
        BtnInstallUpdate.Visibility = Visibility.Collapsed;
        TxtUpdateStatus.Text = _loc.GetString("UpdateChecking");

        try
        {
            var result = await _checkUpdateAsync(_updateCts.Token);
            RenderVersionInfo();
            RenderUpdateResult(result);
        }
        catch (OperationCanceledException)
        {
            // 窗口关闭时取消忽略
        }
        catch (Exception ex)
        {
            TxtUpdateStatus.Text = string.Format(CultureInfo.CurrentCulture, _loc.GetString("UpdateFailedFmt"), ex.Message);
        }
        finally
        {
            BtnCheckUpdate.IsEnabled = true;
        }
    }

    private async void OnInstallUpdateClick(object sender, RoutedEventArgs e)
    {
        if (_latestResult is not { Status: UpdateCheckStatus.UpdateAvailable } target)
        {
            return;
        }

        _updateCts?.Cancel();
        _updateCts?.Dispose();
        _updateCts = new CancellationTokenSource();

        BtnCheckUpdate.IsEnabled = false;
        BtnInstallUpdate.IsEnabled = false;
        UpdateProgress.Value = 0;
        UpdateProgress.Visibility = Visibility.Visible;
        TxtUpdateStatus.Text = _loc.GetString("UpdateDownloading");

        var progress = new Progress<double>(pct => UpdateProgress.Value = pct);
        try
        {
            var launched = await _installUpdateAsync(target, progress, _updateCts.Token);
            if (launched)
            {
                TxtUpdateStatus.Text = _loc.GetString("UpdateApplying");
            }
        }
        catch (OperationCanceledException)
        {
            // 取消下载忽略
        }
        catch (Exception ex)
        {
            UpdateProgress.Visibility = Visibility.Collapsed;
            TxtUpdateStatus.Text = string.Format(CultureInfo.CurrentCulture, _loc.GetString("UpdateFailedFmt"), ex.Message);
            BtnCheckUpdate.IsEnabled = true;
            BtnInstallUpdate.IsEnabled = true;
        }
    }

    private void OnSkipVersionClick(object sender, RoutedEventArgs e)
    {
        if (!string.IsNullOrWhiteSpace(_latestResult?.TagName))
        {
            _onSkipVersion(_latestResult.TagName);
            BtnSkipVersion.Visibility = Visibility.Collapsed;
            TxtUpdateStatus.Text = _loc.GetString("UpdateSkippedTip");
        }
    }

    private void OnOpenReleaseClick(object sender, RoutedEventArgs e)
    {
        var url = _latestResult?.ReleaseUrl;
        if (string.IsNullOrWhiteSpace(url) || !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        _ = Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
    }

    private void OnCopyDiagnosticsClick(object sender, RoutedEventArgs e)
    {
        var report = _getDiagnostics();
        TxtDiagnostics.Text = report;
        Clipboard.SetText(report);
        TxtSavedHint.Text = _loc.GetString("DiagCopiedTip");
    }

    private void OnOpenLogDirClick(object sender, RoutedEventArgs e)
    {
        var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "QuotaLens");
        Directory.CreateDirectory(dir);
        _ = Process.Start(new ProcessStartInfo(dir) { UseShellExecute = true });
    }

    private void OnRefreshDiagnosticsClick(object sender, RoutedEventArgs e)
    {
        TxtDiagnostics.Text = _getDiagnostics();
    }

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
