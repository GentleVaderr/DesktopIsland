using System.Media;
using System.Windows.Threading;

namespace DesktopIsland.Services;

public enum PomodoroPhase
{
    Work,
    ShortBreak,
    LongBreak
}

public enum PomodoroRunState
{
    Idle,
    Running,
    Paused
}

public sealed record PomodoroConfig(
    int WorkMinutes = 25,
    int ShortBreakMinutes = 5,
    int LongBreakMinutes = 15,
    int SessionsBeforeLongBreak = 4,
    bool ChimeEnabled = true)
{
    public PomodoroConfig Normalized() => this with
    {
        WorkMinutes = Math.Clamp(WorkMinutes, 1, 180),
        ShortBreakMinutes = Math.Clamp(ShortBreakMinutes, 1, 60),
        LongBreakMinutes = Math.Clamp(LongBreakMinutes, 1, 90),
        SessionsBeforeLongBreak = Math.Clamp(SessionsBeforeLongBreak, 1, 12)
    };
}

public sealed record PomodoroSnapshot(
    PomodoroPhase Phase,
    PomodoroRunState RunState,
    TimeSpan Remaining,
    TimeSpan TotalDuration,
    int CompletedWorkSessions,
    PomodoroConfig Config)
{
    public bool IsRunning => RunState == PomodoroRunState.Running;

    public string FormattedRemaining
    {
        get
        {
            var totalSeconds = Math.Max(0, (int)Math.Ceiling(Remaining.TotalSeconds));
            var hours = totalSeconds / 3600;
            var minutes = (totalSeconds % 3600) / 60;
            var seconds = totalSeconds % 60;
            return hours > 0
                ? $"{hours}:{minutes:D2}:{seconds:D2}"
                : $"{minutes:D2}:{seconds:D2}";
        }
    }

    public double ProgressPercent
    {
        get
        {
            if (TotalDuration.TotalSeconds <= 0)
            {
                return 0;
            }

            var elapsed = TotalDuration - Remaining;
            return Math.Clamp((elapsed.TotalSeconds / TotalDuration.TotalSeconds) * 100.0, 0.0, 100.0);
        }
    }
}

/// <summary>
/// Drift-free Pomodoro engine whose timer runs strictly while active (0% idle CPU).
/// </summary>
public sealed class PomodoroService : IDisposable
{
    private readonly DispatcherTimer? _timer;
    private readonly Func<DateTimeOffset> _clock;
    private readonly Action _playChime;

    private PomodoroConfig _config;
    private PomodoroPhase _phase = PomodoroPhase.Work;
    private PomodoroRunState _runState = PomodoroRunState.Idle;
    private TimeSpan _remaining;
    private TimeSpan _totalDuration;
    private DateTimeOffset _phaseEndUtc;
    private int _completedWorkSessions;
    private int _lastDisplayedSeconds = -1;
    private bool _disposed;

    public PomodoroService(
        Dispatcher? dispatcher = null,
        PomodoroConfig? initialConfig = null,
        Func<DateTimeOffset>? clock = null,
        Action? playChime = null)
    {
        _config = (initialConfig ?? new PomodoroConfig()).Normalized();
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
        _playChime = playChime ?? PlaySystemChime;

        _totalDuration = GetDurationForPhase(_phase);
        _remaining = _totalDuration;
        _lastDisplayedSeconds = (int)Math.Ceiling(_remaining.TotalSeconds);

        if (dispatcher is not null)
        {
            _timer = new DispatcherTimer(DispatcherPriority.Normal, dispatcher)
            {
                Interval = TimeSpan.FromMilliseconds(250)
            };
            _timer.Tick += OnTimerTick;
        }
    }

    public PomodoroSnapshot CurrentSnapshot => new(
        _phase,
        _runState,
        _remaining,
        _totalDuration,
        _completedWorkSessions,
        _config);

    public event Action<PomodoroSnapshot>? SnapshotChanged;
    public event Action<PomodoroPhase>? PhaseCompleted;
    public event Action<PomodoroConfig>? ConfigChanged;

    public void Start()
    {
        if (_disposed || _runState == PomodoroRunState.Running)
        {
            return;
        }

        if (_remaining <= TimeSpan.Zero)
        {
            _totalDuration = GetDurationForPhase(_phase);
            _remaining = _totalDuration;
        }

        _phaseEndUtc = _clock() + _remaining;
        _runState = PomodoroRunState.Running;
        _lastDisplayedSeconds = (int)Math.Ceiling(_remaining.TotalSeconds);
        _timer?.Start();
        EmitSnapshot();
    }

    public void Pause()
    {
        if (_disposed || _runState != PomodoroRunState.Running)
        {
            return;
        }

        var remaining = _phaseEndUtc - _clock();
        _remaining = remaining > TimeSpan.Zero ? remaining : TimeSpan.Zero;
        _runState = PomodoroRunState.Paused;
        _timer?.Stop();
        _lastDisplayedSeconds = (int)Math.Ceiling(_remaining.TotalSeconds);
        EmitSnapshot();
    }

    public void ToggleStartPause()
    {
        if (_runState == PomodoroRunState.Running)
        {
            Pause();
        }
        else
        {
            Start();
        }
    }

    public void Reset()
    {
        if (_disposed)
        {
            return;
        }

        _timer?.Stop();
        _runState = PomodoroRunState.Idle;
        _totalDuration = GetDurationForPhase(_phase);
        _remaining = _totalDuration;
        _lastDisplayedSeconds = (int)Math.Ceiling(_remaining.TotalSeconds);
        EmitSnapshot();
    }

    public void Skip()
    {
        if (_disposed)
        {
            return;
        }

        SelectPhase(GetNextPhase(_phase, _completedWorkSessions));
    }

    public void SelectPhase(PomodoroPhase phase)
    {
        if (_disposed)
        {
            return;
        }

        _timer?.Stop();
        _runState = PomodoroRunState.Idle;
        _phase = phase;
        _totalDuration = GetDurationForPhase(_phase);
        _remaining = _totalDuration;
        _lastDisplayedSeconds = (int)Math.Ceiling(_remaining.TotalSeconds);
        EmitSnapshot();
    }

    public void UpdateConfig(PomodoroConfig config, bool notifyConfigChanged = true)
    {
        if (_disposed)
        {
            return;
        }

        var normalized = config.Normalized();
        if (normalized == _config)
        {
            return;
        }

        _config = normalized;
        if (_runState == PomodoroRunState.Idle)
        {
            _totalDuration = GetDurationForPhase(_phase);
            _remaining = _totalDuration;
            _lastDisplayedSeconds = (int)Math.Ceiling(_remaining.TotalSeconds);
        }

        if (notifyConfigChanged)
        {
            ConfigChanged?.Invoke(_config);
        }

        EmitSnapshot();
    }

    public void Tick()
    {
        if (_disposed || _runState != PomodoroRunState.Running)
        {
            return;
        }

        var remaining = _phaseEndUtc - _clock();
        if (remaining <= TimeSpan.Zero)
        {
            CompleteCurrentPhase();
            return;
        }

        _remaining = remaining;
        var displayedSeconds = (int)Math.Ceiling(remaining.TotalSeconds);
        if (displayedSeconds != _lastDisplayedSeconds)
        {
            _lastDisplayedSeconds = displayedSeconds;
            EmitSnapshot();
        }
    }

    private void CompleteCurrentPhase()
    {
        _timer?.Stop();
        _runState = PomodoroRunState.Idle;

        var completedPhase = _phase;
        if (completedPhase == PomodoroPhase.Work)
        {
            _completedWorkSessions++;
        }

        _phase = GetNextPhase(completedPhase, _completedWorkSessions);
        _totalDuration = GetDurationForPhase(_phase);
        _remaining = _totalDuration;
        _lastDisplayedSeconds = (int)Math.Ceiling(_remaining.TotalSeconds);

        if (_config.ChimeEnabled)
        {
            try
            {
                _playChime();
            }
            catch
            {
                // Audio output failure must never disrupt timer state.
            }
        }

        PhaseCompleted?.Invoke(completedPhase);
        EmitSnapshot();
    }

    private PomodoroPhase GetNextPhase(PomodoroPhase current, int completedWorkSessions)
    {
        if (current != PomodoroPhase.Work)
        {
            return PomodoroPhase.Work;
        }

        return completedWorkSessions > 0 && completedWorkSessions % _config.SessionsBeforeLongBreak == 0
            ? PomodoroPhase.LongBreak
            : PomodoroPhase.ShortBreak;
    }

    private TimeSpan GetDurationForPhase(PomodoroPhase phase) => phase switch
    {
        PomodoroPhase.ShortBreak => TimeSpan.FromMinutes(_config.ShortBreakMinutes),
        PomodoroPhase.LongBreak => TimeSpan.FromMinutes(_config.LongBreakMinutes),
        _ => TimeSpan.FromMinutes(_config.WorkMinutes)
    };

    private void OnTimerTick(object? sender, EventArgs e)
    {
        Tick();
    }

    private void EmitSnapshot()
    {
        SnapshotChanged?.Invoke(CurrentSnapshot);
    }

    private static void PlaySystemChime()
    {
        SystemSounds.Asterisk.Play();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (_timer is not null)
        {
            _timer.Stop();
            _timer.Tick -= OnTimerTick;
        }
    }
}
