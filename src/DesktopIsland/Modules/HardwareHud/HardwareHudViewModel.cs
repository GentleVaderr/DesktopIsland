using System.Windows.Input;
using System.Windows.Threading;
using DesktopIsland.Core;
using DesktopIsland.Services;
using DesktopIsland.UI.Controls;

namespace DesktopIsland.Modules.HardwareHud;

public sealed class HardwareHudViewModel : ObservableObject, IDisposable
{
    public static readonly TimeSpan DefaultHudDisplayDuration = TimeSpan.FromMilliseconds(1800);

    private readonly AudioControlService? _audioControl;
    private readonly Action<Action> _dispatch;
    private readonly IDebounceTimer _hudTimer;
    private readonly TimeSpan _hudDuration;

    private int _volumePercent;
    private bool _isOutputMuted;
    private bool _hasOutputDevice;
    private bool _isMicMuted;
    private bool _hasMicDevice;
    private bool _updatingFromService;

    private bool _isTransientHudVisible;
    private HudNotificationKind _transientHudKind = HudNotificationKind.Volume;
    private int _transientHudVolume;
    private bool _transientHudMuted;
    private bool _disposed;

    public HardwareHudViewModel(
        AudioControlService audioControl,
        Dispatcher dispatcher)
        : this(
            audioControl,
            action =>
            {
                if (dispatcher.CheckAccess())
                {
                    action();
                }
                else
                {
                    dispatcher.BeginInvoke(action);
                }
            },
            () => new DispatcherDebounceTimer(dispatcher))
    {
    }

    public HardwareHudViewModel(
        AudioControlService? audioControl,
        Action<Action> dispatch,
        Func<IDebounceTimer> timerFactory,
        TimeSpan? hudDuration = null)
    {
        _audioControl = audioControl;
        _dispatch = dispatch;
        _hudTimer = timerFactory();
        _hudDuration = hudDuration ?? DefaultHudDisplayDuration;

        ToggleOutputMuteCommand = new RelayCommand(() => _audioControl?.ToggleOutputMute());
        ToggleMicMuteCommand = new RelayCommand(() => _audioControl?.ToggleMicMute());

        if (_audioControl is not null)
        {
            ApplyAudioState(_audioControl.CurrentState);
            _audioControl.StateChanged += OnServiceStateChanged;
            _audioControl.ExternalHudChanged += OnServiceExternalHudChanged;
        }
    }

    public ICommand ToggleOutputMuteCommand { get; }
    public ICommand ToggleMicMuteCommand { get; }

    public int VolumePercent
    {
        get => _volumePercent;
        set
        {
            var clamped = Math.Clamp(value, 0, 100);
            if (!SetProperty(ref _volumePercent, clamped))
            {
                return;
            }

            OnPropertyChanged(nameof(VolumeText));
            OnPropertyChanged(nameof(VolumeBlockBar));
            if (!_updatingFromService)
            {
                _audioControl?.SetMasterVolume(clamped);
            }
        }
    }

    public string VolumeText => IsOutputMuted ? "SESSİZ" : $"%{VolumePercent}";
    public string VolumeBlockBar => TuiFormatters.FormatBlockBar(IsOutputMuted ? 0 : VolumePercent, segments: 10);

    public bool IsOutputMuted
    {
        get => _isOutputMuted;
        private set
        {
            if (SetProperty(ref _isOutputMuted, value))
            {
                OnPropertyChanged(nameof(VolumeText));
                OnPropertyChanged(nameof(VolumeBlockBar));
                OnPropertyChanged(nameof(OutputToolTip));
            }
        }
    }

    public bool HasOutputDevice
    {
        get => _hasOutputDevice;
        private set
        {
            if (SetProperty(ref _hasOutputDevice, value))
            {
                OnPropertyChanged(nameof(OutputToolTip));
            }
        }
    }

    public string OutputToolTip => !HasOutputDevice
        ? "Ses: Kullanılamıyor"
        : (IsOutputMuted ? "Ses: Kapalı" : "Ses: Açık");

    public bool IsMicMuted
    {
        get => _isMicMuted;
        private set
        {
            if (SetProperty(ref _isMicMuted, value))
            {
                OnPropertyChanged(nameof(MicStatusText));
                OnPropertyChanged(nameof(MicToolTip));
            }
        }
    }

    public bool HasMicDevice
    {
        get => _hasMicDevice;
        private set
        {
            if (SetProperty(ref _hasMicDevice, value))
            {
                OnPropertyChanged(nameof(MicStatusText));
                OnPropertyChanged(nameof(MicToolTip));
            }
        }
    }

    public string MicStatusText => !HasMicDevice ? "Mikrofon Yok" : (IsMicMuted ? "Mikrofon Kapalı" : "Mikrofon Açık");
    public string MicToolTip => !HasMicDevice ? "Mikrofon: Kullanılamıyor" : (IsMicMuted ? "Mikrofon: Kapalı" : "Mikrofon: Açık");

    public bool IsTransientHudVisible
    {
        get => _isTransientHudVisible;
        private set
        {
            if (SetProperty(ref _isTransientHudVisible, value))
            {
                TransientHudVisibilityChanged?.Invoke(value);
            }
        }
    }

    public HudNotificationKind TransientHudKind
    {
        get => _transientHudKind;
        private set
        {
            if (SetProperty(ref _transientHudKind, value))
            {
                OnPropertyChanged(nameof(IsVolumeHud));
                OnPropertyChanged(nameof(IsMicHud));
                OnPropertyChanged(nameof(TransientHudLabel));
            }
        }
    }

    public bool IsVolumeHud => TransientHudKind == HudNotificationKind.Volume;
    public bool IsMicHud => TransientHudKind == HudNotificationKind.Microphone;

    public int TransientHudVolume
    {
        get => _transientHudVolume;
        private set
        {
            if (SetProperty(ref _transientHudVolume, value))
            {
                OnPropertyChanged(nameof(TransientHudLabel));
                OnPropertyChanged(nameof(TransientHudBlockBar));
            }
        }
    }

    public bool TransientHudMuted
    {
        get => _transientHudMuted;
        private set
        {
            if (SetProperty(ref _transientHudMuted, value))
            {
                OnPropertyChanged(nameof(TransientHudLabel));
                OnPropertyChanged(nameof(TransientHudBlockBar));
            }
        }
    }

    public string TransientHudBlockBar => TuiFormatters.FormatBlockBar(
        TransientHudMuted ? 0 : TransientHudVolume,
        segments: 10);

    public string TransientHudLabel => TransientHudKind == HudNotificationKind.Volume
        ? (TransientHudMuted ? "Ses: Kapalı" : $"%{TransientHudVolume}")
        : (TransientHudMuted ? "Mikrofon: Kapalı" : "Mikrofon: Açık");

    public event Action<bool>? TransientHudVisibilityChanged;

    public void TriggerExternalHud(ExternalHudEvent hudEvent)
    {
        if (_disposed)
        {
            return;
        }

        _dispatch(() =>
        {
            if (_disposed)
            {
                return;
            }

            TransientHudKind = hudEvent.Kind;
            TransientHudVolume = Math.Clamp(hudEvent.VolumePercent, 0, 100);
            TransientHudMuted = hudEvent.IsMuted;
            IsTransientHudVisible = true;

            _hudTimer.Start(_hudDuration, () =>
            {
                if (!_disposed)
                {
                    IsTransientHudVisible = false;
                }
            });
        });
    }

    private void OnServiceStateChanged(AudioControlState state)
    {
        if (_disposed)
        {
            return;
        }

        _dispatch(() =>
        {
            if (!_disposed)
            {
                ApplyAudioState(state);
            }
        });
    }

    private void OnServiceExternalHudChanged(ExternalHudEvent hudEvent)
    {
        TriggerExternalHud(hudEvent);
    }

    private void ApplyAudioState(AudioControlState state)
    {
        _updatingFromService = true;
        try
        {
            VolumePercent = state.VolumePercent;
            IsOutputMuted = state.IsOutputMuted;
            HasOutputDevice = state.HasOutputDevice;
            IsMicMuted = state.IsMicMuted;
            HasMicDevice = state.HasMicDevice;
        }
        finally
        {
            _updatingFromService = false;
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (_audioControl is not null)
        {
            _audioControl.StateChanged -= OnServiceStateChanged;
            _audioControl.ExternalHudChanged -= OnServiceExternalHudChanged;
        }

        _hudTimer.Dispose();
    }
}
