// 设置窗口逻辑：负责非敏感配置编辑、DPAPI 凭据写入与手动/自动更新交互。
using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using QuotaLens.App.Services;
using QuotaLens.Core.Abstractions;
using QuotaLens.Core.Models;
using QuotaLens.Core.Services;
using QuotaLens.Platform.Win32.SystemIntegration;
using QuotaLens.Platform.Win32.Windowing;
using QuotaLens.Providers.ChatGpt;

namespace QuotaLens.App.Views;

/// <summary>
/// QuotaLens 集中配置与凭据管理窗口。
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
    private readonly Version _currentVersion;
    private readonly bool _isPortableBuild;
    private UpdateCheckResult? _latestResult;
    private CancellationTokenSource? _updateCts;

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
    /// currentVersion : Version
    ///     当前运行版本号。
    /// isPortableBuild : bool
    ///     当前是否为独立单文件便携版。
    /// initialUpdate : UpdateCheckResult?
    ///     后台已检查到的可用更新缓存。
    /// checkUpdateAsync : Func&lt;CancellationToken, Task&lt;UpdateCheckResult&gt;&gt;
    ///     触发检查更新的异步回调。
    /// installUpdateAsync : Func&lt;UpdateCheckResult, IProgress&lt;double&gt;, CancellationToken, Task&lt;bool&gt;&gt;
    ///     下载校验并触发自替换重启的异步回调。
    /// </remarks>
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
        Func<UpdateCheckResult, IProgress<double>, CancellationToken, Task<bool>> installUpdateAsync)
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

        SourceInitialized += (_, _) => WindowChromeHelper.ApplyDwmPreferences(this, _theme.IsDark);
        _theme.ThemeChanged += OnThemeChanged;
        Closed += (_, _) =>
        {
            _theme.ThemeChanged -= OnThemeChanged;
            _updateCts?.Cancel();
            _updateCts?.Dispose();
        };

        LoadFromSettings();
        RenderVersionInfo();
        if (_latestResult is not null)
        {
            RenderUpdateResult(_latestResult);
        }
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
            ChkAutoUpdate.IsChecked = _settings.AutoCheckUpdates;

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
        _settings.AutoCheckUpdates = ChkAutoUpdate.IsChecked == true;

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

    private void RenderVersionInfo()
    {
        var pkgLabel = _loc.GetString(_isPortableBuild ? "PkgPortable" : "PkgFdd");
        TxtVersionInfo.Text = $"{_loc.GetString("LabelCurrentVersion")}: v{_currentVersion.ToString(3)} · {pkgLabel}";
    }

    private void RenderUpdateResult(UpdateCheckResult result)
    {
        _latestResult = result;
        BtnOpenRelease.Visibility = !string.IsNullOrWhiteSpace(result.ReleaseUrl)
            ? Visibility.Visible
            : Visibility.Collapsed;

        switch (result.Status)
        {
            case UpdateCheckStatus.UpToDate:
                BtnInstallUpdate.Visibility = Visibility.Collapsed;
                TxtReleaseNotes.Visibility = Visibility.Collapsed;
                TxtUpdateStatus.Text = _loc.GetString("UpdateUpToDate");
                break;

            case UpdateCheckStatus.UpdateAvailable:
                var baseMsg = string.Format(CultureInfo.CurrentCulture, _loc.GetString("UpdateAvailableFmt"), result.TagName);
                var hasAsset = !string.IsNullOrWhiteSpace(result.AssetDownloadUrl) && !string.IsNullOrWhiteSpace(result.ChecksumsUrl);
                var writable = SelfUpdater.IsInstallDirectoryWritable();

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
            // 取消下载不弹错
        }
        catch (Exception ex)
        {
            UpdateProgress.Visibility = Visibility.Collapsed;
            TxtUpdateStatus.Text = string.Format(CultureInfo.CurrentCulture, _loc.GetString("UpdateFailedFmt"), ex.Message);
            BtnCheckUpdate.IsEnabled = true;
            BtnInstallUpdate.IsEnabled = true;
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
