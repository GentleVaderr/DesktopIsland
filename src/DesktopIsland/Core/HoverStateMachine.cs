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

    private readonly IDebounceTimer _hoverInTimer;
    private readonly IDebounceTimer _hoverOutTimer;
    private readonly TimeSpan _hoverInDelay;
    private readonly TimeSpan _hoverOutGrace;
    private bool _isPointerInside;
    private bool _disposed;

    public IslandVisualState State { get; private set; } = IslandVisualState.Compact;

    public event Action<IslandVisualState>? StateChanged;

    public HoverStateMachine(
        Func<IDebounceTimer> timerFactory,
        TimeSpan? hoverInDelay = null,
        TimeSpan? hoverOutGrace = null)
    {
        _hoverInTimer = timerFactory();
        _hoverOutTimer = timerFactory();
        _hoverInDelay = hoverInDelay ?? DefaultHoverInDelay;
        _hoverOutGrace = hoverOutGrace ?? DefaultHoverOutGrace;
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
                TransitionTo(IslandVisualState.Compact);
            }
        });
    }

    public void SetFullscreen(bool isFullscreen)
    {
        if (_disposed)
        {
            return;
        }

        _hoverInTimer.Stop();
        _hoverOutTimer.Stop();

        if (isFullscreen)
        {
            _isPointerInside = false;
            TransitionTo(IslandVisualState.Tucked);
        }
        else if (State == IslandVisualState.Tucked)
        {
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
