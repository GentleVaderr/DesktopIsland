using System.Diagnostics;
using System.Windows.Threading;
using NAudio.Wave;

namespace DesktopIsland.Services;

/// <summary>
/// Captures system audio via WASAPI Loopback and publishes 12 FFT bands capped at 30 FPS.
/// Strictly suspends capture and timers when media is paused or silent for >2s to keep idle CPU < 1%.
/// </summary>
public sealed class AudioVisualizerService : IDisposable
{
    private static readonly TimeSpan FrameInterval = TimeSpan.FromMilliseconds(33); // ~30 FPS cap

    private readonly MediaService _mediaService;
    private readonly Dispatcher _dispatcher;
    private readonly AudioSpectrumProcessor _processor = new();
    private readonly DispatcherTimer _publishTimer;
    private readonly double[] _frameBands = new double[AudioSpectrumProcessor.BandCount];
    private readonly double[] _zeroBands = new double[AudioSpectrumProcessor.BandCount];
    private readonly object _captureLock = new();

    private WasapiLoopbackCapture? _capture;
    private float[] _monoScratch = Array.Empty<float>();
    private bool _isCapturing;
    private bool _disposed;

    public bool IsCapturing => _isCapturing;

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

        _mediaService.StateChanged += OnMediaStateChanged;
    }

    public void Start()
    {
        if (_disposed)
        {
            return;
        }

        OnMediaStateChanged(_mediaService.Current);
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

        if (snapshot.IsPlaying)
        {
            StartCapture();
        }
        else
        {
            SuspendCapture();
        }
    }

    private void StartCapture()
    {
        if (_disposed || _isCapturing)
        {
            return;
        }

        lock (_captureLock)
        {
            if (_disposed || _isCapturing)
            {
                return;
            }

            try
            {
                var capture = new WasapiLoopbackCapture();
                _processor.Reset(capture.WaveFormat.SampleRate);
                capture.DataAvailable += OnDataAvailable;
                capture.RecordingStopped += OnRecordingStopped;
                capture.StartRecording();

                _capture = capture;
                _isCapturing = true;
            }
            catch (Exception ex)
            {
                // Exclusive-mode games or missing endpoints can block loopback; degrade gracefully.
                Debug.WriteLine($"[AudioVisualizerService] Loopback capture unavailable: {ex.Message}");
                _isCapturing = false;
                return;
            }
        }

        _publishTimer.Start();
    }

    private void SuspendCapture()
    {
        _publishTimer.Stop();

        WasapiLoopbackCapture? toDispose;
        lock (_captureLock)
        {
            _isCapturing = false;
            toDispose = _capture;
            _capture = null;
        }

        if (toDispose is not null)
        {
            try
            {
                toDispose.DataAvailable -= OnDataAvailable;
                toDispose.RecordingStopped -= OnRecordingStopped;
                toDispose.StopRecording();
            }
            catch
            {
                // Ignore stop errors if audio endpoint vanished.
            }
            finally
            {
                try
                {
                    toDispose.Dispose();
                }
                catch
                {
                    // Ignore dispose errors.
                }
            }
        }

        BandsUpdated?.Invoke(_zeroBands);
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

        _dispatcher.BeginInvoke(() =>
        {
            if (!_disposed && ReferenceEquals(sender, _capture))
            {
                SuspendCapture();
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
        SuspendCapture();
    }
}
