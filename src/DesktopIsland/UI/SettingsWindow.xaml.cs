using System.Windows;
using System.Windows.Controls;
using DesktopIsland.Core;
using DesktopIsland.Services;
using DesktopIsland.UI.Themes;

namespace DesktopIsland.UI;

public partial class SettingsWindow : Window
{
    private readonly MonitorService _monitorService;
    private readonly GoogleCalendarService _calendarService;
    private readonly Action<AppSettings> _onSettingsChanged;
    private AppSettings _currentSettings;
    private bool _isUpdatingUi;

    public SettingsWindow(
        MonitorService monitorService,
        GoogleCalendarService calendarService,
        AppSettings initialSettings,
        Action<AppSettings> onSettingsChanged)
    {
        InitializeComponent();

        _monitorService = monitorService;
        _calendarService = calendarService;
        _currentSettings = initialSettings;
        _onSettingsChanged = onSettingsChanged;

        _monitorService.MonitorsChanged += OnMonitorsChanged;
        _calendarService.StateChanged += OnCalendarStateChanged;
        Closed += OnWindowClosed;

        PopulateMonitors();
        RefreshState(initialSettings);
        RefreshCalendarUi();
    }

    public void RefreshState(AppSettings settings)
    {
        _isUpdatingUi = true;
        try
        {
            _currentSettings = settings;
            ShowOnAllMonitorsCheckBox.IsChecked = settings.ShowOnAllMonitors;
            MonitorComboBox.IsEnabled = !settings.ShowOnAllMonitors;
            VisibleCheckBox.IsChecked = settings.IsVisible;

            SelectMonitorInCombo(settings.TargetMonitorDeviceName);

            var theme = ThemeManager.NormalizeThemeName(settings.Theme);
            DarkThemeRadio.IsChecked = string.Equals(theme, "Dark", StringComparison.OrdinalIgnoreCase);
            MonokaiThemeRadio.IsChecked = string.Equals(theme, "Monokai", StringComparison.OrdinalIgnoreCase);
            CatppuccinThemeRadio.IsChecked = string.Equals(theme, "Catppuccin", StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            _isUpdatingUi = false;
        }
    }

    private void RefreshCalendarUi()
    {
        CalendarStatusText.Text = _calendarService.StatusMessage;

        if (_calendarService.IsConnecting)
        {
            CalendarActionButton.Content = "Google ile Bağlan";
            CalendarActionButton.IsEnabled = false;
            CalendarCancelButton.Visibility = Visibility.Visible;
            return;
        }

        CalendarCancelButton.Visibility = Visibility.Collapsed;
        if (_calendarService.IsConnected)
        {
            CalendarActionButton.Content = "Bağlantıyı Kes";
            CalendarActionButton.IsEnabled = true;
        }
        else
        {
            CalendarActionButton.Content = "Google ile Bağlan";
            CalendarActionButton.IsEnabled = _calendarService.IsConfigured;
        }
    }

    private void OnCalendarStateChanged(CalendarConnectionState state, string message)
    {
        Dispatcher.BeginInvoke(RefreshCalendarUi);
    }

    private async void OnCalendarActionClicked(object sender, RoutedEventArgs e)
    {
        CalendarActionButton.IsEnabled = false;
        try
        {
            if (_calendarService.IsConnected)
            {
                await _calendarService.DisconnectAsync();
            }
            else
            {
                await _calendarService.ConnectAsync();
            }
        }
        finally
        {
            RefreshCalendarUi();
        }
    }

    private void OnCalendarCancelClicked(object sender, RoutedEventArgs e)
    {
        _calendarService.CancelConnect();
    }

    private void PopulateMonitors()
    {
        _isUpdatingUi = true;
        try
        {
            MonitorComboBox.ItemsSource = _monitorService.Monitors;
            SelectMonitorInCombo(_currentSettings.TargetMonitorDeviceName);
        }
        finally
        {
            _isUpdatingUi = false;
        }
    }

    private void SelectMonitorInCombo(string? targetDeviceName)
    {
        var monitors = _monitorService.Monitors;
        if (monitors.Count == 0)
        {
            MonitorComboBox.SelectedItem = null;
            return;
        }

        var selected = !string.IsNullOrWhiteSpace(targetDeviceName)
            ? monitors.FirstOrDefault(
                m => string.Equals(m.DeviceName, targetDeviceName, StringComparison.OrdinalIgnoreCase))
            : null;

        MonitorComboBox.SelectedItem = selected ?? _monitorService.GetPrimaryOrFirst();
    }

    private void OnMonitorsChanged()
    {
        Dispatcher.BeginInvoke(PopulateMonitors);
    }

    private void OnMonitorSettingsChanged(object sender, RoutedEventArgs e)
    {
        if (_isUpdatingUi)
        {
            return;
        }

        var allMonitors = ShowOnAllMonitorsCheckBox.IsChecked == true;
        MonitorComboBox.IsEnabled = !allMonitors;
        EmitUpdate(_currentSettings with { ShowOnAllMonitors = allMonitors });
    }

    private void OnMonitorSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isUpdatingUi || MonitorComboBox.SelectedItem is not MonitorInfo selected)
        {
            return;
        }

        EmitUpdate(_currentSettings with { TargetMonitorDeviceName = selected.DeviceName });
    }

    private void OnThemeRadioChecked(object sender, RoutedEventArgs e)
    {
        if (_isUpdatingUi)
        {
            return;
        }

        var theme = sender switch
        {
            _ when ReferenceEquals(sender, MonokaiThemeRadio) => "Monokai",
            _ when ReferenceEquals(sender, CatppuccinThemeRadio) => "Catppuccin",
            _ => "Dark"
        };

        EmitUpdate(_currentSettings with { Theme = theme });
    }

    private void OnVisibilityChanged(object sender, RoutedEventArgs e)
    {
        if (_isUpdatingUi)
        {
            return;
        }

        EmitUpdate(_currentSettings with { IsVisible = VisibleCheckBox.IsChecked == true });
    }

    private void EmitUpdate(AppSettings updated)
    {
        _currentSettings = updated;
        _onSettingsChanged(updated);
    }

    private void OnCloseClicked(object sender, RoutedEventArgs e)
    {
        Close();
    }

    private void OnWindowClosed(object? sender, EventArgs e)
    {
        _monitorService.MonitorsChanged -= OnMonitorsChanged;
        _calendarService.StateChanged -= OnCalendarStateChanged;
        Closed -= OnWindowClosed;
    }
}
