using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using DesktopIsland.Core;
using DesktopIsland.Services;
using DesktopIsland.UI.Controls;

namespace DesktopIsland.Modules.Pomodoro;

public sealed class PomodoroViewModel : ObservableObject, IDisposable
{
    // Progress ring ellipse: Diameter=144, StrokeThickness=6 -> centerline D=138, C=pi*138, units=C/6.
    private const double RingCircumferenceUnits = Math.PI * 138.0 / 6.0;

    private readonly PomodoroService _service;
    private readonly Dispatcher _dispatcher;

    private PomodoroSnapshot _snapshot;
    private string _completionBanner = string.Empty;
    private bool _disposed;

    public PomodoroViewModel(PomodoroService service, Dispatcher dispatcher)
    {
        _service = service;
        _dispatcher = dispatcher;
        _snapshot = service.CurrentSnapshot;

        ToggleStartPauseCommand = new RelayCommand(_service.ToggleStartPause);
        ResetCommand = new RelayCommand(_service.Reset);
        SkipCommand = new RelayCommand(_service.Skip);
        SelectPhaseCommand = new RelayCommand<PomodoroPhase>(_service.SelectPhase);
        AdjustActiveDurationCommand = new RelayCommand<int>(AdjustActiveDuration);
        ToggleChimeCommand = new RelayCommand(() =>
            _service.UpdateConfig(_snapshot.Config with { ChimeEnabled = !_snapshot.Config.ChimeEnabled }));

        _service.SnapshotChanged += OnSnapshotChanged;
        _service.PhaseCompleted += OnPhaseCompleted;
    }

    public ICommand ToggleStartPauseCommand { get; }
    public ICommand ResetCommand { get; }
    public ICommand SkipCommand { get; }
    public ICommand SelectPhaseCommand { get; }
    public ICommand AdjustActiveDurationCommand { get; }
    public ICommand ToggleChimeCommand { get; }

    public bool IsRunning => _snapshot.IsRunning;
    public bool IsPaused => _snapshot.RunState == PomodoroRunState.Paused;
    public bool IsWorkPhase => _snapshot.Phase == PomodoroPhase.Work;
    public bool IsShortBreakPhase => _snapshot.Phase == PomodoroPhase.ShortBreak;
    public bool IsLongBreakPhase => _snapshot.Phase == PomodoroPhase.LongBreak;
    public bool IsBreakPhase => _snapshot.Phase != PomodoroPhase.Work;
    public string CountdownText => _snapshot.FormattedRemaining;

    public string PrimaryActionLabel => _snapshot.IsRunning
        ? "Duraklat"
        : (_snapshot.RunState == PomodoroRunState.Paused ? "Devam Et" : "Başlat");

    public string PrimaryActionBracketLabel => _snapshot.IsRunning
        ? "[ DURAKLAT ]"
        : (_snapshot.RunState == PomodoroRunState.Paused ? "[ DEVAM ET ]" : "[ BAŞLAT ]");

    public string ProgressBlockBar => TuiFormatters.FormatBlockBar(RemainingFraction * 100.0, segments: 12);

    public string PhaseLabel => _snapshot.Phase switch
    {
        PomodoroPhase.ShortBreak => "KISA MOLA",
        PomodoroPhase.LongBreak => "UZUN MOLA",
        _ => "ODAK"
    };

    public string ActiveDurationLabel => _snapshot.Phase switch
    {
        PomodoroPhase.ShortBreak => "Kısa mola",
        PomodoroPhase.LongBreak => "Uzun mola",
        _ => "Odak süresi"
    };

    public int ActiveDurationMinutes => _snapshot.Phase switch
    {
        PomodoroPhase.ShortBreak => _snapshot.Config.ShortBreakMinutes,
        PomodoroPhase.LongBreak => _snapshot.Config.LongBreakMinutes,
        _ => _snapshot.Config.WorkMinutes
    };

    public string ActiveDurationText => $"{ActiveDurationMinutes} dk";

    public string SessionSummary => $"{_snapshot.CompletedWorkSessions} oturum";

    public bool ChimeEnabled => _snapshot.Config.ChimeEnabled;
    public string ChimeToolTip => ChimeEnabled ? "Ses Açık" : "Ses Kapalı";

    public double RemainingFraction
    {
        get
        {
            if (_snapshot.TotalDuration.TotalSeconds <= 0)
            {
                return 0;
            }

            return Math.Clamp(_snapshot.Remaining.TotalSeconds / _snapshot.TotalDuration.TotalSeconds, 0.0, 1.0);
        }
    }

    public bool IsRingVisible => RemainingFraction > 0.002;

    public DoubleCollection? RingDashArray
    {
        get
        {
            var fraction = RemainingFraction;
            if (fraction >= 0.999)
            {
                return null;
            }

            return new DoubleCollection { fraction * RingCircumferenceUnits, RingCircumferenceUnits + 2.0 };
        }
    }

    public string CompletionBanner
    {
        get => _completionBanner;
        private set
        {
            if (SetProperty(ref _completionBanner, value))
            {
                OnPropertyChanged(nameof(HasCompletionBanner));
            }
        }
    }

    public bool HasCompletionBanner => !string.IsNullOrEmpty(_completionBanner);

    public event Action<bool>? RunningStateChanged;
    public event Action<PomodoroPhase>? PhaseCompleted;

    private void AdjustActiveDuration(int delta)
    {
        var cfg = _snapshot.Config;
        var updated = _snapshot.Phase switch
        {
            PomodoroPhase.ShortBreak => cfg with { ShortBreakMinutes = cfg.ShortBreakMinutes + delta },
            PomodoroPhase.LongBreak => cfg with { LongBreakMinutes = cfg.LongBreakMinutes + delta },
            _ => cfg with { WorkMinutes = cfg.WorkMinutes + delta }
        };
        _service.UpdateConfig(updated);
    }

    private void OnSnapshotChanged(PomodoroSnapshot snapshot)
    {
        if (_disposed)
        {
            return;
        }

        if (!_dispatcher.CheckAccess())
        {
            _dispatcher.BeginInvoke(() => ApplySnapshot(snapshot));
            return;
        }

        ApplySnapshot(snapshot);
    }

    private void ApplySnapshot(PomodoroSnapshot snapshot)
    {
        var wasRunning = _snapshot.IsRunning;
        _snapshot = snapshot;

        if (snapshot.IsRunning && !string.IsNullOrEmpty(_completionBanner))
        {
            CompletionBanner = string.Empty;
        }

        OnPropertyChanged(nameof(IsRunning));
        OnPropertyChanged(nameof(IsPaused));
        OnPropertyChanged(nameof(IsWorkPhase));
        OnPropertyChanged(nameof(IsShortBreakPhase));
        OnPropertyChanged(nameof(IsLongBreakPhase));
        OnPropertyChanged(nameof(IsBreakPhase));
        OnPropertyChanged(nameof(CountdownText));
        OnPropertyChanged(nameof(PrimaryActionLabel));
        OnPropertyChanged(nameof(PrimaryActionBracketLabel));
        OnPropertyChanged(nameof(ProgressBlockBar));
        OnPropertyChanged(nameof(PhaseLabel));
        OnPropertyChanged(nameof(ActiveDurationLabel));
        OnPropertyChanged(nameof(ActiveDurationMinutes));
        OnPropertyChanged(nameof(ActiveDurationText));
        OnPropertyChanged(nameof(SessionSummary));
        OnPropertyChanged(nameof(ChimeEnabled));
        OnPropertyChanged(nameof(ChimeToolTip));
        OnPropertyChanged(nameof(RemainingFraction));
        OnPropertyChanged(nameof(IsRingVisible));
        OnPropertyChanged(nameof(RingDashArray));

        if (wasRunning != snapshot.IsRunning)
        {
            RunningStateChanged?.Invoke(snapshot.IsRunning);
        }
    }

    private void OnPhaseCompleted(PomodoroPhase completedPhase)
    {
        if (_disposed)
        {
            return;
        }

        void Handle()
        {
            CompletionBanner = completedPhase == PomodoroPhase.Work
                ? "Odak tamamlandı · mola zamanı"
                : "Mola bitti · odağa hazır";
            PhaseCompleted?.Invoke(completedPhase);
        }

        if (!_dispatcher.CheckAccess())
        {
            _dispatcher.BeginInvoke(Handle);
        }
        else
        {
            Handle();
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _service.SnapshotChanged -= OnSnapshotChanged;
        _service.PhaseCompleted -= OnPhaseCompleted;
    }
}
