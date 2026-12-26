using System.Collections.ObjectModel;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using DesktopIsland.Core;
using DesktopIsland.Modules.HardwareHud;
using DesktopIsland.Services;

namespace DesktopIsland.Modules.Media;

public sealed class VisualizerBarItem : ObservableObject
{
    private double _barHeight = 3.0;

    public double BarHeight
    {
        get => _barHeight;
        set => SetProperty(ref _barHeight, value);
    }
}

public sealed class MediaViewModel : ObservableObject, IDisposable
{
    private const double ExpandedMinBarHeight = 4.0;
    private const double DefaultExpandedMaxBarHeight = 64.0;
    private const double CompactMinBarHeight = 3.0;
    private const double CompactMaxBarHeight = 14.0;
    private const int CompactBarCount = 5;

    private readonly MediaService _mediaService;
    private readonly AudioVisualizerService _visualizerService;
    private readonly Dispatcher _dispatcher;
    private readonly double[] _lastBandLevels = new double[AudioSpectrumProcessor.BandCount];

    private double _expandedMaxBarHeight = DefaultExpandedMaxBarHeight;
    private bool _hasSession;
    private bool _isPlaying;
    private string _title = "Medya yok";
    private string _artist = "Herhangi bir uygulamada oynatmayı başlatın";
    private BitmapSource? _albumArt;
    private bool _disposed;

    public MediaViewModel(
        MediaService mediaService,
        AudioVisualizerService visualizerService,
        HardwareHudViewModel hardwareHud,
        Dispatcher dispatcher)
    {
        _mediaService = mediaService;
        _visualizerService = visualizerService;
        HardwareHud = hardwareHud;
        _dispatcher = dispatcher;

        ExpandedBands = new ObservableCollection<VisualizerBarItem>();
        for (var i = 0; i < AudioSpectrumProcessor.BandCount; i++)
        {
            ExpandedBands.Add(new VisualizerBarItem { BarHeight = ExpandedMinBarHeight });
        }

        CompactBands = new ObservableCollection<VisualizerBarItem>();
        for (var i = 0; i < CompactBarCount; i++)
        {
            CompactBands.Add(new VisualizerBarItem { BarHeight = CompactMinBarHeight });
        }

        PreviousCommand = new RelayCommand(() => _ = _mediaService.PreviousAsync());
        TogglePlayPauseCommand = new RelayCommand(() => _ = _mediaService.TogglePlayPauseAsync());
        NextCommand = new RelayCommand(() => _ = _mediaService.NextAsync());

        ApplyMediaSnapshot(_mediaService.Current);
        _mediaService.StateChanged += OnMediaStateChanged;
        _mediaService.TrackChanged += OnMediaTrackChanged;
        _visualizerService.BandsUpdated += OnBandsUpdated;
    }

    public HardwareHudViewModel HardwareHud { get; }
    public ObservableCollection<VisualizerBarItem> ExpandedBands { get; }
    public ObservableCollection<VisualizerBarItem> CompactBands { get; }

    public ICommand PreviousCommand { get; }
    public ICommand TogglePlayPauseCommand { get; }
    public ICommand NextCommand { get; }

    public bool HasSession
    {
        get => _hasSession;
        private set => SetProperty(ref _hasSession, value);
    }

    public bool IsPlaying
    {
        get => _isPlaying;
        private set
        {
            if (SetProperty(ref _isPlaying, value))
            {
                OnPropertyChanged(nameof(ShowCompactMedia));
                PlaybackStateChanged?.Invoke(value);
            }
        }
    }

    public bool ShowCompactMedia => HasSession && IsPlaying;

    public string Title
    {
        get => _title;
        private set => SetProperty(ref _title, value);
    }

    public string Artist
    {
        get => _artist;
        private set => SetProperty(ref _artist, value);
    }

    public BitmapSource? AlbumArt
    {
        get => _albumArt;
        private set
        {
            if (SetProperty(ref _albumArt, value))
            {
                OnPropertyChanged(nameof(HasAlbumArt));
            }
        }
    }

    public bool HasAlbumArt => AlbumArt is not null;

    public event Action<bool>? PlaybackStateChanged;
    public event Action<MediaSnapshot>? TrackChanged;

    private void OnMediaStateChanged(MediaSnapshot snapshot)
    {
        if (_disposed)
        {
            return;
        }

        if (_dispatcher.CheckAccess())
        {
            ApplyMediaSnapshot(snapshot);
        }
        else
        {
            _dispatcher.BeginInvoke(() =>
            {
                if (!_disposed)
                {
                    ApplyMediaSnapshot(snapshot);
                }
            });
        }
    }

    private void OnMediaTrackChanged(MediaSnapshot snapshot)
    {
        if (_disposed)
        {
            return;
        }

        if (_dispatcher.CheckAccess())
        {
            ApplyMediaSnapshot(snapshot);
            TrackChanged?.Invoke(snapshot);
        }
        else
        {
            _dispatcher.BeginInvoke(() =>
            {
                if (!_disposed)
                {
                    ApplyMediaSnapshot(snapshot);
                    TrackChanged?.Invoke(snapshot);
                }
            });
        }
    }

    private void ApplyMediaSnapshot(MediaSnapshot snapshot)
    {
        HasSession = snapshot.HasSession;
        IsPlaying = snapshot.IsPlaying;
        Title = snapshot.HasSession
            ? (string.IsNullOrWhiteSpace(snapshot.Title) ? "Bilinmeyen Parça" : snapshot.Title)
            : "Medya yok";
        Artist = snapshot.HasSession
            ? (string.IsNullOrWhiteSpace(snapshot.Artist) ? "Sistem Medyası" : snapshot.Artist)
            : "Herhangi bir uygulamada oynatmayı başlatın";
        AlbumArt = snapshot.AlbumArt;
        OnPropertyChanged(nameof(ShowCompactMedia));
    }

    private void OnBandsUpdated(IReadOnlyList<double> bands)
    {
        if (_disposed)
        {
            return;
        }

        if (!_dispatcher.CheckAccess())
        {
            _dispatcher.BeginInvoke(() => UpdateBandsUi(bands));
            return;
        }

        UpdateBandsUi(bands);
    }

    public void SetExpandedVisualizerMaxHeight(double availableHeight)
    {
        if (double.IsNaN(availableHeight) || double.IsInfinity(availableHeight) || availableHeight <= 0)
        {
            return;
        }

        var clamped = Math.Max(ExpandedMinBarHeight + 4.0, Math.Floor(availableHeight));
        if (Math.Abs(clamped - _expandedMaxBarHeight) < 0.5)
        {
            return;
        }

        _expandedMaxBarHeight = clamped;
        ApplyExpandedBandHeights();
    }

    private void UpdateBandsUi(IReadOnlyList<double> bands)
    {
        if (_disposed || bands.Count == 0)
        {
            return;
        }

        var count = Math.Min(ExpandedBands.Count, bands.Count);
        for (var i = 0; i < count; i++)
        {
            _lastBandLevels[i] = Math.Clamp(bands[i], 0.0, 1.0);
        }

        ApplyExpandedBandHeights();

        // Downsample 12 bands -> 5 compact mini bars.
        for (var c = 0; c < CompactBands.Count; c++)
        {
            var start = (c * count) / CompactBands.Count;
            var end = Math.Max(start + 1, ((c + 1) * count) / CompactBands.Count);
            double sum = 0;
            for (var b = start; b < end && b < count; b++)
            {
                sum += _lastBandLevels[b];
            }

            var avg = Math.Clamp(sum / Math.Max(1, end - start), 0.0, 1.0);
            CompactBands[c].BarHeight = CompactMinBarHeight + (avg * (CompactMaxBarHeight - CompactMinBarHeight));
        }
    }

    private void ApplyExpandedBandHeights()
    {
        var range = Math.Max(1.0, _expandedMaxBarHeight - ExpandedMinBarHeight);
        for (var i = 0; i < ExpandedBands.Count; i++)
        {
            ExpandedBands[i].BarHeight = ExpandedMinBarHeight + (_lastBandLevels[i] * range);
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _mediaService.StateChanged -= OnMediaStateChanged;
        _mediaService.TrackChanged -= OnMediaTrackChanged;
        _visualizerService.BandsUpdated -= OnBandsUpdated;
    }
}
