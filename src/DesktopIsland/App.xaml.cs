using System.Windows;
using DesktopIsland.Core;
using DesktopIsland.Core.Win32;
using DesktopIsland.Services;
using DesktopIsland.UI;

namespace DesktopIsland;

public partial class App : Application
{
    private SettingsStore? _settingsStore;
    private StartupService? _startupService;
    private MonitorService? _monitorService;
    private FullscreenMonitorService? _fullscreenService;
    private MediaService? _mediaService;
    private AudioVisualizerService? _audioVisualizerService;
    private AudioControlService? _audioControlService;
    private ClipboardService? _clipboardService;
    private NotesService? _notesService;
    private PomodoroService? _pomodoroService;
    private GoogleCalendarService? _googleCalendarService;
    private VirtualPetService? _virtualPetService;
    private NotificationService? _notificationService;
    private IslandShellViewModel? _shellViewModel;
    private WindowManager? _windowManager;
    private TrayService? _trayService;
    private SettingsWindow? _settingsWindow;
    private AppSettings _settings = new();

    protected override void OnStartup(StartupEventArgs e)
    {
        NativeMethods.TryEnablePerMonitorV2DpiAwareness();
        base.OnStartup(e);

        RegisterExceptionGuards();

        _settingsStore = new SettingsStore();
        _settings = _settingsStore.Load();
        _startupService = new StartupService();

        ThemeService.ApplyTheme(this, _settings);

        _monitorService = new MonitorService();
        _fullscreenService = new FullscreenMonitorService(_monitorService, Dispatcher);

        _mediaService = new MediaService();
        _audioVisualizerService = new AudioVisualizerService(_mediaService, Dispatcher);
        _audioControlService = new AudioControlService();
        _clipboardService = new ClipboardService(Dispatcher);
        _notesService = new NotesService();
        _pomodoroService = new PomodoroService(
            Dispatcher,
            new PomodoroConfig(
                WorkMinutes: _settings.PomodoroWorkMinutes,
                ShortBreakMinutes: _settings.PomodoroShortBreakMinutes,
                LongBreakMinutes: _settings.PomodoroLongBreakMinutes,
                ChimeEnabled: _settings.PomodoroChimeEnabled));
        _pomodoroService.ConfigChanged += OnPomodoroConfigChanged;

        _googleCalendarService = new GoogleCalendarService();

        // Until the user decides, only somebody who already signed in keeps Google Calendar.
        _settings = _settings with
        {
            UseGoogleCalendar = _settings.UseGoogleCalendar ?? _googleCalendarService.HasStoredSession
        };
        _virtualPetService = new VirtualPetService(_mediaService, Dispatcher);
        _notificationService = new NotificationService(Dispatcher);
        if (!_settings.NotificationsEnabled)
        {
            // While enabled, the saved setting may belong to another running instance.
            _notificationService.RecoverAfterCrash();
        }

        _shellViewModel = new IslandShellViewModel(
            _mediaService,
            _audioVisualizerService,
            _audioControlService,
            _clipboardService,
            new FileShelfService(),
            _notesService,
            _pomodoroService,
            _googleCalendarService,
            new LocalCalendarService(),
            _virtualPetService,
            _notificationService,
            Dispatcher);
        _shellViewModel.SetShowPetInCompactIsland(_settings.ShowPetInCompactIsland);

        _windowManager = new WindowManager(
            _monitorService,
            _fullscreenService,
            _shellViewModel,
            _clipboardService,
            Dispatcher);

        _windowManager.ApplySettings(_settings);
        _fullscreenService.SetIncludeMaximized(_settings.TuckOnMaximized);
        _fullscreenService.Start();
        _mediaService.Start();
        _audioVisualizerService.Start();
        _audioControlService.Start();
        _shellViewModel.Calendar.SetUseGoogle(_settings.UseGoogleCalendar == true);
        ApplyNotificationSettings();

        _trayService = new TrayService();
        _trayService.SetVisibleState(_settings.IsVisible);
        _trayService.ToggleVisibilityRequested += OnToggleVisibilityRequested;
        _trayService.SettingsRequested += OnSettingsRequested;
        _trayService.ExitRequested += OnExitRequested;
    }

    protected override void OnExit(ExitEventArgs e)
    {
        if (_settingsWindow is { IsLoaded: true })
        {
            _settingsWindow.Close();
        }

        _settingsWindow = null;
        _shellViewModel?.FlushPendingState();
        _notificationService?.Dispose();
        if (_pomodoroService is not null)
        {
            _pomodoroService.ConfigChanged -= OnPomodoroConfigChanged;
        }

        if (_trayService is not null)
        {
            _trayService.ToggleVisibilityRequested -= OnToggleVisibilityRequested;
            _trayService.SettingsRequested -= OnSettingsRequested;
            _trayService.ExitRequested -= OnExitRequested;
            _trayService.Dispose();
        }

        _fullscreenService?.Dispose();
        _windowManager?.Dispose();
        _shellViewModel?.Dispose();
        _virtualPetService?.Dispose();
        _googleCalendarService?.Dispose();
        _pomodoroService?.Dispose();
        _clipboardService?.Dispose();
        _audioVisualizerService?.Dispose();
        _audioControlService?.Dispose();
        _mediaService?.Dispose();
        _monitorService?.Dispose();

        base.OnExit(e);
    }

    private void OnPomodoroConfigChanged(PomodoroConfig config)
    {
        _settings = _settings with
        {
            PomodoroWorkMinutes = config.WorkMinutes,
            PomodoroShortBreakMinutes = config.ShortBreakMinutes,
            PomodoroLongBreakMinutes = config.LongBreakMinutes,
            PomodoroChimeEnabled = config.ChimeEnabled
        };
        _settingsStore?.Save(_settings);
    }

    private void OnToggleVisibilityRequested()
    {
        _settings = _settings with { IsVisible = !_settings.IsVisible };
        PersistAndApplySettings();
    }

    private void OnSettingsRequested()
    {
        if (_monitorService is null
            || _windowManager is null
            || _googleCalendarService is null
            || _virtualPetService is null
            || _notificationService is null
            || _startupService is null)
        {
            return;
        }

        if (_settingsWindow is { IsLoaded: true })
        {
            _settingsWindow.RefreshState(_settings);
            if (_settingsWindow.WindowState == WindowState.Minimized)
            {
                _settingsWindow.WindowState = WindowState.Normal;
            }

            _settingsWindow.Activate();
            return;
        }

        _settingsWindow = new SettingsWindow(
            _monitorService,
            _googleCalendarService,
            _virtualPetService,
            _notificationService,
            _startupService,
            _settings,
            OnSettingsUpdated);
        _settingsWindow.Closed += (_, _) => _settingsWindow = null;
        _settingsWindow.Show();
        _settingsWindow.Activate();
    }

    private void OnSettingsUpdated(AppSettings updated)
    {
        _settings = updated;
        PersistAndApplySettings();
    }

    private void PersistAndApplySettings()
    {
        ThemeService.ApplyTheme(this, _settings);
        _shellViewModel?.SetShowPetInCompactIsland(_settings.ShowPetInCompactIsland);
        _shellViewModel?.Calendar.SetUseGoogle(_settings.UseGoogleCalendar == true);
        _fullscreenService?.SetIncludeMaximized(_settings.TuckOnMaximized);
        _windowManager?.ApplySettings(_settings);
        _trayService?.SetVisibleState(_settings.IsVisible);
        ApplyNotificationSettings();
        _settingsWindow?.RefreshState(_settings);
        _settingsStore?.Save(_settings);
    }

    private void ApplyNotificationSettings()
    {
        if (_shellViewModel is not null)
        {
            _shellViewModel.Notifications.SoundEnabled = _settings.NotificationSoundEnabled;
        }

        // A hidden island cannot show anything, so Windows takes over again meanwhile.
        _notificationService?.SetEnabled(_settings.NotificationsEnabled && _settings.IsVisible);
    }

    private void OnExitRequested()
    {
        if (_settingsWindow is { IsLoaded: true })
        {
            _settingsWindow.Close();
        }

        Shutdown();
    }

    private void RegisterExceptionGuards()
    {
        DispatcherUnhandledException += (_, args) =>
        {
            CrashLogger.LogException("Dispatcher", args.Exception, isTerminating: false);
            args.Handled = true;
        };

        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            if (args.ExceptionObject is Exception ex)
            {
                CrashLogger.LogException("AppDomain", ex, isTerminating: args.IsTerminating);
            }
            else
            {
                CrashLogger.LogRaw("AppDomain", args.ExceptionObject?.ToString() ?? "Unknown unhandled exception", isTerminating: args.IsTerminating);
            }
        };

        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            CrashLogger.LogException("TaskScheduler", args.Exception, isTerminating: false);
            args.SetObserved();
        };
    }
}
