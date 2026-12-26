using NAudio.Dsp;

namespace DesktopIsland.Services;

/// <summary>
/// Pure FFT spectrum binning, automatic gain control (AGC), and silence-gate processor
/// for the audio visualizer. Isolated from WASAPI hardware for deterministic unit testing.
/// </summary>
public sealed class AudioSpectrumProcessor
{
    public const int FftLength = 1024;
    public const int FftExponent = 10; // 2^10 = 1024
    public const int BandCount = 12;
    public const float NoiseFloorPeakThreshold = 0.0005f;
    public const float AgcMinPeakFloor = 0.002f;
    public const float AgcDecayPerFrame = 0.97f;
    public const double PerceptualGamma = 0.75;
    public static readonly TimeSpan DefaultSilenceTimeout = TimeSpan.FromSeconds(2);

    private readonly object _sync = new();
    private readonly float[] _sampleBuffer = new float[FftLength];
    private readonly Complex[] _fftBuffer = new Complex[FftLength];
    private readonly double[] _bands = new double[BandCount];
    private readonly double[] _frameBandPeaks = new double[BandCount];
    private readonly TimeSpan _silenceTimeout;
    private readonly Func<TimeSpan> _clock;

    private int _sampleOffset;
    private int _sampleRate = 48000;
    private float _runningPeak = AgcMinPeakFloor;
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
            _runningPeak = AgcMinPeakFloor;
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

            var chunkPeak = 0f;
            for (var i = 0; i < monoSamples.Length; i++)
            {
                var sample = monoSamples[i];
                var abs = MathF.Abs(sample);
                if (abs > chunkPeak)
                {
                    chunkPeak = abs;
                }

                _sampleBuffer[_sampleOffset++] = sample;
                if (_sampleOffset >= FftLength)
                {
                    ComputeFftFrame();
                    _sampleOffset = 0;
                }
            }

            if (chunkPeak >= NoiseFloorPeakThreshold)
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
        var rawTimePeak = 0f;
        for (var i = 0; i < FftLength; i++)
        {
            var abs = MathF.Abs(_sampleBuffer[i]);
            if (abs > rawTimePeak)
            {
                rawTimePeak = abs;
            }
        }

        // True silence below noise floor: decay bars cleanly to 0 and do not energize AGC.
        if (rawTimePeak < NoiseFloorPeakThreshold)
        {
            for (var band = 0; band < BandCount; band++)
            {
                _bands[band] *= 0.72;
                if (_bands[band] < 0.01)
                {
                    _bands[band] = 0;
                }
            }

            _runningPeak = MathF.Max(AgcMinPeakFloor, _runningPeak * AgcDecayPerFrame);
            return;
        }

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

        var currentFramePeak = 0f;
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
                // Scale single-sided Hann-windowed magnitude by 4 so full-scale sine matches 1.0 amplitude units.
                var mag = Math.Sqrt((re * re) + (im * im)) * 4.0;
                if (mag > peak)
                {
                    peak = mag;
                }
            }

            _frameBandPeaks[band] = peak;
            if (peak > currentFramePeak)
            {
                currentFramePeak = (float)peak;
            }
        }

        // Automatic Gain Control: fast attack, slow exponential decay with minimum floor.
        _runningPeak = MathF.Max(_runningPeak, currentFramePeak);
        var effectivePeak = MathF.Max(_runningPeak, AgcMinPeakFloor);

        for (var band = 0; band < BandCount; band++)
        {
            var linear = Math.Clamp(_frameBandPeaks[band] / effectivePeak, 0.0, 1.0);
            var perceptual = Math.Clamp(Math.Pow(linear, PerceptualGamma), 0.0, 1.0);

            _bands[band] = perceptual > _bands[band]
                ? (_bands[band] * 0.25) + (perceptual * 0.75)
                : (_bands[band] * 0.72) + (perceptual * 0.28);
        }

        _runningPeak = MathF.Max(AgcMinPeakFloor, _runningPeak * AgcDecayPerFrame);
    }
}
