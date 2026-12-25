using System.Windows.Input;
using System.Windows.Threading;
using DesktopIsland.Core;
using DesktopIsland.Modules;
using DesktopIsland.Modules.Clipboard;
using DesktopIsland.Modules.HardwareHud;
using DesktopIsland.Modules.Media;
using DesktopIsland.Services;

namespace DesktopIsland.UI;

public enum CompactPresentationMode
{
    Idle,
    Media,
    TransientHud
}

/// <summary>
/// Shared ViewModel backing IslandWindow's compact presentation, module tab switcher,
/// and feature modules so IslandWindow.xaml.cs stays focused strictly on window physics.
/// </summary>
public sealed class IslandShellViewModel : ObservableObject, IDisposable
{
    private IslandModuleId _activeTab = IslandModuleId.MediaAudio;
    private CompactPresentationMode _compactMode = CompactPresentationMode.Idle;
    private bool _isPassiveMediaPeek;
    private bool _disposed;

    public IslandShellViewModel(
        MediaService mediaService,
        AudioVisualizerService visualizerService,
        AudioControlService audioControlService,
        ClipboardService clipboardService,
        Dispatcher dispatcher)
    {
        HardwareHud = new HardwareHudViewModel(audioControlService, dispatcher);
        Media = new MediaViewModel(mediaService, visualizerService, HardwareHud, dispatcher);
        Clipboard = new ClipboardViewModel(clipboardService, dispatcher);

        Tabs = new[]
        {
            new IslandModuleTab(IslandModuleId.MediaAudio, "Media & Audio") { IsSelected = true },
            new IslandModuleTab(IslandModuleId.Clipboard, "Clipboard")
        };

        SelectTabCommand = new RelayCommand<IslandModuleId>(SelectTab);

        Media.PlaybackStateChanged += OnCompactDependencyChanged;
        Media.PropertyChanged += OnMediaPropertyChanged;
        Media.TrackChanged += OnMediaTrackChanged;
        HardwareHud.TransientHudVisibilityChanged += OnCompactDependencyChanged;
        RecalculateCompactMode();
    }

    public HardwareHudViewModel HardwareHud { get; }
    public MediaViewModel Media { get; }
    public ClipboardViewModel Clipboard { get; }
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
            }
        }
    }

    public bool IsMediaTabActive => ActiveTab == IslandModuleId.MediaAudio;
    public bool IsClipboardTabActive => ActiveTab == IslandModuleId.Clipboard;

    public CompactPresentationMode CompactMode
    {
        get => _compactMode;
        private set
        {
            if (SetProperty(ref _compactMode, value))
            {
                OnPropertyChanged(nameof(IsCompactIdle));
                OnPropertyChanged(nameof(IsCompactMedia));
                OnPropertyChanged(nameof(IsCompactHud));
                CompactModeChanged?.Invoke(value);
            }
        }
    }

    public bool IsCompactIdle => CompactMode == CompactPresentationMode.Idle;
    public bool IsCompactMedia => CompactMode == CompactPresentationMode.Media;
    public bool IsCompactHud => CompactMode == CompactPresentationMode.TransientHud;

    public event Action<CompactPresentationMode>? CompactModeChanged;
    public event Action<string>? CompactMediaTitleChanged;
    public event Action<MediaSnapshot>? MediaTrackChanged;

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

    private void OnCompactDependencyChanged(bool _)
    {
        RecalculateCompactMode();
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
        Media.Dispose();
        HardwareHud.Dispose();
        Clipboard.Dispose();
    }
}
