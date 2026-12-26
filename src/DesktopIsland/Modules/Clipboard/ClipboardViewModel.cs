using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows.Input;
using System.Windows.Threading;
using DesktopIsland.Core;
using DesktopIsland.Services;

namespace DesktopIsland.Modules.Clipboard;

public sealed class ClipboardViewModel : ObservableObject, IDisposable
{
    private static readonly TimeSpan CopiedFeedbackDuration = TimeSpan.FromMilliseconds(1200);

    private readonly ClipboardService _clipboardService;
    private readonly Dispatcher _dispatcher;
    private readonly IDebounceTimer _statusTimer;

    private string _statusMessage = string.Empty;
    private bool _isShelfVisible;
    private bool _disposed;

    public ClipboardViewModel(ClipboardService clipboardService, FileShelfService shelfService, Dispatcher dispatcher)
    {
        _clipboardService = clipboardService;
        _dispatcher = dispatcher;
        _statusTimer = new DispatcherDebounceTimer(dispatcher);

        Items = new ObservableCollection<ClipboardItemViewModel>();
        Shelf = new ShelfViewModel(shelfService, dispatcher);
        Shelf.PropertyChanged += OnShelfPropertyChanged;
        ShowHistoryCommand = new RelayCommand(() => IsShelfVisible = false);
        ShowShelfCommand = new RelayCommand(ShowShelf);

        CopyItemCommand = new RelayCommand<Guid>(OnCopyItem);
        TogglePinCommand = new RelayCommand<Guid>(id => _clipboardService.TogglePin(id));
        DeleteItemCommand = new RelayCommand<Guid>(id => _clipboardService.Delete(id));
        ClearUnpinnedCommand = new RelayCommand(
            () => _clipboardService.ClearUnpinned(),
            () => HasUnpinnedItems);

        ApplySnapshot(_clipboardService.GetSnapshot());
        _clipboardService.HistoryChanged += OnHistoryChanged;
    }

    public ObservableCollection<ClipboardItemViewModel> Items { get; }

    public ShelfViewModel Shelf { get; }

    public ICommand ShowHistoryCommand { get; }
    public ICommand ShowShelfCommand { get; }
    public ICommand CopyItemCommand { get; }
    public ICommand TogglePinCommand { get; }
    public ICommand DeleteItemCommand { get; }
    public RelayCommand ClearUnpinnedCommand { get; }

    public bool HasItems => Items.Count > 0;
    public bool HasUnpinnedItems => Items.Any(x => !x.IsPinned);
    public string ItemCountText => $"{Items.Count} / {ClipboardHistoryStore.MaxItems}";

    public string StatusMessage
    {
        get => _statusMessage;
        private set
        {
            if (SetProperty(ref _statusMessage, value))
            {
                OnPropertyChanged(nameof(ActiveStatusMessage));
            }
        }
    }

    public bool IsShelfVisible
    {
        get => _isShelfVisible;
        private set
        {
            if (SetProperty(ref _isShelfVisible, value))
            {
                OnPropertyChanged(nameof(IsHistoryVisible));
                OnPropertyChanged(nameof(ActiveCountText));
                OnPropertyChanged(nameof(ActiveStatusMessage));
            }
        }
    }

    public bool IsHistoryVisible => !IsShelfVisible;
    public string ActiveCountText => IsShelfVisible ? Shelf.ItemCountText : ItemCountText;
    public string ActiveStatusMessage => IsShelfVisible ? Shelf.StatusMessage : StatusMessage;

    public void ShowShelf() => IsShelfVisible = true;

    private void OnShelfPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(ShelfViewModel.ItemCountText):
                OnPropertyChanged(nameof(ActiveCountText));
                break;
            case nameof(ShelfViewModel.StatusMessage):
                OnPropertyChanged(nameof(ActiveStatusMessage));
                break;
        }
    }

    private void OnCopyItem(Guid id)
    {
        if (id == Guid.Empty)
        {
            return;
        }

        if (_clipboardService.CopyToClipboard(id))
        {
            StatusMessage = "Kopyalandı";
            _statusTimer.Start(CopiedFeedbackDuration, () =>
            {
                if (!_disposed)
                {
                    StatusMessage = string.Empty;
                }
            });
        }
    }

    private void OnHistoryChanged(IReadOnlyList<ClipboardEntry> entries)
    {
        if (_disposed)
        {
            return;
        }

        if (_dispatcher.CheckAccess())
        {
            ApplySnapshot(entries);
        }
        else
        {
            _dispatcher.BeginInvoke(() =>
            {
                if (!_disposed)
                {
                    ApplySnapshot(entries);
                }
            });
        }
    }

    private void ApplySnapshot(IReadOnlyList<ClipboardEntry> entries)
    {
        Items.Clear();
        foreach (var entry in entries)
        {
            Items.Add(new ClipboardItemViewModel(entry));
        }

        OnPropertyChanged(nameof(HasItems));
        OnPropertyChanged(nameof(HasUnpinnedItems));
        OnPropertyChanged(nameof(ItemCountText));
        OnPropertyChanged(nameof(ActiveCountText));
        ClearUnpinnedCommand.RaiseCanExecuteChanged();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _clipboardService.HistoryChanged -= OnHistoryChanged;
        _statusTimer.Dispose();
        Shelf.PropertyChanged -= OnShelfPropertyChanged;
        Shelf.Dispose();
    }
}
