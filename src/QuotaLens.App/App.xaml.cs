// QuotaLens 应用入口与生命周期编排器：窗口懒加载、单一全屏检测、自定义热键与安全退出。
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Win32;
using QuotaLens.App.Services;
using QuotaLens.App.ViewModels;
using QuotaLens.App.Views;
using QuotaLens.Core.Models;
using QuotaLens.Core.Services;
using QuotaLens.Platform.Win32.Security;
using QuotaLens.Platform.Win32.SystemIntegration;
using QuotaLens.Platform.Win32.Windowing;
using QuotaLens.Providers.Demo;

namespace QuotaLens.App;

/// <summary>
/// 应用程序宿主类，负责单实例保障、按需窗口创建与跨模块装配。
/// </summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1001", Justification = "资源已在 OnExit 生命周期中显式释放。")]
public partial class App : Application
{
    private Mutex? _singleInstanceMutex;
    private JsonSettingsStore _settingsStore = null!;
    private DpapiSecretStore _secretStore = null!;
    private LocalizationService _loc = null!;
    private ThemeService _theme = null!;
    private AlertEvaluator _alertEvaluator = null!;
    private QuotaScheduler _scheduler = null!;
    private MainViewModel _mainViewModel = null!;
    private TrayIconHost _trayHost = null!;
    private GlobalHotkeyService _hotkeyService = null!;

    // 仅在启用对应形态时才创建实例，减少首启内存与句柄占用
    private FloatingWidgetWindow? _floatingWindow;
    private TrayFlyoutWindow? _flyoutWindow;
    private EdgeDockWindow? _dockWindow;
    private TaskbarOverlayWindow? _taskbarWindow;
    private SettingsWindow? _settingsWindow;

    private DispatcherTimer _uiRefreshTimer = null!;
    private AppUpdateService _updateService = null!;
    private Version _currentVersion = new(0, 1, 0);
    private bool _isPortableBuild;
    private UpdateCheckResult? _availableUpdate;
    private DateTimeOffset _lastUpdateCheckUtc = DateTimeOffset.MinValue;
    private AppSettings _settings = null!;
    private bool _temporarilyHiddenByHotkey;
    private bool _hiddenByFullscreen;
    private int _tickCount;

    /// <inheritdoc />
    protected override void OnStartup(StartupEventArgs e)
    {
        RegisterGlobalExceptionHandlers();
        base.OnStartup(e);

        try
        {
            InitializeApplication(e);
        }
        catch (Exception ex)
        {
            LogCrash("OnStartup", ex);
            MessageBox.Show(
                $"QuotaLens failed to start:\n{ex.Message}\n\nLog saved to:\n{GetCrashLogPath()}",
                "QuotaLens Error",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            Shutdown(-1);
        }
    }

    private void InitializeApplication(StartupEventArgs e)
    {
        _settingsStore = new JsonSettingsStore();
        _secretStore = new DpapiSecretStore();
        _settings = _settingsStore.Load();

        _loc = new LocalizationService();
        _theme = new ThemeService();
        _loc.Apply(_settings.Language);
        _theme.Apply(_settings.Theme);

        _singleInstanceMutex = new Mutex(initiallyOwned: true, "QuotaLens.SingleInstance.Mutex", out var isOwner);
        if (!isOwner)
        {
            MessageBox.Show(
                _loc.GetString("AlreadyRunningTip"),
                _loc.GetString("AppName"),
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            Shutdown();
            return;
        }

        _alertEvaluator = new AlertEvaluator();
        _updateService = new AppUpdateService();
        _currentVersion = ResolveCurrentVersion();
        _isPortableBuild = SelfUpdater.IsPortableBuild();

        _mainViewModel = new MainViewModel(
            _loc,
            refreshAction: () => _scheduler.RefreshAllAsync(),
            openSettingsAction: OpenSettings);

        _trayHost = new TrayIconHost(
            _loc,
            getModes: () => _settings.EnabledModes,
            toggleMode: ToggleDisplayMode,
            onLeftClick: () => EnsureFlyoutWindow().ToggleAt(),
            onRefresh: () => _mainViewModel.RefreshCommand.Execute(null),
            onOpenSettings: OpenSettings,
            onSwitchLanguage: SwitchLanguage,
            onExit: ExitApplication,
            getAvailableUpdateTag: () => _availableUpdate?.TagName);

        _hotkeyService = new GlobalHotkeyService();
        _hotkeyService.HotkeyPressed += (_, _) => OnGlobalHotkeyPressed();
        _ = _hotkeyService.Register(_settings.GlobalHotkey);

        _scheduler = new QuotaScheduler(
            QuotaProviderRegistry.CreateDefaultProviders(),
            _secretStore,
            () => _settings);
        _scheduler.SnapshotUpdated += OnSnapshotUpdated;

        _loc.LanguageChanged += (_, _) =>
        {
            _mainViewModel.RebuildCards(_settings);
            _trayHost.RebuildMenu();
        };

        ApplyAllSettings();
        _scheduler.Start();
        _ = MarkLoadedFallbackAsync();

        _uiRefreshTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _uiRefreshTimer.Tick += OnUiTick;
        _uiRefreshTimer.Start();

        SystemEvents.PowerModeChanged += OnPowerModeChanged;
        SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;

        if (e.Args.Contains("--settings", StringComparer.OrdinalIgnoreCase))
        {
            OpenSettings();
        }

        if (_settings.AutoCheckUpdates)
        {
            _ = ScheduleSilentUpdateCheckAsync();
        }
    }

    private async Task MarkLoadedFallbackAsync()
    {
        await Task.Delay(TimeSpan.FromSeconds(12)).ConfigureAwait(false);
        _ = Dispatcher.BeginInvoke(() => _mainViewModel.MarkInitialLoadCompleted(_settings));
    }

    /// <inheritdoc />
    protected override void OnExit(ExitEventArgs e)
    {
        SystemEvents.PowerModeChanged -= OnPowerModeChanged;
        SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;

        _uiRefreshTimer?.Stop();
        _hotkeyService?.Dispose();
        _floatingWindow?.Dispose();
        _dockWindow?.Dispose();
        _taskbarWindow?.Dispose();
        _trayHost?.Dispose();

        // 限制后台调度释放等待时长，防止更新脚本超时
        if (_scheduler is not null)
        {
            var disposeTask = _scheduler.DisposeAsync().AsTask();
            _ = Task.WhenAny(disposeTask, Task.Delay(1500)).GetAwaiter().GetResult();
        }

        _singleInstanceMutex?.Dispose();
        base.OnExit(e);
    }

    private TrayFlyoutWindow EnsureFlyoutWindow() => _flyoutWindow ??= new TrayFlyoutWindow(_mainViewModel);

    private FloatingWidgetWindow EnsureFloatingWindow() => _floatingWindow ??= new FloatingWidgetWindow(
        _mainViewModel,
        onPositionChanged: (left, top) =>
        {
            _settings.FloatingLeft = left;
            _settings.FloatingTop = top;
            _settingsStore.Save(_settings);
        },
        onLayerChanged: layer =>
        {
            _settings.FloatingLayer = layer;
            _settingsStore.Save(_settings);
            _floatingWindow?.ApplySettings(_settings);
        },
        onClickThroughChanged: clickThrough =>
        {
            _settings.FloatingClickThrough = clickThrough;
            _settingsStore.Save(_settings);
            _floatingWindow?.ApplySettings(_settings);
        },
        onEnsureTray: EnsureTrayEnabled,
        onHideRequested: () => ToggleDisplayMode(DisplayModeFlags.Floating));

    private EdgeDockWindow EnsureDockWindow() => _dockWindow ??= new EdgeDockWindow(
        _mainViewModel,
        EnsureTrayEnabled,
        ExitApplication);

    private TaskbarOverlayWindow EnsureTaskbarWindow() => _taskbarWindow ??= new TaskbarOverlayWindow(
        _mainViewModel,
        onClicked: anchor =>
        {
            EnsureFlyoutWindow().ToggleAt(anchor);
            _taskbarWindow?.EnsureAboveTaskbar();
        },
        onEnsureTray: EnsureTrayEnabled,
        onExit: ExitApplication,
        onStyleChanged: style =>
        {
            _settings.TaskbarStyle = style;
            _settingsStore.Save(_settings);
            _taskbarWindow?.Configure(
                enabled: _settings.EnabledModes.HasFlag(DisplayModeFlags.TaskbarOverlay) && !_temporarilyHiddenByHotkey,
                anchor: _settings.TaskbarAnchor,
                style: _settings.TaskbarStyle,
                offsetPx: _settings.TaskbarOffsetPx,
                fullscreenSuppressed: _hiddenByFullscreen);
        },
        onOffsetChanged: offset =>
        {
            _settings.TaskbarOffsetPx = offset;
            _settingsStore.Save(_settings);
        });

    private void ApplyAllSettings()
    {
        _settings.Normalize();
        _loc.Apply(_settings.Language);
        _theme.Apply(_settings.Theme);
        StartupManager.SetEnabled(_settings.LaunchAtStartup);
        _ = _hotkeyService.Register(_settings.GlobalHotkey);

        _trayHost.IsVisible = _settings.EnabledModes.HasFlag(DisplayModeFlags.Tray);
        _trayHost.RebuildMenu();

        ApplyWindowVisibility();
        _mainViewModel.RebuildCards(_settings);
        UpdateTraySummary();
    }

    private void ApplyWindowVisibility()
    {
        var suppressed = _temporarilyHiddenByHotkey || _hiddenByFullscreen;

        if (_settings.EnabledModes.HasFlag(DisplayModeFlags.Floating) && !suppressed)
        {
            var win = EnsureFloatingWindow();
            win.ApplySettings(_settings);
            if (!win.IsVisible)
            {
                win.Show();
            }
        }
        else
        {
            _floatingWindow?.Hide();
        }

        if (_settings.EnabledModes.HasFlag(DisplayModeFlags.EdgeDock) && !suppressed)
        {
            EnsureDockWindow().ApplySettings(_settings);
        }
        else
        {
            _dockWindow?.DeactivateDock();
        }

        if (_settings.EnabledModes.HasFlag(DisplayModeFlags.TaskbarOverlay))
        {
            EnsureTaskbarWindow().Configure(
                enabled: !_temporarilyHiddenByHotkey,
                anchor: _settings.TaskbarAnchor,
                style: _settings.TaskbarStyle,
                offsetPx: _settings.TaskbarOffsetPx,
                fullscreenSuppressed: _hiddenByFullscreen);
        }
        else
        {
            _taskbarWindow?.Configure(
                enabled: false,
                anchor: _settings.TaskbarAnchor,
                style: _settings.TaskbarStyle,
                offsetPx: _settings.TaskbarOffsetPx,
                fullscreenSuppressed: true);
        }
    }

    private void ToggleDisplayMode(DisplayModeFlags flag)
    {
        if (_settings.EnabledModes.HasFlag(flag))
        {
            _settings.EnabledModes &= ~flag;
        }
        else
        {
            _settings.EnabledModes |= flag;
        }

        _settings.Normalize();
        _settingsStore.Save(_settings);
        _temporarilyHiddenByHotkey = false;
        ApplyAllSettings();
    }

    private void EnsureTrayEnabled()
    {
        if (_settings.EnabledModes.HasFlag(DisplayModeFlags.Tray))
        {
            return;
        }

        _settings.EnabledModes |= DisplayModeFlags.Tray;
        _settingsStore.Save(_settings);
        ApplyAllSettings();
    }

    private void SwitchLanguage(AppLanguage language)
    {
        _settings.Language = language;
        _settingsStore.Save(_settings);
        _loc.Apply(language);
    }

    private void OnGlobalHotkeyPressed()
    {
        if (_settings.FloatingClickThrough && _settings.EnabledModes.HasFlag(DisplayModeFlags.Floating))
        {
            _settings.FloatingClickThrough = false;
            _settingsStore.Save(_settings);
            _floatingWindow?.ApplySettings(_settings);
            return;
        }

        _temporarilyHiddenByHotkey = !_temporarilyHiddenByHotkey;
        ApplyWindowVisibility();
    }

    private void OnSnapshotUpdated(object? sender, QuotaSnapshot snapshot)
    {
        Dispatcher.BeginInvoke(() =>
        {
            _mainViewModel.UpsertSnapshot(snapshot, _settings);
            UpdateTraySummary();

            var alerts = _alertEvaluator.Evaluate(snapshot, _settings, DateTimeOffset.UtcNow);
            foreach (var alert in alerts)
            {
                DispatchAlert(alert);
            }
        });
    }

    private void DispatchAlert(QuotaAlert alert)
    {
        switch (alert.Kind)
        {
            case AlertKind.LowQuota:
                _trayHost.Notify(
                    _loc.GetString("AlertLowTitle"),
                    $"{alert.ProviderName} ({alert.MeterLabel}): {alert.RemainingPercent:0}%",
                    isWarning: true);
                break;
            case AlertKind.IdleResetWaste:
                var resetText = alert.TimeUntilReset is { } span
                    ? QuotaPaceCalculator.FormatCompactDuration(span, _loc.IsChinese)
                    : string.Empty;
                _trayHost.Notify(
                    _loc.GetString("AlertIdleTitle"),
                    $"{alert.ProviderName} ({alert.MeterLabel}): {alert.RemainingPercent:0}% · {resetText}",
                    isWarning: false);
                break;
            case AlertKind.AuthExpired:
                _trayHost.Notify(
                    _loc.GetString("AlertAuthTitle"),
                    alert.ProviderName,
                    isWarning: true);
                break;
        }
    }

    private void UpdateTraySummary()
    {
        var (remaining, tooltip) = _mainViewModel.GetTraySummary(_settings);
        _trayHost.UpdateMetric(remaining, tooltip);
    }

    private void OnUiTick(object? sender, EventArgs e)
    {
        _tickCount++;

        // 集中检测全屏状态并广播给全部窗口，消除重复定时器 P/Invoke
        var shouldHide = _settings.HideInFullscreen && TaskbarAndScreenService.IsFullscreenAppActive();
        if (shouldHide != _hiddenByFullscreen)
        {
            _hiddenByFullscreen = shouldHide;
            _taskbarWindow?.SetFullscreenSuppressed(shouldHide);
            ApplyWindowVisibility();
        }

        if (_tickCount % 15 == 0)
        {
            _mainViewModel.RebuildCards(_settings);
        }

        if (_settings.AutoCheckUpdates && DateTimeOffset.UtcNow - _lastUpdateCheckUtc >= TimeSpan.FromHours(12))
        {
            _ = CheckForUpdateCoreAsync(silent: true, CancellationToken.None);
        }
    }

    private async Task ScheduleSilentUpdateCheckAsync()
    {
        await Task.Delay(TimeSpan.FromSeconds(15)).ConfigureAwait(false);
        await CheckForUpdateCoreAsync(silent: true, CancellationToken.None).ConfigureAwait(false);
    }

    private async Task<UpdateCheckResult> CheckForUpdateCoreAsync(bool silent, CancellationToken cancellationToken)
    {
        var result = await _updateService
            .CheckForUpdateAsync(_currentVersion, _isPortableBuild, cancellationToken)
            .ConfigureAwait(false);

        // 网络失败仅延迟 10 分钟后允许重试，避免静默锁死 12 小时
        _lastUpdateCheckUtc = result.Status == UpdateCheckStatus.Error
            ? DateTimeOffset.UtcNow - TimeSpan.FromHours(11.8)
            : DateTimeOffset.UtcNow;

        if (result.Status == UpdateCheckStatus.UpdateAvailable)
        {
            if (silent && string.Equals(result.TagName, _settings.SkippedUpdateTag, StringComparison.OrdinalIgnoreCase))
            {
                return result;
            }

            _availableUpdate = result;
            _ = Dispatcher.BeginInvoke(() =>
            {
                _mainViewModel.SetAvailableUpdate(result.TagName);
                _trayHost.RebuildMenu();
            });
        }
        else if (result.Status == UpdateCheckStatus.UpToDate)
        {
            _availableUpdate = null;
            _ = Dispatcher.BeginInvoke(() =>
            {
                _mainViewModel.SetAvailableUpdate(null);
                _trayHost.RebuildMenu();
            });
        }

        return result;
    }

    private async Task<bool> InstallUpdateCoreAsync(
        UpdateCheckResult update,
        IProgress<double> progress,
        CancellationToken cancellationToken)
    {
        var stagedDir = await _updateService
            .DownloadVerifyAndExtractAsync(update, progress, _settings.GitHubMirrorPrefix, cancellationToken)
            .ConfigureAwait(false);

        var launched = SelfUpdater.LaunchApplyScript(stagedDir, _isPortableBuild);
        if (launched)
        {
            _ = Dispatcher.BeginInvoke(Shutdown);
        }

        return launched;
    }

    private static Version ResolveCurrentVersion()
    {
        var entry = Assembly.GetEntryAssembly();
        var infoAttr = entry?.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (AppUpdateService.ParseVersionTag(infoAttr) is { } parsed)
        {
            return parsed;
        }

        return entry?.GetName().Version ?? new Version(0, 2, 0);
    }

    private void OnPowerModeChanged(object sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.Resume)
        {
            _ = _scheduler.RefreshAllAsync();
        }
    }

    private void OnUserPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
    {
        if (e.Category == UserPreferenceCategory.General && _settings.Theme == AppThemeMode.System)
        {
            Dispatcher.BeginInvoke(() => _theme.Apply(AppThemeMode.System));
        }
    }

    private void OpenSettings()
    {
        if (_settingsWindow is { IsVisible: true })
        {
            _settingsWindow.Activate();
            return;
        }

        _settingsWindow = new SettingsWindow(
            _settings,
            _secretStore,
            _loc,
            _theme,
            saved =>
            {
                _settingsStore.Save(saved);
                _temporarilyHiddenByHotkey = false;
                ApplyAllSettings();
                _ = _scheduler.RefreshAllAsync();
            },
            _currentVersion,
            _isPortableBuild,
            _availableUpdate,
            ct => CheckForUpdateCoreAsync(silent: false, ct),
            InstallUpdateCoreAsync,
            skippedTag =>
            {
                _settings.SkippedUpdateTag = skippedTag;
                _settingsStore.Save(_settings);
                _availableUpdate = null;
                _mainViewModel.SetAvailableUpdate(null);
                _trayHost.RebuildMenu();
            },
            () => _mainViewModel.BuildDiagnosticsReport(_currentVersion, _isPortableBuild),
            () => _hotkeyService.IsRegistered);
        _settingsWindow.Closed += (_, _) => _settingsWindow = null;
        _settingsWindow.Show();
        _settingsWindow.Activate();
    }

    private void RegisterGlobalExceptionHandlers()
    {
        DispatcherUnhandledException += (_, args) =>
        {
            LogCrash("DispatcherUnhandledException", args.Exception);
            MessageBox.Show(
                $"Unexpected error:\n{args.Exception.Message}\n\nLog saved to:\n{GetCrashLogPath()}",
                "QuotaLens Error",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            args.Handled = true;
            Shutdown(-1);
        };

        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            if (args.ExceptionObject is Exception ex)
            {
                LogCrash("AppDomainUnhandledException", ex);
            }
        };

        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            LogCrash("UnobservedTaskException", args.Exception);
            args.SetObserved();
        };
    }

    private static string GetCrashLogPath()
    {
        var baseDir = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return Path.Combine(baseDir, "QuotaLens", "crash.log");
    }

    private static void LogCrash(string source, Exception ex)
    {
        try
        {
            var path = GetCrashLogPath();
            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            var entry = $"[{DateTimeOffset.Now:O}] {source}{Environment.NewLine}{ex}{Environment.NewLine}{Environment.NewLine}";
            File.AppendAllText(path, entry);
        }
        catch
        {
            // 日志写入失败不应触发二次崩溃
        }
    }

    private void ExitApplication() => Shutdown();
}
