using System.Windows.Threading;

namespace DesktopIsland.Core;

public enum IslandVisualState
{
    Compact,
    Expanded,
    Tucked,
    PassivePeek,
    Notification
}

public interface IDebounceTimer : IDisposable
{
    void Start(TimeSpan interval, Action onElapsed);
    void Stop();
}

public sealed class DispatcherDebounceTimer : IDebounceTimer
{
    private readonly DispatcherTimer _timer;
    private Action? _callback;

    public DispatcherDebounceTimer(Dispatcher dispatcher)
    {
        _timer = new DispatcherTimer(DispatcherPriority.Normal, dispatcher);
        _timer.Tick += OnTick;
    }

    public void Start(TimeSpan interval, Action onElapsed)
    {
        _timer.Stop();
        _callback = onElapsed;
        _timer.Interval = interval;
        _timer.Start();
    }

    public void Stop()
    {
        _timer.Stop();
        _callback = null;
    }

    private void OnTick(object? sender, EventArgs e)
    {
        _timer.Stop();
        var callback = _callback;
        _callback = null;
        callback?.Invoke();
    }

    public void Dispose()
    {
        _timer.Stop();
        _timer.Tick -= OnTick;
        _callback = null;
    }
}

public sealed class HoverStateMachine : IDisposable
{
    public static readonly TimeSpan DefaultHoverInDelay = TimeSpan.FromMilliseconds(180);
    public static readonly TimeSpan DefaultHoverOutGrace = TimeSpan.FromMilliseconds(300);
    public static readonly TimeSpan DefaultPeekDwellDelay = TimeSpan.FromMilliseconds(350);
    public static readonly TimeSpan DefaultPassivePeekDuration = TimeSpan.FromMilliseconds(2500);

    private readonly IDebounceTimer _hoverInTimer;
    private readonly IDebounceTimer _hoverOutTimer;
    private readonly IDebounceTimer _passivePeekTimer;
    private readonly TimeSpan _hoverInDelay;
    private readonly TimeSpan _hoverOutGrace;
    private readonly TimeSpan _peekDwellDelay;
    private readonly TimeSpan _passivePeekDuration;
    private readonly Func<TimeSpan> _clock;
    private bool _isPointerInside;
    private bool _isFullscreen;
    private bool _isCollapseLocked;
    private bool _isNotificationActive;
    private TimeSpan? _hotzoneEnteredAt;
    private bool _disposed;

    public IslandVisualState State { get; private set; } = IslandVisualState.Compact;
    public bool IsFullscreen => _isFullscreen;
    public bool IsCollapseLocked => _isCollapseLocked;

    private IslandVisualState RestState =>
        _isNotificationActive ? IslandVisualState.Notification
        : _isFullscreen ? IslandVisualState.Tucked
        : IslandVisualState.Compact;

    public event Action<IslandVisualState>? StateChanged;

    public HoverStateMachine(
        Func<IDebounceTimer> timerFactory,
        TimeSpan? hoverInDelay = null,
        TimeSpan? hoverOutGrace = null,
        TimeSpan? peekDwellDelay = null,
        Func<TimeSpan>? clock = null,
        TimeSpan? passivePeekDuration = null)
    {
        _hoverInTimer = timerFactory();
        _hoverOutTimer = timerFactory();
        _passivePeekTimer = timerFactory();
        _hoverInDelay = hoverInDelay ?? DefaultHoverInDelay;
        _hoverOutGrace = hoverOutGrace ?? DefaultHoverOutGrace;
        _peekDwellDelay = peekDwellDelay ?? DefaultPeekDwellDelay;
        _passivePeekDuration = passivePeekDuration ?? DefaultPassivePeekDuration;
        _clock = clock ?? (() => TimeSpan.FromMilliseconds(Environment.TickCount64));
    }

    public void OnPointerEnter()
    {
        if (_disposed)
        {
            return;
        }

        _isPointerInside = true;
        _hoverOutTimer.Stop();

        if (State != IslandVisualState.Compact)
        {
            return;
        }

        _hoverInTimer.Start(_hoverInDelay, () =>
        {
            if (!_disposed && _isPointerInside && State == IslandVisualState.Compact)
            {
                TransitionTo(IslandVisualState.Expanded);
            }
        });
    }

    /// <summary>
    /// Files are being dragged over the island: expand at once, since the debounce only guards against
    /// accidental hovers. Safe to call on every DragOver; leaving is reported through OnPointerLeave.
    /// </summary>
    public void OnDragOver()
    {
        if (_disposed || State is not (IslandVisualState.Compact or IslandVisualState.Expanded or IslandVisualState.Notification))
        {
            return;
        }

        _isPointerInside = true;
        _hoverInTimer.Stop();
        _hoverOutTimer.Stop();
        TransitionTo(IslandVisualState.Expanded);
    }

    public void OnPointerLeave()
    {
        if (_disposed)
        {
            return;
        }

        _isPointerInside = false;
        _hoverInTimer.Stop();

        if (State != IslandVisualState.Expanded || _isCollapseLocked)
        {
            return;
        }

        StartHoverOutTimer();
    }

    /// <summary>
    /// Locks the expanded island open while text input is active, suppressing hover-out collapse.
    /// </summary>
    public void SetCollapseLocked(bool locked)
    {
        if (_disposed || _isCollapseLocked == locked)
        {
            return;
        }

        _isCollapseLocked = locked;

        if (locked)
        {
            _hoverOutTimer.Stop();
        }
        else if (State == IslandVisualState.Expanded && !_isPointerInside)
        {
            StartHoverOutTimer();
        }
    }

    /// <summary>
    /// Immediately unlocks hover-out and collapses from Expanded back to Compact or Tucked.
    /// Used when exiting text input via Esc or outside click (Window.Deactivated).
    /// </summary>
    public void ForceCollapse()
    {
        if (_disposed)
        {
            return;
        }

        _isCollapseLocked = false;
        _isPointerInside = false;
        _hoverInTimer.Stop();
        _hoverOutTimer.Stop();
        _passivePeekTimer.Stop();

        if (State == IslandVisualState.Expanded)
        {
            TransitionTo(RestState);
        }
    }

    private void StartHoverOutTimer()
    {
        _hoverOutTimer.Start(_hoverOutGrace, () =>
        {
            if (!_disposed && !_isPointerInside && !_isCollapseLocked && State == IslandVisualState.Expanded)
            {
                TransitionTo(RestState);
            }
        });
    }

    /// <summary>
    /// Tracks continuous cursor dwell inside the tucked top-edge hotzone.
    /// Transitions from Tucked or PassivePeek to Expanded once dwell reaches PeekDwellDelay (350ms).
    /// </summary>
    public void UpdateTuckHotzone(bool isCursorInHotzone)
    {
        if (_disposed || (State != IslandVisualState.Tucked && State != IslandVisualState.PassivePeek))
        {
            _hotzoneEnteredAt = null;
            return;
        }

        if (!isCursorInHotzone)
        {
            _hotzoneEnteredAt = null;
            return;
        }

        var now = _clock();
        if (_hotzoneEnteredAt is null)
        {
            _hotzoneEnteredAt = now;
            return;
        }

        if (now - _hotzoneEnteredAt.Value >= _peekDwellDelay)
        {
            _hotzoneEnteredAt = null;
            _isPointerInside = true;
            _hoverOutTimer.Stop();
            _passivePeekTimer.Stop();
            TransitionTo(IslandVisualState.Expanded);
        }
    }

    /// <summary>
    /// Briefly surfaces the compact media pill while fullscreen-tucked on a real track change,
    /// resetting the timer on rapid skips and returning to Tucked automatically.
    /// </summary>
    public void TriggerFullscreenTrackPeek()
    {
        if (_disposed || !_isFullscreen)
        {
            return;
        }

        if (State != IslandVisualState.Tucked && State != IslandVisualState.PassivePeek)
        {
            return;
        }

        _passivePeekTimer.Start(_passivePeekDuration, () =>
        {
            if (!_disposed && State == IslandVisualState.PassivePeek)
            {
                TransitionTo(RestState);
            }
        });

        if (State == IslandVisualState.Tucked)
        {
            TransitionTo(IslandVisualState.PassivePeek);
        }
    }

    /// <summary>
    /// Grows the resting island (also a tucked one) into a notification. An expanded island stays as it is
    /// and falls back to the notification if it collapses while one is still showing.
    /// </summary>
    public void ShowNotification()
    {
        if (_disposed)
        {
            return;
        }

        _isNotificationActive = true;
        if (State != IslandVisualState.Expanded)
        {
            _hoverInTimer.Stop();
            _passivePeekTimer.Stop();
            _hotzoneEnteredAt = null;
            TransitionTo(IslandVisualState.Notification);
        }
    }

    public void EndNotification()
    {
        if (_disposed)
        {
            return;
        }

        _isNotificationActive = false;
        if (State == IslandVisualState.Notification)
        {
            TransitionTo(RestState);
        }
    }

    public void SetFullscreen(bool isFullscreen)
    {
        if (_disposed || _isFullscreen == isFullscreen)
        {
            return;
        }

        _isFullscreen = isFullscreen;
        _hotzoneEnteredAt = null;

        if (isFullscreen)
        {
            _hoverInTimer.Stop();
            _hoverOutTimer.Stop();
            _passivePeekTimer.Stop();
            _isPointerInside = false;
            _isNotificationActive = false;
            TransitionTo(IslandVisualState.Tucked);
        }
        else if (State is IslandVisualState.Tucked or IslandVisualState.PassivePeek)
        {
            _hoverInTimer.Stop();
            _hoverOutTimer.Stop();
            _passivePeekTimer.Stop();
            TransitionTo(IslandVisualState.Compact);
        }
    }

    private void TransitionTo(IslandVisualState next)
    {
        if (State == next)
        {
            return;
        }

        State = next;
        StateChanged?.Invoke(next);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _hoverInTimer.Dispose();
        _hoverOutTimer.Dispose();
        _passivePeekTimer.Dispose();
    }
}
