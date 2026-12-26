using System.Diagnostics;
using System.IO;
using System.Windows.Media.Imaging;
using Windows.Media.Control;

namespace DesktopIsland.Services;

public sealed record MediaSnapshot(
    bool HasSession,
    bool IsPlaying,
    string Title,
    string Artist,
    BitmapSource? AlbumArt,
    string? SourceAppId)
{
    public static readonly MediaSnapshot Empty = new(
        HasSession: false,
        IsPlaying: false,
        Title: string.Empty,
        Artist: string.Empty,
        AlbumArt: null,
        SourceAppId: null);
}

public sealed class MediaService : IDisposable
{
    private readonly object _sync = new();
    private GlobalSystemMediaTransportControlsSessionManager? _sessionManager;
    private GlobalSystemMediaTransportControlsSession? _currentSession;
    private MediaSnapshot _current = MediaSnapshot.Empty;
    private int _updateVersion;
    private bool _disposed;

    public MediaSnapshot Current
    {
        get
        {
            lock (_sync)
            {
                return _current;
            }
        }
    }

    public event Action<MediaSnapshot>? StateChanged;
    public event Action<MediaSnapshot>? TrackChanged;

    public static bool IsTrackChange(MediaSnapshot previous, MediaSnapshot next)
    {
        if (!next.HasSession || string.IsNullOrWhiteSpace(next.Title))
        {
            return false;
        }

        return !string.Equals(previous.Title, next.Title, StringComparison.Ordinal)
            || !string.Equals(previous.Artist, next.Artist, StringComparison.Ordinal);
    }

    public void Start()
    {
        if (_disposed)
        {
            return;
        }

        _ = InitializeAsync();
    }

    public Task PreviousAsync() => InvokeSessionCommandAsync(s => s.TrySkipPreviousAsync().AsTask());

    public Task TogglePlayPauseAsync() => InvokeSessionCommandAsync(s => s.TryTogglePlayPauseAsync().AsTask());

    public Task NextAsync() => InvokeSessionCommandAsync(s => s.TrySkipNextAsync().AsTask());

    private async Task InitializeAsync()
    {
        try
        {
            var manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            if (_disposed)
            {
                return;
            }

            lock (_sync)
            {
                _sessionManager = manager;
            }

            manager.CurrentSessionChanged += OnCurrentSessionChanged;
            AttachSession(manager.GetCurrentSession());
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[MediaService] SMTC init failed: {ex.Message}");
        }
    }

    private void OnCurrentSessionChanged(
        GlobalSystemMediaTransportControlsSessionManager sender,
        CurrentSessionChangedEventArgs args)
    {
        if (_disposed)
        {
            return;
        }

        try
        {
            AttachSession(sender.GetCurrentSession());
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[MediaService] CurrentSessionChanged failed: {ex.Message}");
        }
    }

    private void AttachSession(GlobalSystemMediaTransportControlsSession? nextSession)
    {
        GlobalSystemMediaTransportControlsSession? previous;
        lock (_sync)
        {
            if (ReferenceEquals(_currentSession, nextSession))
            {
                if (nextSession is null)
                {
                    PublishSnapshot(MediaSnapshot.Empty);
                }

                return;
            }

            previous = _currentSession;
            _currentSession = nextSession;
        }

        if (previous is not null)
        {
            try
            {
                previous.MediaPropertiesChanged -= OnMediaPropertiesChanged;
                previous.PlaybackInfoChanged -= OnPlaybackInfoChanged;
            }
            catch
            {
                // Ignore COM disconnect when media app closes.
            }
        }

        if (nextSession is null)
        {
            Interlocked.Increment(ref _updateVersion);
            PublishSnapshot(MediaSnapshot.Empty);
            return;
        }

        try
        {
            nextSession.MediaPropertiesChanged += OnMediaPropertiesChanged;
            nextSession.PlaybackInfoChanged += OnPlaybackInfoChanged;
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[MediaService] Session subscribe failed: {ex.Message}");
        }

        _ = RefreshSessionAsync(nextSession);
    }

    private void OnMediaPropertiesChanged(
        GlobalSystemMediaTransportControlsSession sender,
        MediaPropertiesChangedEventArgs args)
    {
        if (!_disposed)
        {
            _ = RefreshSessionAsync(sender);
        }
    }

    private void OnPlaybackInfoChanged(
        GlobalSystemMediaTransportControlsSession sender,
        PlaybackInfoChangedEventArgs args)
    {
        if (!_disposed)
        {
            _ = RefreshSessionAsync(sender);
        }
    }

    private async Task RefreshSessionAsync(GlobalSystemMediaTransportControlsSession session)
    {
        var version = Interlocked.Increment(ref _updateVersion);
        try
        {
            var playback = session.GetPlaybackInfo();
            var isPlaying = playback?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;

            var props = await session.TryGetMediaPropertiesAsync();
            if (_disposed || version != Volatile.Read(ref _updateVersion))
            {
                return;
            }

            BitmapSource? albumArt = null;
            if (props?.Thumbnail is not null)
            {
                albumArt = await DecodeThumbnailAsync(props.Thumbnail);
            }

            if (_disposed || version != Volatile.Read(ref _updateVersion))
            {
                return;
            }

            var title = props?.Title?.Trim() ?? string.Empty;
            var artist = props?.Artist?.Trim() ?? string.Empty;
            var snapshot = new MediaSnapshot(
                HasSession: true,
                IsPlaying: isPlaying,
                Title: title,
                Artist: artist,
                AlbumArt: albumArt,
                SourceAppId: session.SourceAppUserModelId);

            PublishSnapshot(snapshot);
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[MediaService] Refresh failed: {ex.Message}");
        }
    }

    private static async Task<BitmapSource?> DecodeThumbnailAsync(Windows.Storage.Streams.IRandomAccessStreamReference thumbnailRef)
    {
        try
        {
            using var winrtStream = await thumbnailRef.OpenReadAsync();
            using var readStream = winrtStream.AsStreamForRead();
            using var memory = new MemoryStream();
            await readStream.CopyToAsync(memory);
            if (memory.Length == 0)
            {
                return null;
            }

            memory.Position = 0;
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.DecodePixelWidth = 96;
            bitmap.StreamSource = memory;
            bitmap.EndInit();
            bitmap.Freeze();
            return bitmap;
        }
        catch
        {
            return null;
        }
    }

    private async Task InvokeSessionCommandAsync(Func<GlobalSystemMediaTransportControlsSession, Task<bool>> command)
    {
        GlobalSystemMediaTransportControlsSession? session;
        lock (_sync)
        {
            session = _currentSession;
        }

        if (session is null || _disposed)
        {
            return;
        }

        try
        {
            await command(session);
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[MediaService] Transport command failed: {ex.Message}");
        }
    }

    private void PublishSnapshot(MediaSnapshot snapshot)
    {
        bool trackChanged;
        lock (_sync)
        {
            trackChanged = IsTrackChange(_current, snapshot);
            _current = snapshot;
        }

        StateChanged?.Invoke(snapshot);
        if (trackChanged)
        {
            TrackChanged?.Invoke(snapshot);
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        GlobalSystemMediaTransportControlsSessionManager? manager;
        GlobalSystemMediaTransportControlsSession? session;
        lock (_sync)
        {
            manager = _sessionManager;
            session = _currentSession;
            _sessionManager = null;
            _currentSession = null;
            _current = MediaSnapshot.Empty;
        }

        if (session is not null)
        {
            try
            {
                session.MediaPropertiesChanged -= OnMediaPropertiesChanged;
                session.PlaybackInfoChanged -= OnPlaybackInfoChanged;
            }
            catch
            {
                // Ignore cleanup COM errors.
            }
        }

        if (manager is not null)
        {
            try
            {
                manager.CurrentSessionChanged -= OnCurrentSessionChanged;
            }
            catch
            {
                // Ignore cleanup COM errors.
            }
        }
    }
}
