using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Windows.Input;
using System.Windows.Threading;
using DesktopIsland.Core;
using DesktopIsland.Services;

namespace DesktopIsland.Modules.Clipboard;

public sealed class ShelfViewModel : ObservableObject, IDisposable
{
    private static readonly TimeSpan StatusDuration = TimeSpan.FromMilliseconds(1800);

    private readonly FileShelfService _shelfService;
    private readonly Dispatcher _dispatcher;
    private readonly IDebounceTimer _statusTimer;

    private string _statusMessage = string.Empty;
    private bool _isDropTarget;
    private bool _disposed;

    public ShelfViewModel(FileShelfService shelfService, Dispatcher dispatcher)
    {
        _shelfService = shelfService;
        _dispatcher = dispatcher;
        _statusTimer = new DispatcherDebounceTimer(dispatcher);

        OpenItemCommand = new RelayCommand<ShelfItemViewModel>(OpenItem);
        RemoveItemCommand = new RelayCommand<Guid>(id => _shelfService.Remove(id));
        ClearCommand = new RelayCommand(_shelfService.Clear, () => HasItems);

        SyncItems();
        _shelfService.Changed += OnShelfChanged;
    }

    public ObservableCollection<ShelfItemViewModel> Items { get; } = new();

    public ICommand OpenItemCommand { get; }
    public ICommand RemoveItemCommand { get; }
    public RelayCommand ClearCommand { get; }

    public bool HasItems => Items.Count > 0;
    public string ItemCountText => $"{Items.Count} / {FileShelfService.MaxItems}";

    /// <summary>True while files from another application hover over the island.</summary>
    public bool IsDropTarget
    {
        get => _isDropTarget;
        set
        {
            if (SetProperty(ref _isDropTarget, value))
            {
                OnPropertyChanged(nameof(EmptyText));
            }
        }
    }

    /// <summary>True while a shelf item is being dragged out, so the island does not treat it as a new drop.</summary>
    public bool IsDraggingOut { get; set; }

    public string EmptyText => IsDropTarget ? "Rafa eklemek için bırakın" : "Dosyaları buraya sürükleyip bırakın";

    public string StatusMessage
    {
        get => _statusMessage;
        private set => SetProperty(ref _statusMessage, value);
    }

    public void AddFiles(IEnumerable<string> paths)
    {
        var result = _shelfService.AddPaths(paths);
        ShowStatus(result switch
        {
            { IsFull: true } => $"Raf dolu, {result.Rejected} öğe eklenmedi",
            { Rejected: > 0 } => $"{result.Rejected} öğe eklenemedi",
            { Added: > 0 } => $"{result.Added} öğe eklendi",
            { AlreadyShelved: > 0 } => "Zaten rafta",
            _ => string.Empty
        });
    }

    /// <summary>Re-checks sizes and missing files off the UI thread (network paths may be slow).</summary>
    public void RefreshStatus()
    {
        if (_disposed || Items.Count == 0)
        {
            return;
        }

        var items = Items.ToArray();
        _ = Task.Run(() =>
        {
            foreach (var item in items)
            {
                var size = ShelfItemViewModel.Probe(item.Path, item.IsDirectory);
                _dispatcher.BeginInvoke(DispatcherPriority.Background, () => item.ApplyProbe(size));
            }
        });
    }

    private void OpenItem(ShelfItemViewModel? item)
    {
        if (item is null)
        {
            return;
        }

        try
        {
            using var process = Process.Start(new ProcessStartInfo(item.Path) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[ShelfViewModel] Open failed: {ex.Message}");
            ShowStatus("Açılamadı");
            RefreshStatus();
        }
    }

    private void ShowStatus(string message)
    {
        StatusMessage = message;
        _statusTimer.Start(StatusDuration, () => StatusMessage = string.Empty);
    }

    private void OnShelfChanged()
    {
        if (!_disposed)
        {
            SyncItems();
        }
    }

    private void SyncItems()
    {
        var existing = Items.ToDictionary(x => x.Id);
        Items.Clear();
        foreach (var entry in _shelfService.Items)
        {
            Items.Add(existing.TryGetValue(entry.Id, out var item) ? item : new ShelfItemViewModel(entry));
        }

        OnPropertyChanged(nameof(HasItems));
        OnPropertyChanged(nameof(ItemCountText));
        ClearCommand.RaiseCanExecuteChanged();
        RefreshStatus();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _shelfService.Changed -= OnShelfChanged;
        _statusTimer.Dispose();
    }
}
