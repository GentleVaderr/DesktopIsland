using System.Windows.Input;
using System.Windows.Threading;
using DesktopIsland.Core;
using DesktopIsland.Modules;
using DesktopIsland.Modules.Calendar;
using DesktopIsland.Modules.Clipboard;
using DesktopIsland.Modules.HardwareHud;
using DesktopIsland.Modules.Media;
using DesktopIsland.Modules.Notes;
using DesktopIsland.Modules.Notifications;
using DesktopIsland.Modules.Pomodoro;
using DesktopIsland.Modules.VirtualPet;
using DesktopIsland.Services;

namespace DesktopIsland.UI;

public enum CompactPresentationMode
{
    Idle,
    Media,
    Pomodoro,
    TransientHud
}

/// <summary>
/// Shared ViewModel backing IslandWindow's compact presentation, module tab switcher,
/// and feature modules so IslandWindow.xaml.cs stays focused strictly on window physics.
/// </summary>
public sealed class IslandShellViewModel : ObservableObject, IDisposable
{
    private readonly AudioVisualizerService _visualizerService;
    private IslandModuleId _activeTab = IslandModuleId.MediaAudio;
    private CompactPresentationMode _compactMode = CompactPresentationMode.Idle;
    private bool _isPassiveMediaPeek;
    private bool _showPetInCompactIsland = true;
    private bool _anyWindowExpanded;
    private bool _anyWindowCompact;
    private bool _anyWindowUntuckedVisible;
    private bool _disposed;

    public IslandShellViewModel(
        MediaService mediaService,
        AudioVisualizerService visualizerService,
        AudioControlService audioControlService,
        ClipboardService clipboardService,
        FileShelfService fileShelfService,
        NotesService notesService,
        PomodoroService pomodoroService,
        GoogleCalendarService calendarService,
        LocalCalendarService localCalendarService,
        VirtualPetService virtualPetService,
        NotificationService notificationService,
        Dispatcher dispatcher)
    {
        _visualizerService = visualizerService;
        HardwareHud = new HardwareHudViewModel(audioControlService, dispatcher);
        Media = new MediaViewModel(mediaService, visualizerService, HardwareHud, dispatcher);
        Clipboard = new ClipboardViewModel(clipboardService, fileShelfService, dispatcher);
        Notes = new NotesViewModel(notesService, dispatcher);
        Pomodoro = new PomodoroViewModel(pomodoroService, dispatcher);
        Calendar = new CalendarViewModel(calendarService, localCalendarService, dispatcher);
        VirtualPet = new VirtualPetViewModel(virtualPetService, dispatcher);
        Notifications = new NotificationsViewModel(notificationService, () => new DispatcherDebounceTimer(dispatcher));

        Tabs = new[]
        {
            new IslandModuleTab(IslandModuleId.MediaAudio, "Medya", "M3,2 L11,6.5 L3,11 Z") { IsSelected = true },
            new IslandModuleTab(IslandModuleId.Clipboard, "Pano", "M4,2 L9,2 L9,3.5 L11,3.5 L11,12 L2,12 L2,3.5 L4,3.5 Z M4.5,1 L8.5,1 L8.5,3 L4.5,3 Z"),
            new IslandModuleTab(IslandModuleId.Notes, "Notlar", "M2,1.5 L10.5,1.5 L10.5,11.5 L2,11.5 Z M4,4.5 L8.5,4.5 M4,7 L8.5,7 M4,9.5 L7,9.5"),
            new IslandModuleTab(IslandModuleId.Pomodoro, "Pomodoro", "M6.5,2 A4.8,4.8 0 1 1 6.49,2 Z M6.5,4 L6.5,6.8 L8.8,8"),
            new IslandModuleTab(IslandModuleId.Calendar, "Takvim", "M2,3 L11,3 L11,11.5 L2,11.5 Z M2,5.5 L11,5.5 M4.5,1.5 L4.5,3.5 M8.5,1.5 L8.5,3.5"),
            new IslandModuleTab(IslandModuleId.VirtualPet, "Evcil Hayvan", "M4.2,9.8 C3.6,8.2 4.9,7.0 6.5,7.0 C8.1,7.0 9.4,8.2 8.8,9.8 C8.4,10.9 7.5,11.2 6.5,11.0 C5.5,11.2 4.6,10.9 4.2,9.8 Z M2.4,4.7 A1.0,1.2 0 1 1 2.39,4.7 Z M5.0,2.6 A1.0,1.2 0 1 1 4.99,2.6 Z M8.0,2.6 A1.0,1.2 0 1 1 7.99,2.6 Z M10.6,4.7 A1.0,1.2 0 1 1 10.59,4.7 Z"),
            new IslandModuleTab(IslandModuleId.Notifications, "Bildirimler", "M2,9.5 L3.3,8 L3.3,5.2 A3.2,3.2 0 0 1 9.7,5.2 L9.7,8 L11,9.5 Z M5.2,11.5 L7.8,11.5")
        };

        SelectTabCommand = new RelayCommand<IslandModuleId>(SelectTab);

        Media.PlaybackStateChanged += OnCompactDependencyChanged;
        Media.PropertyChanged += OnMediaPropertyChanged;
        Media.TrackChanged += OnMediaTrackChanged;
        HardwareHud.TransientHudVisibilityChanged += OnCompactDependencyChanged;
        Pomodoro.RunningStateChanged += OnPomodoroRunningChanged;
        Pomodoro.PhaseCompleted += OnPomodoroPhaseCompleted;
        RecalculateCompactMode();
    }

    public HardwareHudViewModel HardwareHud { get; }
    public MediaViewModel Media { get; }
    public ClipboardViewModel Clipboard { get; }
    public NotesViewModel Notes { get; }
    public PomodoroViewModel Pomodoro { get; }
    public CalendarViewModel Calendar { get; }
    public VirtualPetViewModel VirtualPet { get; }
    public NotificationsViewModel Notifications { get; }
    public IReadOnlyList<IslandModuleTab> Tabs { get; }
    public ICommand SelectTabCommand { get; }

    public IslandModuleId ActiveTab
    {
        get => _activeTab;
        private set
        {
            if (SetProperty(ref _activeTab, value))
            {
                OnPropertyChanged(nameof(IsMediaTabActive));
                OnPropertyChanged(nameof(IsClipboardTabActive));
                OnPropertyChanged(nameof(IsNotesTabActive));
                OnPropertyChanged(nameof(IsPomodoroTabActive));
                OnPropertyChanged(nameof(IsCalendarTabActive));
                OnPropertyChanged(nameof(IsVirtualPetTabActive));
                OnPropertyChanged(nameof(IsNotificationsTabActive));
                OnPropertyChanged(nameof(ActiveModuleHeader));
                SyncPetActivity();
                ActiveTabChanged?.Invoke(value);
            }
        }
    }

    public bool IsMediaTabActive => ActiveTab == IslandModuleId.MediaAudio;
    public bool IsClipboardTabActive => ActiveTab == IslandModuleId.Clipboard;
    public bool IsNotesTabActive => ActiveTab == IslandModuleId.Notes;
    public bool IsPomodoroTabActive => ActiveTab == IslandModuleId.Pomodoro;
    public bool IsCalendarTabActive => ActiveTab == IslandModuleId.Calendar;
    public bool IsVirtualPetTabActive => ActiveTab == IslandModuleId.VirtualPet;
    public bool IsNotificationsTabActive => ActiveTab == IslandModuleId.Notifications;

    public string ActiveModuleHeader => ActiveTab switch
    {
        IslandModuleId.MediaAudio => "[ MEDYA ]",
        IslandModuleId.Clipboard => "[ PANO ]",
        IslandModuleId.Notes => "[ NOTLAR ]",
        IslandModuleId.Pomodoro => "[ POMODORO ]",
        IslandModuleId.Calendar => "[ TAKVİM ]",
        IslandModuleId.VirtualPet => "[ EVCİL HAYVAN ]",
        IslandModuleId.Notifications => "[ BİLDİRİMLER ]",
        _ => "[ MEDYA ]"
    };

    public CompactPresentationMode CompactMode
    {
        get => _compactMode;
        private set
        {
            if (SetProperty(ref _compactMode, value))
            {
                OnPropertyChanged(nameof(IsCompactIdle));
                OnPropertyChanged(nameof(ShowCompactIdlePet));
                OnPropertyChanged(nameof(ShowCompactIdleDefault));
                OnPropertyChanged(nameof(IsCompactMedia));
                OnPropertyChanged(nameof(IsCompactPomodoro));
                OnPropertyChanged(nameof(IsCompactHud));
                SyncPetActivity();
                CompactModeChanged?.Invoke(value);
            }
        }
    }

    public bool ShowPetInCompactIsland
    {
        get => _showPetInCompactIsland;
        private set
        {
            if (SetProperty(ref _showPetInCompactIsland, value))
            {
                OnPropertyChanged(nameof(ShowCompactIdlePet));
                OnPropertyChanged(nameof(ShowCompactIdleDefault));
                SyncPetActivity();
            }
        }
    }

    public bool IsCompactIdle => CompactMode == CompactPresentationMode.Idle;
    public bool ShowCompactIdlePet => IsCompactIdle && ShowPetInCompactIsland;
    public bool ShowCompactIdleDefault => IsCompactIdle && !ShowPetInCompactIsland;
    public bool IsCompactMedia => CompactMode == CompactPresentationMode.Media;
    public bool IsCompactPomodoro => CompactMode == CompactPresentationMode.Pomodoro;
    public bool IsCompactHud => CompactMode == CompactPresentationMode.TransientHud;

    public event Action<CompactPresentationMode>? CompactModeChanged;
    public event Action<string>? CompactMediaTitleChanged;
    public event Action<MediaSnapshot>? MediaTrackChanged;
    public event Action<bool>? PomodoroCompactBadgeChanged;
    public event Action<PomodoroPhase>? PomodoroCompleted;
    public event Action<IslandModuleId>? ActiveTabChanged;

    public void SetPassiveMediaPeek(bool active)
    {
        if (_isPassiveMediaPeek == active)
        {
            return;
        }

        _isPassiveMediaPeek = active;
        RecalculateCompactMode();
    }

    public void SelectTab(IslandModuleId tabId)
    {
        ActiveTab = tabId;
        foreach (var tab in Tabs)
        {
            tab.IsSelected = tab.Id == tabId;
        }
    }

    /// <summary>Brings the file shelf (inside the clipboard tab) to the front. Safe to call on every DragOver.</summary>
    public void OpenShelf()
    {
        if (ActiveTab != IslandModuleId.Clipboard)
        {
            SelectTab(IslandModuleId.Clipboard);
        }

        Clipboard.ShowShelf();
    }

    public void SetShowPetInCompactIsland(bool enabled)
    {
        ShowPetInCompactIsland = enabled;
    }

    public void UpdateWindowActivity(bool anyExpanded, bool anyCompact, bool anyUntuckedVisible)
    {
        _anyWindowExpanded = anyExpanded;
        _anyWindowCompact = anyCompact;
        _anyWindowUntuckedVisible = anyUntuckedVisible;
        _visualizerService.SetSuspended(!anyUntuckedVisible);
        SyncPetActivity();
    }

    public void FlushPendingState()
    {
        Notes.FlushPendingSave();
        VirtualPet.FlushPendingState();
    }

    private void SyncPetActivity()
    {
        var stageActive = _anyWindowExpanded && IsVirtualPetTabActive;
        var compactActive = _anyWindowCompact && ShowCompactIdlePet;
        VirtualPet.UpdateActivity(stageActive, compactActive, _anyWindowUntuckedVisible);
    }

    private void OnCompactDependencyChanged(bool _)
    {
        RecalculateCompactMode();
    }

    private void OnPomodoroRunningChanged(bool isRunning)
    {
        RecalculateCompactMode();
        PomodoroCompactBadgeChanged?.Invoke(isRunning);
    }

    private void OnPomodoroPhaseCompleted(PomodoroPhase phase)
    {
        PomodoroCompleted?.Invoke(phase);
    }

    private void OnMediaPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MediaViewModel.Title))
        {
            CompactMediaTitleChanged?.Invoke(Media.Title);
        }
    }

    private void OnMediaTrackChanged(MediaSnapshot snapshot)
    {
        MediaTrackChanged?.Invoke(snapshot);
    }

    private void RecalculateCompactMode()
    {
        if (_isPassiveMediaPeek && Media.HasSession)
        {
            CompactMode = CompactPresentationMode.Media;
        }
        else if (HardwareHud.IsTransientHudVisible)
        {
            CompactMode = CompactPresentationMode.TransientHud;
        }
        else if (Media.ShowCompactMedia)
        {
            CompactMode = CompactPresentationMode.Media;
        }
        else if (Pomodoro.IsRunning)
        {
            CompactMode = CompactPresentationMode.Pomodoro;
        }
        else
        {
            CompactMode = CompactPresentationMode.Idle;
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Media.PlaybackStateChanged -= OnCompactDependencyChanged;
        Media.PropertyChanged -= OnMediaPropertyChanged;
        Media.TrackChanged -= OnMediaTrackChanged;
        HardwareHud.TransientHudVisibilityChanged -= OnCompactDependencyChanged;
        Pomodoro.RunningStateChanged -= OnPomodoroRunningChanged;
        Pomodoro.PhaseCompleted -= OnPomodoroPhaseCompleted;
        Notifications.Dispose();
        Notes.Dispose();
        Pomodoro.Dispose();
        Calendar.Dispose();
        VirtualPet.Dispose();
        Media.Dispose();
        HardwareHud.Dispose();
        Clipboard.Dispose();
    }
}
