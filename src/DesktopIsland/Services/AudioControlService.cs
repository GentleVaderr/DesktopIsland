using System.Diagnostics;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;

namespace DesktopIsland.Services;

public enum HudNotificationKind
{
    Volume,
    Microphone
}

public sealed record AudioControlState(
    int VolumePercent,
    bool IsOutputMuted,
    bool HasOutputDevice,
    bool IsMicMuted,
    bool HasMicDevice);

public sealed record ExternalHudEvent(
    HudNotificationKind Kind,
    int VolumePercent,
    bool IsMuted);

/// <summary>
/// Manages system master output volume/mute and default microphone mute via NAudio CoreAudioApi.
/// Distinguishes external changes (hardware/keyboard keys) from in-island UI edits.
/// </summary>
public sealed class AudioControlService : IDisposable
{
    private const long LocalEditSuppressionMs = 220;
    private const int DeviceRebindDebounceMs = 150;

    private readonly object _sync = new();
    private readonly Guid _selfContextGuid = Guid.NewGuid();
    private readonly DeviceNotificationClient _deviceClient;
    private readonly Timer _rebindDebounceTimer;

    private MMDeviceEnumerator? _enumerator;
    private MMDevice? _outputDevice;
    private MMDevice? _micDevice;
    private long _lastLocalOutputWriteTick;
    private long _lastLocalMicWriteTick;
    private AudioControlState _state = new(0, false, false, false, false);
    private bool _disposed;

    public AudioControlState CurrentState
    {
        get
        {
            lock (_sync)
            {
                return _state;
            }
        }
    }

    public event Action<AudioControlState>? StateChanged;
    public event Action<ExternalHudEvent>? ExternalHudChanged;

    public AudioControlService()
    {
        _deviceClient = new DeviceNotificationClient(this);
        _rebindDebounceTimer = new Timer(OnRebindDebounceElapsed, null, Timeout.Infinite, Timeout.Infinite);
    }

    public void Start()
    {
        lock (_sync)
        {
            if (_disposed || _enumerator is not null)
            {
                return;
            }

            try
            {
                _enumerator = new MMDeviceEnumerator();
                _enumerator.RegisterEndpointNotificationCallback(_deviceClient);
                RebindDevicesLocked();
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[AudioControlService] CoreAudio init failed: {ex.Message}");
            }
        }

        StateChanged?.Invoke(CurrentState);
    }

    public void SetMasterVolume(int percent)
    {
        var clamped = Math.Clamp(percent, 0, 100);
        AudioControlState updated;

        lock (_sync)
        {
            if (_disposed || _outputDevice is null)
            {
                return;
            }

            try
            {
                _lastLocalOutputWriteTick = Environment.TickCount64;
                _outputDevice.AudioEndpointVolume.MasterVolumeLevelScalar = clamped / 100f;
                if (clamped > 0 && _outputDevice.AudioEndpointVolume.Mute)
                {
                    _outputDevice.AudioEndpointVolume.Mute = false;
                }

                updated = ReadStateLocked();
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[AudioControlService] SetMasterVolume failed: {ex.Message}");
                return;
            }
        }

        StateChanged?.Invoke(updated);
    }

    public void ToggleOutputMute()
    {
        AudioControlState updated;

        lock (_sync)
        {
            if (_disposed || _outputDevice is null)
            {
                return;
            }

            try
            {
                _lastLocalOutputWriteTick = Environment.TickCount64;
                _outputDevice.AudioEndpointVolume.Mute = !_outputDevice.AudioEndpointVolume.Mute;
                updated = ReadStateLocked();
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[AudioControlService] ToggleOutputMute failed: {ex.Message}");
                return;
            }
        }

        StateChanged?.Invoke(updated);
    }

    public void ToggleMicMute()
    {
        AudioControlState updated;

        lock (_sync)
        {
            if (_disposed || _micDevice is null)
            {
                return;
            }

            try
            {
                _lastLocalMicWriteTick = Environment.TickCount64;
                _micDevice.AudioEndpointVolume.Mute = !_micDevice.AudioEndpointVolume.Mute;
                updated = ReadStateLocked();
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[AudioControlService] ToggleMicMute failed: {ex.Message}");
                return;
            }
        }

        StateChanged?.Invoke(updated);
    }

    private void RebindDevicesLocked()
    {
        DetachDevice(ref _outputDevice, OnOutputVolumeNotification);
        DetachDevice(ref _micDevice, OnMicVolumeNotification);

        if (_enumerator is null)
        {
            _state = new(0, false, false, false, false);
            return;
        }

        _outputDevice = TryGetDefaultDevice(_enumerator, DataFlow.Render, Role.Multimedia)
            ?? TryGetDefaultDevice(_enumerator, DataFlow.Render, Role.Console);
        if (_outputDevice is not null)
        {
            _outputDevice.AudioEndpointVolume.NotificationGuid = _selfContextGuid;
            _outputDevice.AudioEndpointVolume.OnVolumeNotification += OnOutputVolumeNotification;
        }

        _micDevice = TryGetDefaultDevice(_enumerator, DataFlow.Capture, Role.Communications)
            ?? TryGetDefaultDevice(_enumerator, DataFlow.Capture, Role.Multimedia)
            ?? TryGetDefaultDevice(_enumerator, DataFlow.Capture, Role.Console);
        if (_micDevice is not null)
        {
            _micDevice.AudioEndpointVolume.NotificationGuid = _selfContextGuid;
            _micDevice.AudioEndpointVolume.OnVolumeNotification += OnMicVolumeNotification;
        }

        ReadStateLocked();
    }

    private static MMDevice? TryGetDefaultDevice(MMDeviceEnumerator enumerator, DataFlow flow, Role role)
    {
        try
        {
            return enumerator.GetDefaultAudioEndpoint(flow, role);
        }
        catch
        {
            return null;
        }
    }

    private static void DetachDevice(ref MMDevice? device, AudioEndpointVolumeNotificationDelegate handler)
    {
        if (device is null)
        {
            return;
        }

        try
        {
            device.AudioEndpointVolume.OnVolumeNotification -= handler;
        }
        catch
        {
            // Ignore detach error on removed device.
        }

        try
        {
            device.Dispose();
        }
        catch
        {
            // Ignore dispose error.
        }

        device = null;
    }

    private AudioControlState ReadStateLocked()
    {
        var hasOut = _outputDevice is not null;
        var outVol = 0;
        var outMute = false;
        if (_outputDevice is not null)
        {
            try
            {
                outVol = (int)Math.Round(_outputDevice.AudioEndpointVolume.MasterVolumeLevelScalar * 100f);
                outMute = _outputDevice.AudioEndpointVolume.Mute;
            }
            catch
            {
                hasOut = false;
            }
        }

        var hasMic = _micDevice is not null;
        var micMute = false;
        if (_micDevice is not null)
        {
            try
            {
                micMute = _micDevice.AudioEndpointVolume.Mute;
            }
            catch
            {
                hasMic = false;
            }
        }

        _state = new AudioControlState(outVol, outMute, hasOut, micMute, hasMic);
        return _state;
    }

    private void OnOutputVolumeNotification(AudioVolumeNotificationData data)
    {
        if (_disposed)
        {
            return;
        }

        AudioControlState updated;
        bool isExternal;

        lock (_sync)
        {
            if (_disposed)
            {
                return;
            }

            var volPercent = (int)Math.Round(data.MasterVolume * 100f);
            _state = _state with
            {
                VolumePercent = Math.Clamp(volPercent, 0, 100),
                IsOutputMuted = data.Muted,
                HasOutputDevice = true
            };
            updated = _state;

            var isSelfGuid = data.EventContext == _selfContextGuid;
            var withinLocalWindow = (Environment.TickCount64 - _lastLocalOutputWriteTick) <= LocalEditSuppressionMs;
            isExternal = !isSelfGuid && !withinLocalWindow;
        }

        StateChanged?.Invoke(updated);
        if (isExternal)
        {
            ExternalHudChanged?.Invoke(new ExternalHudEvent(HudNotificationKind.Volume, updated.VolumePercent, updated.IsOutputMuted));
        }
    }

    private void OnMicVolumeNotification(AudioVolumeNotificationData data)
    {
        if (_disposed)
        {
            return;
        }

        AudioControlState updated;
        bool isExternal;
        bool muteChanged;

        lock (_sync)
        {
            if (_disposed)
            {
                return;
            }

            muteChanged = _state.IsMicMuted != data.Muted;
            _state = _state with
            {
                IsMicMuted = data.Muted,
                HasMicDevice = true
            };
            updated = _state;

            var isSelfGuid = data.EventContext == _selfContextGuid;
            var withinLocalWindow = (Environment.TickCount64 - _lastLocalMicWriteTick) <= LocalEditSuppressionMs;
            isExternal = muteChanged && !isSelfGuid && !withinLocalWindow;
        }

        StateChanged?.Invoke(updated);
        if (isExternal)
        {
            ExternalHudChanged?.Invoke(new ExternalHudEvent(HudNotificationKind.Microphone, updated.VolumePercent, updated.IsMicMuted));
        }
    }

    private void ScheduleDeviceRebind()
    {
        lock (_sync)
        {
            if (_disposed)
            {
                return;
            }

            try
            {
                _rebindDebounceTimer.Change(DeviceRebindDebounceMs, Timeout.Infinite);
            }
            catch (ObjectDisposedException)
            {
                // Service already disposed.
            }
        }
    }

    private void OnRebindDebounceElapsed(object? _)
    {
        AudioControlState updated;
        lock (_sync)
        {
            if (_disposed)
            {
                return;
            }

            RebindDevicesLocked();
            updated = _state;
        }

        StateChanged?.Invoke(updated);
    }

    public void Dispose()
    {
        lock (_sync)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            try
            {
                _rebindDebounceTimer.Change(Timeout.Infinite, Timeout.Infinite);
            }
            catch (ObjectDisposedException)
            {
                // Already disposed.
            }

            _rebindDebounceTimer.Dispose();
            DetachDevice(ref _outputDevice, OnOutputVolumeNotification);
            DetachDevice(ref _micDevice, OnMicVolumeNotification);

            if (_enumerator is not null)
            {
                try
                {
                    _enumerator.UnregisterEndpointNotificationCallback(_deviceClient);
                    _enumerator.Dispose();
                }
                catch
                {
                    // Ignore shutdown errors.
                }

                _enumerator = null;
            }
        }
    }

    private sealed class DeviceNotificationClient : IMMNotificationClient
    {
        private readonly AudioControlService _owner;

        public DeviceNotificationClient(AudioControlService owner) => _owner = owner;

        public void OnDefaultDeviceChanged(DataFlow flow, Role role, string defaultDeviceId)
        {
            if (flow == DataFlow.Render && (role == Role.Multimedia || role == Role.Console))
            {
                _owner.ScheduleDeviceRebind();
            }
            else if (flow == DataFlow.Capture
                && (role == Role.Communications || role == Role.Multimedia || role == Role.Console))
            {
                _owner.ScheduleDeviceRebind();
            }
        }

        public void OnDeviceAdded(string pwstrDeviceId) { }
        public void OnDeviceRemoved(string deviceId) { }
        public void OnDeviceStateChanged(string deviceId, DeviceState newState) => _owner.ScheduleDeviceRebind();
        public void OnPropertyValueChanged(string pwstrDeviceId, PropertyKey key) { }
    }
}
