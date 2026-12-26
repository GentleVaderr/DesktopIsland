using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Windows.Input;
using System.Windows.Threading;
using DesktopIsland.Core;
using DesktopIsland.Services;

namespace DesktopIsland.Modules.Notifications;

/// <summary>Holds the notification list and decides which notification the island presents, and for how long.</summary>
public sealed class NotificationsViewModel : ObservableObject, IDisposable
{
    public static readonly TimeSpan NormalDuration = TimeSpan.FromSeconds(5);
    public static readonly TimeSpan QueuedDuration = TimeSpan.FromSeconds(3);
    public static readonly TimeSpan DiscreetDuration = TimeSpan.FromSeconds(2.5);
    public static readonly TimeSpan AfterHoverDuration = TimeSpan.FromSeconds(1.5);
    private static readonly TimeSpan StatusDuration = TimeSpan.FromSeconds(2);
    private const int MaxQueued = 5;

    private readonly NotificationService _service;
    private readonly Func<bool> _isPlayingGame;
    private readonly Action _playSound;
    private readonly IDebounceTimer _presentTimer;
    private readonly IDebounceTimer _statusTimer;
    private readonly Queue<NotificationItemViewModel> _queue = new();
    private readonly HashSet<uint> _removedIds = new();

    private NotificationItemViewModel? _current;
    private bool _isPresenting;
    private bool _isDiscreet;
    private bool _isHovered;
    private string _statusMessage = string.Empty;
    private bool _disposed;

    public NotificationsViewModel(
        NotificationService service,
        Func<IDebounceTimer> timerFactory,
        Func<bool>? isPlayingGame = null,
        Action? playSound = null)
    {
        _service = service;
        _isPlayingGame = isPlayingGame ?? GameDetector.IsFullscreenGameRunning;
        _playSound = playSound ?? (() => NotificationSound.Play());
        _presentTimer = timerFactory();
        _statusTimer = timerFactory();

        OpenItemCommand = new RelayCommand<NotificationItemViewModel>(OpenItem);
        RemoveItemCommand = new RelayCommand<NotificationItemViewModel>(item => Remove(item is null ? [] : [item]));
        ClearCommand = new RelayCommand(() => Remove(Items.ToArray()), () => HasItems);
        DismissCommand = new RelayCommand(PresentNext);

        _service.Updated += OnUpdated;
        _service.StateChanged += OnServiceStateChanged;
    }

    /// <summary>Newest first.</summary>
    public ObservableCollection<NotificationItemViewModel> Items { get; } = new();

    public ICommand OpenItemCommand { get; }
    public ICommand RemoveItemCommand { get; }
    public RelayCommand ClearCommand { get; }

    /// <summary>Hides the presented notification but keeps it in the list.</summary>
    public ICommand DismissCommand { get; }

    public bool SoundEnabled { get; set; } = true;
    public bool HasItems => Items.Count > 0;
    public string ItemCountText => $"{Items.Count} bildirim";
    public string EmptyText => DescribeState(_service.State);

    public string StatusMessage
    {
        get => _statusMessage;
        private set => SetProperty(ref _statusMessage, value);
    }

    /// <summary>Stays set while the presentation fades out.</summary>
    public NotificationItemViewModel? Current
    {
        get => _current;
        private set => SetProperty(ref _current, value);
    }

    public bool IsPresenting
    {
        get => _isPresenting;
        private set => SetProperty(ref _isPresenting, value);
    }

    /// <summary>True during games: only the app is shown, never the content, and clicks pass through.</summary>
    public bool IsDiscreet
    {
        get => _isDiscreet;
        private set => SetProperty(ref _isDiscreet, value);
    }

    /// <summary>Raised when a notification starts, is replaced by the next one, or ends.</summary>
    public event Action? PresentationChanged;

    public static string DescribeState(NotificationServiceState state) => state switch
    {
        NotificationServiceState.Off => "Bildirimler kapalı. Ayarlar penceresinden açabilirsiniz.",
        NotificationServiceState.Starting => "Bildirimler açılıyor...",
        NotificationServiceState.AccessDenied =>
            "Windows izin vermedi. Windows Ayarları > Gizlilik ve güvenlik > Bildirimler bölümünden izin verin.",
        NotificationServiceState.ReadFailed => "Bildirimler okunamıyor. Windows kendi bildirimlerini gösteriyor.",
        _ => "Bildirim yok"
    };

    /// <summary>Keeps the presented notification open while the pointer rests on it.</summary>
    public void SetHovered(bool hovered)
    {
        if (_isHovered == hovered)
        {
            return;
        }

        _isHovered = hovered;
        if (!IsPresenting)
        {
            return;
        }

        if (hovered)
        {
            _presentTimer.Stop();
        }
        else
        {
            _presentTimer.Start(AfterHoverDuration, PresentNext);
        }
    }

    private void OnUpdated(IReadOnlyList<NotificationEntry> all, IReadOnlyList<NotificationEntry> fresh)
    {
        if (_disposed)
        {
            return;
        }

        // A read may still contain what the user removed a moment ago.
        _removedIds.IntersectWith(all.Select(x => x.Id));
        SyncItems(all.Where(x => !_removedIds.Contains(x.Id)).ToArray());

        if (IsPresenting && Current is not null && all.All(x => x.Id != Current.Entry.Id))
        {
            // Already handled elsewhere, for example read inside the app.
            PresentNext();
        }

        if (fresh.Count == 0)
        {
            return;
        }

        foreach (var entry in fresh)
        {
            _queue.Enqueue(Items.FirstOrDefault(x => x.Entry == entry) ?? new NotificationItemViewModel(entry));
            if (_queue.Count > MaxQueued)
            {
                _queue.Dequeue();
            }
        }

        if (SoundEnabled)
        {
            _playSound();
        }

        if (!IsPresenting)
        {
            PresentNext();
        }
    }

    private void PresentNext()
    {
        _presentTimer.Stop();
        NotificationItemViewModel? next = null;
        while (next is null && _queue.TryDequeue(out var candidate))
        {
            next = Items.Contains(candidate) ? candidate : null;
        }

        if (next is null)
        {
            if (IsPresenting)
            {
                IsPresenting = false;
                PresentationChanged?.Invoke();
            }

            return;
        }

        IsDiscreet = _isPlayingGame();
        Current = next;
        IsPresenting = true;
        PresentationChanged?.Invoke();

        if (!_isHovered || IsDiscreet)
        {
            var duration = IsDiscreet ? DiscreetDuration : _queue.Count > 0 ? QueuedDuration : NormalDuration;
            _presentTimer.Start(duration, PresentNext);
        }
    }

    private void OpenItem(NotificationItemViewModel? item)
    {
        if (item is null)
        {
            return;
        }

        try
        {
            if (item.Entry.AppId.Length == 0)
            {
                throw new InvalidOperationException("Unknown app.");
            }

            using var process = Process.Start(
                new ProcessStartInfo($@"shell:AppsFolder\{item.Entry.AppId}") { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[NotificationsViewModel] Open failed: {ex.Message}");
            StatusMessage = "Uygulama açılamadı";
            _statusTimer.Start(StatusDuration, () => StatusMessage = string.Empty);
            return;
        }

        Remove([item]);
    }

    private void Remove(IReadOnlyCollection<NotificationItemViewModel> items)
    {
        if (items.Count == 0)
        {
            return;
        }

        foreach (var item in items)
        {
            _removedIds.Add(item.Entry.Id);
            Items.Remove(item);
        }

        _service.Remove(items.Select(x => x.Entry.Id));
        NotifyItemsChanged();
        if (IsPresenting && Current is not null && items.Contains(Current))
        {
            PresentNext();
        }
    }

    private void SyncItems(IReadOnlyList<NotificationEntry> entries)
    {
        var existing = Items.ToDictionary(x => x.Entry);
        Items.Clear();
        foreach (var entry in entries.Reverse())
        {
            Items.Add(existing.TryGetValue(entry, out var item) ? item : new NotificationItemViewModel(entry));
        }

        NotifyItemsChanged();
    }

    private void NotifyItemsChanged()
    {
        OnPropertyChanged(nameof(HasItems));
        OnPropertyChanged(nameof(ItemCountText));
        ClearCommand.RaiseCanExecuteChanged();
    }

    private void OnServiceStateChanged(NotificationServiceState _) => OnPropertyChanged(nameof(EmptyText));

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _service.Updated -= OnUpdated;
        _service.StateChanged -= OnServiceStateChanged;
        _presentTimer.Dispose();
        _statusTimer.Dispose();
    }
}
