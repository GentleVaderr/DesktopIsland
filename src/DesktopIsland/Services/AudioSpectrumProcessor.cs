using NAudio.Dsp;

namespace DesktopIsland.Services;

/// <summary>
/// Pure FFT spectrum binning and silence-gate processor for the audio visualizer.
/// Isolated from WASAPI hardware so FFT band mapping and >2s silence suspension are unit-testable.
/// </summary>
public sealed class AudioSpectrumProcessor
{
    public const int FftLength = 1024;
    public const int FftExponent = 10; // 2^10 = 1024
    public const int BandCount = 12;
    public const float SilenceRmsThreshold = 0.0012f;
    public static readonly TimeSpan DefaultSilenceTimeout = TimeSpan.FromSeconds(2);

    private readonly object _sync = new();
    private readonly float[] _sampleBuffer = new float[FftLength];
    private readonly Complex[] _fftBuffer = new Complex[FftLength];
    private readonly double[] _bands = new double[BandCount];
    private readonly TimeSpan _silenceTimeout;
    private readonly Func<TimeSpan> _clock;

    private int _sampleOffset;
    private int _sampleRate = 48000;
    private TimeSpan _lastActiveAt;

    public AudioSpectrumProcessor(TimeSpan? silenceTimeout = null, Func<TimeSpan>? clock = null)
    {
        _silenceTimeout = silenceTimeout ?? DefaultSilenceTimeout;
        _clock = clock ?? (() => TimeSpan.FromMilliseconds(Environment.TickCount64));
        _lastActiveAt = _clock();
    }

    public void Reset(int sampleRate = 48000)
    {
        lock (_sync)
        {
            _sampleRate = Math.Max(8000, sampleRate);
            _sampleOffset = 0;
            Array.Clear(_bands, 0, _bands.Length);
            _lastActiveAt = _clock();
        }
    }

    public void ProcessMonoSamples(ReadOnlySpan<float> monoSamples, int sampleRate)
    {
        if (monoSamples.IsEmpty)
        {
            return;
        }

        lock (_sync)
        {
            if (sampleRate > 0)
            {
                _sampleRate = sampleRate;
            }

            double sumSquares = 0;
            for (var i = 0; i < monoSamples.Length; i++)
            {
                var sample = monoSamples[i];
                sumSquares += sample * sample;

                _sampleBuffer[_sampleOffset++] = sample;
                if (_sampleOffset >= FftLength)
                {
                    ComputeFftFrame();
                    _sampleOffset = 0;
                }
            }

            var rms = MathF.Sqrt((float)(sumSquares / monoSamples.Length));
            if (rms >= SilenceRmsThreshold)
            {
                _lastActiveAt = _clock();
            }
        }
    }

    public bool IsSilenceTimeoutElapsed()
    {
        lock (_sync)
        {
            return _clock() - _lastActiveAt >= _silenceTimeout;
        }
    }

    public void CopyBands(double[] destination, double idleDecay = 0.84)
    {
        lock (_sync)
        {
            var count = Math.Min(destination.Length, _bands.Length);
            for (var i = 0; i < count; i++)
            {
                destination[i] = _bands[i];
                _bands[i] *= idleDecay;
                if (_bands[i] < 0.01)
                {
                    _bands[i] = 0;
                }
            }
        }
    }

    private void ComputeFftFrame()
    {
        for (var i = 0; i < FftLength; i++)
        {
            var window = FastFourierTransform.HannWindow(i, FftLength);
            _fftBuffer[i].X = (float)(_sampleBuffer[i] * window);
            _fftBuffer[i].Y = 0;
        }

        FastFourierTransform.FFT(forward: true, m: FftExponent, data: _fftBuffer);

        const double minFreq = 60.0;
        var maxFreq = Math.Min(14000.0, _sampleRate * 0.48);
        var binHz = (double)_sampleRate / FftLength;
        var maxBin = (FftLength / 2) - 1;

        for (var band = 0; band < BandCount; band++)
        {
            var f0 = minFreq * Math.Pow(maxFreq / minFreq, (double)band / BandCount);
            var f1 = minFreq * Math.Pow(maxFreq / minFreq, (double)(band + 1) / BandCount);

            var startBin = Math.Clamp((int)Math.Floor(f0 / binHz), 1, maxBin);
            var endBin = Math.Clamp((int)Math.Ceiling(f1 / binHz), startBin, maxBin);

            double peak = 0;
            for (var b = startBin; b <= endBin; b++)
            {
                var re = _fftBuffer[b].X;
                var im = _fftBuffer[b].Y;
                var mag = Math.Sqrt((re * re) + (im * im));
                if (mag > peak)
                {
                    peak = mag;
                }
            }

            // Convert magnitude to perceptually pleasing 0..1 level using dB floor (-58 dB .. -6 dB).
            var db = 20.0 * Math.Log10(peak + 1e-6);
            var normalized = Math.Clamp((db + 58.0) / 52.0, 0.0, 1.0);

            // Fast attack, smooth decay.
            _bands[band] = normalized > _bands[band]
                ? (_bands[band] * 0.25) + (normalized * 0.75)
                : (_bands[band] * 0.72) + (normalized * 0.28);
        }
    }
}
