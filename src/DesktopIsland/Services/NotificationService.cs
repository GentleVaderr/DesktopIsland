using System.Diagnostics;
using System.Windows.Threading;

namespace DesktopIsland.Services;

public enum NotificationServiceState
{
    Off,
    Starting,
    Active,

    /// <summary>The island receives notifications, but Windows keeps showing its own banners too.</summary>
    ActiveWithWindowsBanners,
    AccessDenied,
    ReadFailed
}

/// <summary>
/// Follows the Windows notification center while enabled. Windows banners are silenced only as long as
/// notifications can actually be read, so none are lost. Polls because change events need a packaged app.
/// </summary>
public sealed class NotificationService : IDisposable
{
    private static readonly TimeSpan DefaultPollInterval = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan ShutdownTimeout = TimeSpan.FromSeconds(4);
    private const int FailuresBeforeFallback = 3;
    private const int PollsBetweenSilenceChecks = 30;

    private readonly INotificationSource _source;
    private readonly DoNotDisturbService _doNotDisturb;
    private readonly Dispatcher? _dispatcher;
    private readonly TimeSpan _pollInterval;
    private CancellationTokenSource? _cts;
    private Task _worker = Task.CompletedTask;
    private bool _disposed;

    public NotificationService(
        Dispatcher? dispatcher,
        INotificationSource? source = null,
        DoNotDisturbService? doNotDisturb = null,
        TimeSpan? pollInterval = null)
    {
        _dispatcher = dispatcher;
        _source = source ?? new WindowsNotificationSource();
        _doNotDisturb = doNotDisturb ?? new DoNotDisturbService();
        _pollInterval = pollInterval ?? DefaultPollInterval;
    }

    public NotificationServiceState State { get; private set; }

    public event Action<NotificationServiceState>? StateChanged;

    /// <summary>All current notifications (oldest first) and those that arrived since the last update.</summary>
    public event Action<IReadOnlyList<NotificationEntry>, IReadOnlyList<NotificationEntry>>? Updated;

    public void SetEnabled(bool enabled)
    {
        if (_disposed || enabled == (_cts is not null))
        {
            return;
        }

        _cts?.Cancel();
        _cts = null;
        if (!enabled)
        {
            return;
        }

        var cts = new CancellationTokenSource();
        _cts = cts;
        var previous = _worker;
        _worker = Task.Run(() => RunAsync(previous, cts.Token));
    }

    /// <summary>Puts the Do Not Disturb setting back if an earlier run ended without doing so.</summary>
    public void RecoverAfterCrash()
    {
        if (!_disposed && _cts is null)
        {
            var previous = _worker;
            _worker = Task.Run(async () =>
            {
                await previous.ConfigureAwait(false);
                _doNotDisturb.Release();
            });
        }
    }

    public void Remove(IEnumerable<uint> ids)
    {
        var targets = ids.ToArray();
        _ = Task.Run(() =>
        {
            foreach (var id in targets)
            {
                _source.Remove(id);
            }
        });
    }

    private async Task RunAsync(Task previous, CancellationToken token)
    {
        await previous.ConfigureAwait(false);
        try
        {
            token.ThrowIfCancellationRequested();
            Post(token, () => SetState(NotificationServiceState.Starting));
            if (!await RequestAccessAsync(token).ConfigureAwait(false))
            {
                Post(token, () => SetState(NotificationServiceState.AccessDenied));
                return;
            }

            await PollAsync(token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[NotificationService] Stopped: {ex.Message}");
            Post(token, () => SetState(NotificationServiceState.ReadFailed));
        }
        finally
        {
            _doNotDisturb.Release();
            if (token.IsCancellationRequested)
            {
                Post(CancellationToken.None, () =>
                {
                    if (_cts is null)
                    {
                        SetState(NotificationServiceState.Off);
                        Updated?.Invoke(Array.Empty<NotificationEntry>(), Array.Empty<NotificationEntry>());
                    }
                });
            }
        }
    }

    private Task<bool> RequestAccessAsync(CancellationToken token) => _dispatcher is null
        ? _source.RequestAccessAsync()
        : _dispatcher.InvokeAsync(_source.RequestAccessAsync, DispatcherPriority.Normal, token).Task.Unwrap();

    private async Task PollAsync(CancellationToken token)
    {
        IReadOnlyList<NotificationEntry>? previous = null;
        var failures = 0;
        var pollsUntilSilenceCheck = 0;

        while (true)
        {
            token.ThrowIfCancellationRequested();
            try
            {
                var current = await _source.ReadAsync().ConfigureAwait(false);
                failures = 0;

                if (pollsUntilSilenceCheck-- <= 0)
                {
                    pollsUntilSilenceCheck = PollsBetweenSilenceChecks;
                    var state = _doNotDisturb.Acquire()
                        ? NotificationServiceState.Active
                        : NotificationServiceState.ActiveWithWindowsBanners;
                    Post(token, () => SetState(state));
                }

                // What was already waiting when the feature starts is listed but not announced.
                var fresh = previous is null ? Array.Empty<NotificationEntry>() : FindNew(previous, current);
                if (previous is null || fresh.Count > 0 || current.Count != previous.Count)
                {
                    Post(token, () => Updated?.Invoke(current, fresh));
                }

                previous = current;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                Debug.WriteLine($"[NotificationService] Read failed: {ex.Message}");
                if (++failures == FailuresBeforeFallback)
                {
                    _doNotDisturb.Release();
                    pollsUntilSilenceCheck = 0;
                    Post(token, () => SetState(NotificationServiceState.ReadFailed));
                }
            }

            await Task.Delay(_pollInterval, token).ConfigureAwait(false);
        }
    }

    public static IReadOnlyList<NotificationEntry> FindNew(
        IReadOnlyList<NotificationEntry> previous,
        IReadOnlyList<NotificationEntry> current)
    {
        // An app may update a notification in place: same id, newer timestamp.
        var seen = previous.Select(x => (x.Id, x.CreatedAt)).ToHashSet();
        return current.Where(x => !seen.Contains((x.Id, x.CreatedAt))).ToArray();
    }

    private void SetState(NotificationServiceState state)
    {
        if (State != state)
        {
            State = state;
            StateChanged?.Invoke(state);
        }
    }

    private void Post(CancellationToken token, Action action)
    {
        void Guarded()
        {
            if (!token.IsCancellationRequested && !_disposed)
            {
                action();
            }
        }

        if (_dispatcher is null)
        {
            Guarded();
        }
        else
        {
            _dispatcher.BeginInvoke(Guarded);
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _cts?.Cancel();
        _cts = null;

        // Wait so the user's Do Not Disturb setting is back before the process ends.
        _worker.Wait(ShutdownTimeout);
    }
}
