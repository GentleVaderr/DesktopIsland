using System.Windows.Threading;

namespace DesktopIsland.Core;

public enum IslandVisualState
{
    Compact,
    Expanded,
    Tucked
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

    private readonly IDebounceTimer _hoverInTimer;
    private readonly IDebounceTimer _hoverOutTimer;
    private readonly TimeSpan _hoverInDelay;
    private readonly TimeSpan _hoverOutGrace;
    private readonly TimeSpan _peekDwellDelay;
    private readonly Func<TimeSpan> _clock;
    private bool _isPointerInside;
    private bool _isFullscreen;
    private TimeSpan? _hotzoneEnteredAt;
    private bool _disposed;

    public IslandVisualState State { get; private set; } = IslandVisualState.Compact;
    public bool IsFullscreen => _isFullscreen;

    public event Action<IslandVisualState>? StateChanged;

    public HoverStateMachine(
        Func<IDebounceTimer> timerFactory,
        TimeSpan? hoverInDelay = null,
        TimeSpan? hoverOutGrace = null,
        TimeSpan? peekDwellDelay = null,
        Func<TimeSpan>? clock = null)
    {
        _hoverInTimer = timerFactory();
        _hoverOutTimer = timerFactory();
        _hoverInDelay = hoverInDelay ?? DefaultHoverInDelay;
        _hoverOutGrace = hoverOutGrace ?? DefaultHoverOutGrace;
        _peekDwellDelay = peekDwellDelay ?? DefaultPeekDwellDelay;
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

    public void OnPointerLeave()
    {
        if (_disposed)
        {
            return;
        }

        _isPointerInside = false;
        _hoverInTimer.Stop();

        if (State != IslandVisualState.Expanded)
        {
            return;
        }

        _hoverOutTimer.Start(_hoverOutGrace, () =>
        {
            if (!_disposed && !_isPointerInside && State == IslandVisualState.Expanded)
            {
                var restState = _isFullscreen ? IslandVisualState.Tucked : IslandVisualState.Compact;
                TransitionTo(restState);
            }
        });
    }

    /// <summary>
    /// Tracks continuous cursor dwell inside the tucked top-edge hotzone.
    /// Transitions from Tucked to Expanded once dwell reaches PeekDwellDelay (350ms).
    /// </summary>
    public void UpdateTuckHotzone(bool isCursorInHotzone)
    {
        if (_disposed || State != IslandVisualState.Tucked)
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
            TransitionTo(IslandVisualState.Expanded);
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
            _isPointerInside = false;
            TransitionTo(IslandVisualState.Tucked);
        }
        else if (State == IslandVisualState.Tucked)
        {
            _hoverInTimer.Stop();
            _hoverOutTimer.Stop();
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
    }
}
