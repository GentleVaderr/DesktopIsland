using System.Diagnostics;
using System.IO;
using System.Windows;
using DesktopIsland.Core;
using DesktopIsland.Services;
using DesktopIsland.UI;
using DesktopIsland.UI.Themes;

namespace DesktopIsland;

public partial class App : Application
{
    private SettingsStore? _settingsStore;
    private MonitorService? _monitorService;
    private FullscreenMonitorService? _fullscreenService;
    private WindowManager? _windowManager;
    private TrayService? _trayService;
    private SettingsWindow? _settingsWindow;
    private AppSettings _settings = new();

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        RegisterExceptionGuards();

        _settingsStore = new SettingsStore();
        _settings = _settingsStore.Load();

        ThemeManager.ApplyTheme(this, _settings.Theme);

        _monitorService = new MonitorService();
        _fullscreenService = new FullscreenMonitorService(_monitorService, Dispatcher);
        _windowManager = new WindowManager(_monitorService, _fullscreenService, Dispatcher);

        _windowManager.ApplySettings(_settings);
        _fullscreenService.Start();

        _trayService = new TrayService();
        _trayService.SetVisibleState(_settings.IsVisible);
        _trayService.ToggleVisibilityRequested += OnToggleVisibilityRequested;
        _trayService.SettingsRequested += OnSettingsRequested;
        _trayService.ExitRequested += OnExitRequested;
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _trayService?.Dispose();
        _fullscreenService?.Dispose();
        _windowManager?.Dispose();
        _monitorService?.Dispose();

        base.OnExit(e);
    }

    private void OnToggleVisibilityRequested()
    {
        _settings = _settings with { IsVisible = !_settings.IsVisible };
        PersistAndApplySettings();
    }

    private void OnSettingsRequested()
    {
        if (_monitorService is null || _windowManager is null)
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

        _settingsWindow = new SettingsWindow(_monitorService, _settings, OnSettingsUpdated);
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
        ThemeManager.ApplyTheme(this, _settings.Theme);
        _windowManager?.ApplySettings(_settings);
        _trayService?.SetVisibleState(_settings.IsVisible);
        _settingsWindow?.RefreshState(_settings);
        _settingsStore?.Save(_settings);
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
            LogUnhandledException("Dispatcher", args.Exception);
            args.Handled = true;
        };

        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            if (args.ExceptionObject is Exception ex)
            {
                LogUnhandledException("AppDomain", ex);
            }
        };

        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            LogUnhandledException("TaskScheduler", args.Exception);
            args.SetObserved();
        };
    }

    private static void LogUnhandledException(string source, Exception ex)
    {
        Debug.WriteLine($"[DesktopIsland:{source}] {ex}");
        try
        {
            var dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "DesktopIsland");
            Directory.CreateDirectory(dir);
            var logPath = Path.Combine(dir, "errors.log");
            File.AppendAllText(logPath, $"[{DateTimeOffset.Now:O}] [{source}] {ex}{Environment.NewLine}");
        }
        catch
        {
            // Never throw inside an unhandled exception handler.
        }
    }
}
