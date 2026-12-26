using System.Diagnostics;
using System.Windows.Threading;
using DesktopIsland.Core;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;
using NAudio.Wave;

namespace DesktopIsland.Services;

/// <summary>
/// Captures system audio via WASAPI Loopback and publishes 12 FFT bands capped at 30 FPS.
/// Automatically rebinds on default render device changes (e.g. plugging/unplugging headphones)
/// and suspends capture/timers when media is paused or silent for >2s to keep idle CPU < 1%.
/// </summary>
public sealed class AudioVisualizerService : IDisposable
{
    private static readonly TimeSpan FrameInterval = TimeSpan.FromMilliseconds(33); // ~30 FPS cap
    private static readonly TimeSpan DeviceRebindDebounce = TimeSpan.FromMilliseconds(150);
    private static readonly TimeSpan UnexpectedStopRetryDelay = TimeSpan.FromMilliseconds(250);
    private const int MaxConsecutiveStopRetries = 2;

    private readonly MediaService _mediaService;
    private readonly Dispatcher _dispatcher;
    private readonly AudioSpectrumProcessor _processor = new();
    private readonly DispatcherTimer _publishTimer;
    private readonly DispatcherDebounceTimer _rebindTimer;
    private readonly RenderDeviceNotificationClient _deviceClient;
    private readonly double[] _frameBands = new double[AudioSpectrumProcessor.BandCount];
    private readonly double[] _zeroBands = new double[AudioSpectrumProcessor.BandCount];
    private readonly object _captureLock = new();

    private MMDeviceEnumerator? _enumerator;
    private WasapiLoopbackCapture? _capture;
    private float[] _monoScratch = Array.Empty<float>();
    private bool _shouldBeCapturing;
    private bool _isExternallySuspended;
    private bool _isCapturing;
    private int _consecutiveStopRetries;
    private bool _disposed;

    public bool IsCapturing => _isCapturing;
    public bool IsSuspended => _isExternallySuspended;

    public event Action<IReadOnlyList<double>>? BandsUpdated;

    public AudioVisualizerService(MediaService mediaService, Dispatcher dispatcher)
    {
        _mediaService = mediaService;
        _dispatcher = dispatcher;

        _publishTimer = new DispatcherTimer(DispatcherPriority.Background, _dispatcher)
        {
            Interval = FrameInterval
        };
        _publishTimer.Tick += OnPublishTick;

        _rebindTimer = new DispatcherDebounceTimer(_dispatcher);
        _deviceClient = new RenderDeviceNotificationClient(this);

        _mediaService.StateChanged += OnMediaStateChanged;
    }

    public void Start()
    {
        if (_disposed)
        {
            return;
        }

        RegisterDeviceNotifications();
        OnMediaStateChanged(_mediaService.Current);
    }

    private void RegisterDeviceNotifications()
    {
        lock (_captureLock)
        {
            if (_disposed || _enumerator is not null)
            {
                return;
            }

            try
            {
                _enumerator = new MMDeviceEnumerator();
                _enumerator.RegisterEndpointNotificationCallback(_deviceClient);
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[AudioVisualizerService] Endpoint notification registration failed: {ex.Message}");
                _enumerator = null;
            }
        }
    }

    public void SetSuspended(bool suspended)
    {
        if (_disposed)
        {
            return;
        }

        if (!_dispatcher.CheckAccess())
        {
            _dispatcher.BeginInvoke(() => SetSuspended(suspended));
            return;
        }

        if (_isExternallySuspended == suspended)
        {
            return;
        }

        _isExternallySuspended = suspended;
        if (suspended)
        {
            _rebindTimer.Stop();
            SuspendCapture(emitZeros: true);
        }
        else if (_shouldBeCapturing)
        {
            _consecutiveStopRetries = 0;
            StartCapture();
        }
    }

    private void OnMediaStateChanged(MediaSnapshot snapshot)
    {
        if (_disposed)
        {
            return;
        }

        if (!_dispatcher.CheckAccess())
        {
            _dispatcher.BeginInvoke(() => OnMediaStateChanged(snapshot));
            return;
        }

        _shouldBeCapturing = snapshot.IsPlaying;

        if (_shouldBeCapturing && !_isExternallySuspended)
        {
            _consecutiveStopRetries = 0;
            StartCapture();
        }
        else
        {
            _rebindTimer.Stop();
            SuspendCapture();
        }
    }

    private void OnDefaultRenderDeviceChanged()
    {
        if (_disposed)
        {
            return;
        }

        _dispatcher.BeginInvoke(() =>
        {
            if (_disposed)
            {
                return;
            }

            _consecutiveStopRetries = 0;
            ScheduleDeviceRebind(DeviceRebindDebounce);
        });
    }

    private void ScheduleDeviceRebind(TimeSpan delay)
    {
        if (_disposed)
        {
            return;
        }

        _rebindTimer.Start(delay, PerformDeviceRebind);
    }

    private void PerformDeviceRebind()
    {
        if (_disposed)
        {
            return;
        }

        // Always tear down capture bound to the old render endpoint.
        SuspendCapture(emitZeros: !_shouldBeCapturing || _isExternallySuspended);

        if (_shouldBeCapturing && !_isExternallySuspended)
        {
            StartCapture();
        }
    }

    private void StartCapture()
    {
        if (_disposed || _isCapturing || _isExternallySuspended)
        {
            return;
        }

        lock (_captureLock)
        {
            if (_disposed || _isCapturing)
            {
                return;
            }

            WasapiLoopbackCapture? capture = null;
            try
            {
                capture = new WasapiLoopbackCapture();
                _processor.Reset(capture.WaveFormat.SampleRate);
                capture.DataAvailable += OnDataAvailable;
                capture.RecordingStopped += OnRecordingStopped;
                capture.StartRecording();

                _capture = capture;
                _isCapturing = true;
                _consecutiveStopRetries = 0;
            }
            catch (Exception ex)
            {
                // Exclusive-mode games or missing endpoints can block loopback; degrade gracefully.
                Debug.WriteLine($"[AudioVisualizerService] Loopback capture unavailable: {ex.Message}");
                if (capture is not null)
                {
                    capture.DataAvailable -= OnDataAvailable;
                    capture.RecordingStopped -= OnRecordingStopped;
                    try
                    {
                        capture.Dispose();
                    }
                    catch
                    {
                        // Ignore cleanup errors.
                    }
                }

                _isCapturing = false;
                return;
            }
        }

        _publishTimer.Start();
    }

    private void SuspendCapture(bool emitZeros = true)
    {
        _publishTimer.Stop();

        WasapiLoopbackCapture? toDispose;
        lock (_captureLock)
        {
            _isCapturing = false;
            toDispose = _capture;
            _capture = null;
        }

        DisposeCaptureInstance(toDispose);

        if (emitZeros)
        {
            BandsUpdated?.Invoke(_zeroBands);
        }
    }

    private void DisposeCaptureInstance(WasapiLoopbackCapture? capture)
    {
        if (capture is null)
        {
            return;
        }

        try
        {
            capture.DataAvailable -= OnDataAvailable;
            capture.RecordingStopped -= OnRecordingStopped;
            capture.StopRecording();
        }
        catch
        {
            // Ignore stop errors if audio endpoint vanished.
        }
        finally
        {
            try
            {
                capture.Dispose();
            }
            catch
            {
                // Ignore dispose errors.
            }
        }
    }

    private void OnDataAvailable(object? sender, WaveInEventArgs e)
    {
        if (_disposed || e.BytesRecorded <= 0 || sender is not WasapiLoopbackCapture capture)
        {
            return;
        }

        var format = capture.WaveFormat;
        var channels = Math.Max(1, format.Channels);

        if (format.Encoding == WaveFormatEncoding.IeeeFloat && format.BitsPerSample == 32)
        {
            var totalSamples = e.BytesRecorded / 4;
            var frameCount = totalSamples / channels;
            if (frameCount <= 0)
            {
                return;
            }

            EnsureMonoScratch(frameCount);
            for (var frame = 0; frame < frameCount; frame++)
            {
                float sum = 0;
                var baseByte = frame * channels * 4;
                for (var ch = 0; ch < channels; ch++)
                {
                    sum += BitConverter.ToSingle(e.Buffer, baseByte + (ch * 4));
                }

                _monoScratch[frame] = sum / channels;
            }

            _processor.ProcessMonoSamples(_monoScratch.AsSpan(0, frameCount), format.SampleRate);
        }
        else if (format.Encoding == WaveFormatEncoding.Pcm && format.BitsPerSample == 16)
        {
            var totalSamples = e.BytesRecorded / 2;
            var frameCount = totalSamples / channels;
            if (frameCount <= 0)
            {
                return;
            }

            EnsureMonoScratch(frameCount);
            for (var frame = 0; frame < frameCount; frame++)
            {
                float sum = 0;
                var baseByte = frame * channels * 2;
                for (var ch = 0; ch < channels; ch++)
                {
                    sum += BitConverter.ToInt16(e.Buffer, baseByte + (ch * 2)) / 32768f;
                }

                _monoScratch[frame] = sum / channels;
            }

            _processor.ProcessMonoSamples(_monoScratch.AsSpan(0, frameCount), format.SampleRate);
        }
    }

    private void EnsureMonoScratch(int required)
    {
        if (_monoScratch.Length < required)
        {
            _monoScratch = new float[required];
        }
    }

    private void OnRecordingStopped(object? sender, StoppedEventArgs e)
    {
        if (_disposed)
        {
            return;
        }

        if (e.Exception is not null)
        {
            Debug.WriteLine($"[AudioVisualizerService] Loopback stopped unexpectedly: {e.Exception.Message}");
        }

        _dispatcher.BeginInvoke(() =>
        {
            if (_disposed || !ReferenceEquals(sender, _capture))
            {
                return;
            }

            SuspendCapture();

            // Recover gracefully when an audio endpoint disappears while media is still playing.
            if (_shouldBeCapturing && _consecutiveStopRetries < MaxConsecutiveStopRetries)
            {
                _consecutiveStopRetries++;
                ScheduleDeviceRebind(UnexpectedStopRetryDelay);
            }
        });
    }

    private void OnPublishTick(object? sender, EventArgs e)
    {
        if (_disposed || !_isCapturing)
        {
            _publishTimer.Stop();
            return;
        }

        if (_processor.IsSilenceTimeoutElapsed())
        {
            SuspendCapture();
            return;
        }

        _processor.CopyBands(_frameBands);
        BandsUpdated?.Invoke(_frameBands);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _mediaService.StateChanged -= OnMediaStateChanged;
        _publishTimer.Tick -= OnPublishTick;
        _rebindTimer.Dispose();

        lock (_captureLock)
        {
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

        SuspendCapture(emitZeros: false);
        _monoScratch = Array.Empty<float>();
    }

    private sealed class RenderDeviceNotificationClient : IMMNotificationClient
    {
        private readonly AudioVisualizerService _owner;

        public RenderDeviceNotificationClient(AudioVisualizerService owner) => _owner = owner;

        public void OnDefaultDeviceChanged(DataFlow flow, Role role, string defaultDeviceId)
        {
            if (flow == DataFlow.Render && (role == Role.Multimedia || role == Role.Console))
            {
                _owner.OnDefaultRenderDeviceChanged();
            }
        }

        public void OnDeviceAdded(string pwstrDeviceId) { }
        public void OnDeviceRemoved(string deviceId) { }
        public void OnDeviceStateChanged(string deviceId, DeviceState newState) { }
        public void OnPropertyValueChanged(string pwstrDeviceId, PropertyKey key) { }
    }
}
