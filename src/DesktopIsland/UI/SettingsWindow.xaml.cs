using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using DesktopIsland.Core;
using DesktopIsland.Modules.Notifications;
using DesktopIsland.Services;

namespace DesktopIsland.UI;

public partial class SettingsWindow : Window
{
    private readonly MonitorService _monitorService;
    private readonly GoogleCalendarService _calendarService;
    private readonly VirtualPetService _virtualPetService;
    private readonly NotificationService _notificationService;
    private readonly StartupService _startupService;
    private readonly Action<AppSettings> _onSettingsChanged;
    private AppSettings _currentSettings = new AppSettings().Normalized();
    private IReadOnlyList<ThemePalette> _palettes = Array.Empty<ThemePalette>();
    private bool _isInitializing = true;
    private bool _isUpdatingUi;

    public SettingsWindow(
        MonitorService monitorService,
        GoogleCalendarService calendarService,
        VirtualPetService virtualPetService,
        NotificationService notificationService,
        StartupService startupService,
        AppSettings initialSettings,
        Action<AppSettings> onSettingsChanged)
    {
        _monitorService = monitorService;
        _calendarService = calendarService;
        _virtualPetService = virtualPetService;
        _notificationService = notificationService;
        _startupService = startupService;
        _currentSettings = initialSettings.Normalized();
        _onSettingsChanged = onSettingsChanged;

        try
        {
            InitializeComponent();

            _monitorService.MonitorsChanged += OnMonitorsChanged;
            _calendarService.StateChanged += OnCalendarStateChanged;
            _virtualPetService.StateChanged += OnPetStateChanged;
            _notificationService.StateChanged += OnNotificationStateChanged;
            Closed += OnWindowClosed;

            PopulateMonitors();
            RefreshState(_currentSettings);
            RefreshCalendarUi();
            RefreshPetSpeciesUi(_virtualPetService.CurrentSnapshot.Species);
        }
        finally
        {
            _isInitializing = false;
        }
    }

    public void RefreshState(AppSettings settings)
    {
        var normalized = settings.Normalized();
        _isUpdatingUi = true;
        try
        {
            _currentSettings = normalized;
            ShowOnAllMonitorsCheckBox.IsChecked = normalized.ShowOnAllMonitors;
            MonitorComboBox.IsEnabled = !normalized.ShowOnAllMonitors;
            VisibleCheckBox.IsChecked = normalized.IsVisible;
            TuckOnMaximizedCheckBox.IsChecked = normalized.TuckOnMaximized;
            GoogleCalendarCheckBox.IsChecked = normalized.UseGoogleCalendar == true;
            RefreshCalendarUi();
            StartWithWindowsCheckBox.IsChecked = _startupService.IsEnabled();
            ShowPetInCompactCheckBox.IsChecked = normalized.ShowPetInCompactIsland;
            NotificationsCheckBox.IsChecked = normalized.NotificationsEnabled;
            NotificationSoundCheckBox.IsChecked = normalized.NotificationSoundEnabled;
            RefreshNotificationStatus();

            SelectMonitorInCombo(normalized.TargetMonitorDeviceName);
            PopulateThemes(normalized);
            RefreshCustomColorInputs(normalized.CustomColors!);

            var opacityPercent = (int)Math.Round(normalized.BackgroundOpacity * 100.0);
            OpacitySlider.Value = Math.Clamp(opacityPercent, 20, 100);
            OpacityValueText.Text = $"Opaklık: %{opacityPercent}";
        }
        finally
        {
            _isUpdatingUi = false;
        }

        RefreshPetSpeciesUi(_virtualPetService.CurrentSnapshot.Species);
    }

    private void PopulateThemes(AppSettings settings)
    {
        var themeId = ThemeService.NormalizeThemeId(settings.Theme);
        _palettes = ThemeService.GetAllPalettes(settings.CustomColors);
        ThemeComboBox.ItemsSource = _palettes;
        ThemeComboBox.SelectedItem = _palettes.FirstOrDefault(
            p => string.Equals(p.Id, themeId, StringComparison.OrdinalIgnoreCase))
            ?? _palettes[0];

        CustomPalettePanel.Visibility = string.Equals(themeId, ThemeService.CustomThemeId, StringComparison.OrdinalIgnoreCase)
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    private void RefreshCustomColorInputs(CustomThemeColors custom)
    {
        SyncHexField(CustomBgBox, CustomBgSwatch, custom.Background);
        SyncHexField(CustomSurfaceBox, CustomSurfaceSwatch, custom.Surface);
        SyncHexField(CustomBorderBox, CustomBorderSwatch, custom.Border);
        SyncHexField(CustomAccentBox, CustomAccentSwatch, custom.Accent);
        SyncHexField(CustomSecondaryBox, CustomSecondarySwatch, custom.SecondaryAccent);
        SyncHexField(CustomTextBox, CustomTextSwatch, custom.TextPrimary);
    }

    private void SyncHexField(TextBox box, Button swatch, string hex)
    {
        if (!box.IsKeyboardFocused)
        {
            box.Text = hex;
            box.ClearValue(Border.BorderBrushProperty);
        }

        swatch.Background = ThemeService.CreateFrozenBrush(hex, Color.FromRgb(24, 24, 37));
    }

    private void RefreshPetSpeciesUi(PetSpecies species)
    {
        var prev = _isUpdatingUi;
        _isUpdatingUi = true;
        try
        {
            PetCatRadio.IsChecked = species == PetSpecies.Cat;
            PetDogRadio.IsChecked = species == PetSpecies.Dog;
            PetDinoRadio.IsChecked = species == PetSpecies.Dino;
            PetGhostRadio.IsChecked = species == PetSpecies.Ghost;
            PetFoxRadio.IsChecked = species == PetSpecies.Fox;
            PetFrogRadio.IsChecked = species == PetSpecies.Frog;
        }
        finally
        {
            _isUpdatingUi = prev;
        }
    }

    private void OnPetStateChanged(PetSnapshot snapshot)
    {
        Dispatcher.BeginInvoke(() => RefreshPetSpeciesUi(snapshot.Species));
    }

    private void RefreshCalendarUi()
    {
        var useGoogle = _currentSettings.UseGoogleCalendar == true;
        GoogleCalendarPanel.Visibility = useGoogle ? Visibility.Visible : Visibility.Collapsed;
        CalendarStatusText.Text = !useGoogle
            ? "Kapalı: takvim bu bilgisayarda çalışır, giriş gerekmez."
            : _calendarService.IsConfigured
                ? _calendarService.StatusMessage
                : "Bu sürümde Google bağlantı dosyası (oauth.config.json) yok. Kurulumu GitHub sayfasında anlatılıyor.";

        if (_calendarService.IsConnecting)
        {
            CalendarActionButton.Content = "[ GOOGLE İLE BAĞLAN ]";
            CalendarActionButton.IsEnabled = false;
            CalendarCancelButton.Visibility = Visibility.Visible;
            return;
        }

        CalendarCancelButton.Visibility = Visibility.Collapsed;
        if (_calendarService.IsConnected)
        {
            CalendarActionButton.Content = "[ BAĞLANTIYI KES ]";
            CalendarActionButton.IsEnabled = true;
        }
        else
        {
            CalendarActionButton.Content = "[ GOOGLE İLE BAĞLAN ]";
            CalendarActionButton.IsEnabled = _calendarService.IsConfigured;
        }
    }

    private void OnCalendarStateChanged(CalendarConnectionState state, string message)
    {
        Dispatcher.BeginInvoke(RefreshCalendarUi);
    }

    private async void OnCalendarActionClicked(object sender, RoutedEventArgs e)
    {
        if (_isInitializing || !IsInitialized || CalendarActionButton is null || _calendarService is null)
        {
            return;
        }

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
        if (_isInitializing || !IsInitialized || _calendarService is null)
        {
            return;
        }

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
        if (_isInitializing || !IsInitialized || _isUpdatingUi || ShowOnAllMonitorsCheckBox is null || MonitorComboBox is null)
        {
            return;
        }

        var allMonitors = ShowOnAllMonitorsCheckBox.IsChecked == true;
        MonitorComboBox.IsEnabled = !allMonitors;
        EmitUpdate(_currentSettings with { ShowOnAllMonitors = allMonitors });
    }

    private void OnMonitorSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isInitializing || !IsInitialized || _isUpdatingUi || MonitorComboBox?.SelectedItem is not MonitorInfo selected)
        {
            return;
        }

        EmitUpdate(_currentSettings with { TargetMonitorDeviceName = selected.DeviceName });
    }

    private void OnThemeSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isInitializing || !IsInitialized || _isUpdatingUi || ThemeComboBox?.SelectedItem is not ThemePalette selected)
        {
            return;
        }

        if (CustomPalettePanel is not null)
        {
            CustomPalettePanel.Visibility = selected.IsCustom ? Visibility.Visible : Visibility.Collapsed;
        }

        EmitUpdate(_currentSettings with { Theme = selected.Id });
    }

    private void OnCustomHexChanged(object sender, TextChangedEventArgs e)
    {
        if (_isInitializing || !IsInitialized || _isUpdatingUi || sender is not TextBox box || box.Tag is not string field)
        {
            return;
        }

        if (!ThemeService.TryNormalizeHex(box.Text, out var hex))
        {
            box.BorderBrush = TryFindResource("IslandDangerBrush") as Brush ?? Brushes.IndianRed;
            return;
        }

        box.ClearValue(Border.BorderBrushProperty);
        ApplyCustomColorField(field, hex);
    }

    private void OnCustomSwatchClicked(object sender, RoutedEventArgs e)
    {
        if (_isInitializing || !IsInitialized || sender is not Button btn || btn.Tag is not string field)
        {
            return;
        }

        var currentHex = GetCustomColorField(field);
        var currentColor = ThemeService.ParseColorOrFallback(currentHex, Color.FromRgb(24, 24, 37));

        using var dialog = new System.Windows.Forms.ColorDialog
        {
            FullOpen = true,
            Color = System.Drawing.Color.FromArgb(currentColor.R, currentColor.G, currentColor.B)
        };

        if (dialog.ShowDialog() != System.Windows.Forms.DialogResult.OK)
        {
            return;
        }

        var picked = Color.FromRgb(dialog.Color.R, dialog.Color.G, dialog.Color.B);
        var hex = ThemeService.ToHex(picked);

        _isUpdatingUi = true;
        try
        {
            var box = GetCustomHexBox(field);
            if (box is not null)
            {
                box.Text = hex;
                box.ClearValue(Border.BorderBrushProperty);
            }
        }
        finally
        {
            _isUpdatingUi = false;
        }

        ApplyCustomColorField(field, hex);
    }

    private string GetCustomColorField(string field)
    {
        var c = _currentSettings.CustomColors ?? new CustomThemeColors();
        return field switch
        {
            "Background" => c.Background,
            "Surface" => c.Surface,
            "Border" => c.Border,
            "Accent" => c.Accent,
            "SecondaryAccent" => c.SecondaryAccent,
            "TextPrimary" => c.TextPrimary,
            _ => c.Background
        };
    }

    private TextBox? GetCustomHexBox(string field) => field switch
    {
        "Background" => CustomBgBox,
        "Surface" => CustomSurfaceBox,
        "Border" => CustomBorderBox,
        "Accent" => CustomAccentBox,
        "SecondaryAccent" => CustomSecondaryBox,
        "TextPrimary" => CustomTextBox,
        _ => null
    };

    private void ApplyCustomColorField(string field, string normalizedHex)
    {
        var current = _currentSettings.CustomColors ?? new CustomThemeColors();
        var updated = field switch
        {
            "Background" => current with { Background = normalizedHex },
            "Surface" => current with { Surface = normalizedHex },
            "Border" => current with { Border = normalizedHex },
            "Accent" => current with { Accent = normalizedHex },
            "SecondaryAccent" => current with { SecondaryAccent = normalizedHex },
            "TextPrimary" => current with { TextPrimary = normalizedHex },
            _ => current
        };

        if (updated == current)
        {
            return;
        }

        EmitUpdate(_currentSettings with
        {
            Theme = ThemeService.CustomThemeId,
            CustomColors = updated
        });
    }

    private void OnOpacitySliderValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_isInitializing || !IsInitialized || _isUpdatingUi || OpacityValueText is null || _currentSettings is null)
        {
            return;
        }

        var percent = (int)Math.Round(Math.Clamp(e.NewValue, 20, 100));
        OpacityValueText.Text = $"Opaklık: %{percent}";
        var nextOpacity = Math.Round(percent / 100.0, 2);

        if (Math.Abs(_currentSettings.BackgroundOpacity - nextOpacity) < 0.001)
        {
            return;
        }

        EmitUpdate(_currentSettings with { BackgroundOpacity = nextOpacity });
    }

    private void OnVisibilityChanged(object sender, RoutedEventArgs e)
    {
        if (_isInitializing || !IsInitialized || _isUpdatingUi || VisibleCheckBox is null || _currentSettings is null)
        {
            return;
        }

        EmitUpdate(_currentSettings with { IsVisible = VisibleCheckBox.IsChecked == true });
    }

    private void OnStartWithWindowsChanged(object sender, RoutedEventArgs e)
    {
        if (_isInitializing || !IsInitialized || _isUpdatingUi || StartWithWindowsCheckBox is null || _startupService is null)
        {
            return;
        }

        var desired = StartWithWindowsCheckBox.IsChecked == true;
        if (!_startupService.SetEnabled(desired))
        {
            _isUpdatingUi = true;
            try
            {
                StartWithWindowsCheckBox.IsChecked = _startupService.IsEnabled();
            }
            finally
            {
                _isUpdatingUi = false;
            }
        }
    }

    private void OnTuckOnMaximizedChanged(object sender, RoutedEventArgs e)
    {
        if (!_isInitializing && IsInitialized && !_isUpdatingUi)
        {
            EmitUpdate(_currentSettings with { TuckOnMaximized = TuckOnMaximizedCheckBox.IsChecked == true });
        }
    }

    private void OnGoogleCalendarToggled(object sender, RoutedEventArgs e)
    {
        if (!_isInitializing && IsInitialized && !_isUpdatingUi)
        {
            EmitUpdate(_currentSettings with { UseGoogleCalendar = GoogleCalendarCheckBox.IsChecked == true });
            RefreshCalendarUi();
        }
    }

    private void OnCompactPetChanged(object sender, RoutedEventArgs e)
    {
        if (_isInitializing || !IsInitialized || _isUpdatingUi || ShowPetInCompactCheckBox is null || _currentSettings is null)
        {
            return;
        }

        EmitUpdate(_currentSettings with { ShowPetInCompactIsland = ShowPetInCompactCheckBox.IsChecked == true });
    }

    private void OnNotificationSettingsChanged(object sender, RoutedEventArgs e)
    {
        if (_isInitializing || !IsInitialized || _isUpdatingUi)
        {
            return;
        }

        EmitUpdate(_currentSettings with
        {
            NotificationsEnabled = NotificationsCheckBox.IsChecked == true,
            NotificationSoundEnabled = NotificationSoundCheckBox.IsChecked == true
        });
    }

    private void OnNotificationSoundPreviewClicked(object sender, RoutedEventArgs e) => NotificationSound.Play();

    private void OnNotificationStateChanged(NotificationServiceState _) => RefreshNotificationStatus();

    private void RefreshNotificationStatus()
    {
        NotificationStatusText.Text = _notificationService.State switch
        {
            NotificationServiceState.Off when _currentSettings.NotificationsEnabled =>
                "Ada gizliyken bildirimleri Windows gösterir.",
            NotificationServiceState.Off => "Kapalı: bildirimleri Windows gösterir.",
            NotificationServiceState.Active => "Açık: Windows balonları kapalı, bildirimler yalnızca adada.",
            NotificationServiceState.ActiveWithWindowsBanners =>
                "Açık, ancak Windows balonları kapatılamadı; bildirimler iki yerde görünür.",
            var state => NotificationsViewModel.DescribeState(state)
        };
    }

    private void OnPetSpeciesRadioChecked(object sender, RoutedEventArgs e)
    {
        if (_isInitializing || !IsInitialized || _isUpdatingUi || _virtualPetService is null)
        {
            return;
        }

        var species = sender switch
        {
            _ when ReferenceEquals(sender, PetDogRadio) => PetSpecies.Dog,
            _ when ReferenceEquals(sender, PetDinoRadio) => PetSpecies.Dino,
            _ when ReferenceEquals(sender, PetGhostRadio) => PetSpecies.Ghost,
            _ when ReferenceEquals(sender, PetFoxRadio) => PetSpecies.Fox,
            _ when ReferenceEquals(sender, PetFrogRadio) => PetSpecies.Frog,
            _ => PetSpecies.Cat
        };

        _virtualPetService.ChangeSpecies(species);
    }

    private void EmitUpdate(AppSettings updated)
    {
        if (_isInitializing || _onSettingsChanged is null)
        {
            return;
        }

        _currentSettings = updated.Normalized();
        _onSettingsChanged(_currentSettings);
    }

    private void OnCloseClicked(object sender, RoutedEventArgs e)
    {
        Close();
    }

    private void OnWindowClosed(object? sender, EventArgs e)
    {
        _monitorService.MonitorsChanged -= OnMonitorsChanged;
        _calendarService.StateChanged -= OnCalendarStateChanged;
        _virtualPetService.StateChanged -= OnPetStateChanged;
        _notificationService.StateChanged -= OnNotificationStateChanged;
        Closed -= OnWindowClosed;
    }
}
