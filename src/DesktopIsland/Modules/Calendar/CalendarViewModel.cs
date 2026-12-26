using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows.Input;
using System.Windows.Threading;
using DesktopIsland.Core;
using DesktopIsland.Services;

namespace DesktopIsland.Modules.Calendar;

/// <summary>Shows the local calendar, or Google Calendar when the user has chosen it in the settings.</summary>
public sealed class CalendarViewModel : ObservableObject, IDisposable
{
    private static readonly CultureInfo TurkishCulture = CultureInfo.GetCultureInfo("tr-TR");

    private readonly GoogleCalendarService _service;
    private readonly LocalCalendarService _localCalendar;
    private readonly Dispatcher _dispatcher;

    private DateOnly _displayedMonth;
    private DateOnly _selectedDate;
    private IReadOnlyList<CalendarEventInfo> _monthEvents = Array.Empty<CalendarEventInfo>();
    private CalendarConnectionState _connectionState;
    private string _statusMessage;
    private bool _useGoogle;
    private bool _isBusy;
    private bool _isQuickAddOpen;
    private string _quickAddTitle = string.Empty;
    private string _quickAddDate = string.Empty;
    private string _quickAddStart = "09:00";
    private string _quickAddEnd = "10:00";
    private string _quickAddFeedback = string.Empty;
    private bool _disposed;

    public CalendarViewModel(GoogleCalendarService service, LocalCalendarService localCalendar, Dispatcher dispatcher)
    {
        _service = service;
        _localCalendar = localCalendar;
        _dispatcher = dispatcher;

        var today = DateOnly.FromDateTime(DateTime.Today);
        _selectedDate = today;
        _displayedMonth = new DateOnly(today.Year, today.Month, 1);
        _connectionState = _service.State;
        _statusMessage = _service.StatusMessage;

        ConnectCommand = new RelayCommand(() => _ = ConnectAsync(), () => _service.IsConfigured && !IsConnecting && !IsBusy);
        CancelConnectCommand = new RelayCommand(_service.CancelConnect, () => IsConnecting);
        RefreshCommand = new RelayCommand(() => _ = LoadMonthEventsAsync(), () => IsConnected && !IsBusy);
        PreviousMonthCommand = new RelayCommand(() => ChangeMonth(-1));
        NextMonthCommand = new RelayCommand(() => ChangeMonth(1));
        SelectDateCommand = new RelayCommand<DateOnly>(SelectDate);
        ToggleQuickAddCommand = new RelayCommand(ToggleQuickAdd, () => IsConnected);
        SubmitQuickAddCommand = new RelayCommand(() => _ = SubmitQuickAddAsync(), () => IsConnected && !IsBusy);
        CancelQuickAddCommand = new RelayCommand(() => IsQuickAddOpen = false);
        RemoveEventCommand = new RelayCommand<string>(RemoveLocalEvent);

        _service.StateChanged += OnServiceStateChanged;
        RebuildMonthGrid();
        _ = LoadMonthEventsAsync();
    }

    public ObservableCollection<CalendarDayCell> DayCells { get; } = new();
    public ObservableCollection<CalendarAgendaItem> SelectedDayEvents { get; } = new();

    public RelayCommand ConnectCommand { get; }
    public RelayCommand CancelConnectCommand { get; }
    public RelayCommand RefreshCommand { get; }
    public ICommand PreviousMonthCommand { get; }
    public ICommand NextMonthCommand { get; }
    public ICommand SelectDateCommand { get; }
    public RelayCommand ToggleQuickAddCommand { get; }
    public RelayCommand SubmitQuickAddCommand { get; }
    public ICommand CancelQuickAddCommand { get; }
    public ICommand RemoveEventCommand { get; }

    public bool UsesGoogle => _useGoogle;

    /// <summary>The local calendar is always available; Google only while signed in.</summary>
    public bool IsConnected => !_useGoogle || _connectionState == CalendarConnectionState.Connected;
    public bool IsConnecting => _useGoogle && _connectionState == CalendarConnectionState.Connecting;
    public bool IsDisconnectedView => !IsConnected && !IsConnecting;
    public bool IsNotConnected => !IsConnected;
    public bool IsConfigured => _service.IsConfigured;
    public string ConnectedAccountLabel => !_useGoogle ? "Yerel takvim"
        : string.IsNullOrWhiteSpace(_service.ConnectedAccount) ? "Bağlı"
        : _service.ConnectedAccount!;

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (SetProperty(ref _isBusy, value))
            {
                RaiseCommandStates();
            }
        }
    }

    public string StatusMessage
    {
        get => _statusMessage;
        private set => SetProperty(ref _statusMessage, value);
    }

    public string MonthHeaderText => _displayedMonth.ToString("MMMM yyyy", TurkishCulture);
    public string SelectedDateHeaderText => _selectedDate.ToString("ddd, d MMM", TurkishCulture);
    public bool HasSelectedDayEvents => SelectedDayEvents.Count > 0;

    public bool IsQuickAddOpen
    {
        get => _isQuickAddOpen;
        private set
        {
            if (SetProperty(ref _isQuickAddOpen, value))
            {
                OnPropertyChanged(nameof(IsAgendaVisible));
                if (!value)
                {
                    QuickAddFeedback = string.Empty;
                }
            }
        }
    }

    public bool IsAgendaVisible => !IsQuickAddOpen;

    public string QuickAddTitle
    {
        get => _quickAddTitle;
        set => SetProperty(ref _quickAddTitle, value);
    }

    public string QuickAddDate
    {
        get => _quickAddDate;
        set => SetProperty(ref _quickAddDate, value);
    }

    public string QuickAddStart
    {
        get => _quickAddStart;
        set => SetProperty(ref _quickAddStart, value);
    }

    public string QuickAddEnd
    {
        get => _quickAddEnd;
        set => SetProperty(ref _quickAddEnd, value);
    }

    public string QuickAddFeedback
    {
        get => _quickAddFeedback;
        private set
        {
            if (SetProperty(ref _quickAddFeedback, value))
            {
                OnPropertyChanged(nameof(HasQuickAddFeedback));
            }
        }
    }

    public bool HasQuickAddFeedback => !string.IsNullOrEmpty(_quickAddFeedback);

    /// <summary>Switches between the two calendars. Neither one is changed or deleted by switching.</summary>
    public void SetUseGoogle(bool useGoogle)
    {
        if (_disposed || _useGoogle == useGoogle)
        {
            return;
        }

        _useGoogle = useGoogle;
        _connectionState = _service.State;
        StatusMessage = _service.StatusMessage;
        IsQuickAddOpen = false;
        NotifySourceChanged();
        ClearEvents();

        if (useGoogle)
        {
            _ = RestoreGoogleSessionAsync();
        }
        else
        {
            _service.CancelConnect();
        }

        if (IsConnected)
        {
            _ = LoadMonthEventsAsync();
        }
    }

    private async Task RestoreGoogleSessionAsync()
    {

        try
        {
            await _service.TryRestoreSessionAsync().ConfigureAwait(false);
        }
        catch
        {
            // Startup restore must remain completely silent on failure.
        }
    }

    private async Task ConnectAsync()
    {
        if (IsConnecting || IsBusy)
        {
            return;
        }

        await _service.ConnectAsync().ConfigureAwait(true);
    }

    private async Task LoadMonthEventsAsync()
    {
        if (_disposed || !IsConnected || IsBusy)
        {
            return;
        }

        if (!_useGoogle)
        {
            var first = GetGridStartDate(_displayedMonth);
            ShowEvents(_localCalendar.GetEvents(first, first.AddDays(41)));
            return;
        }

        var month = _displayedMonth;
        IsBusy = true;
        try
        {
            var gridStart = GetGridStartDate(_displayedMonth);
            var gridEnd = gridStart.AddDays(42);
            var zone = TimeZoneInfo.Local;
            var startDt = gridStart.ToDateTime(TimeOnly.MinValue);
            var endDt = gridEnd.ToDateTime(TimeOnly.MinValue);

            var events = await _service.GetEventsAsync(
                new DateTimeOffset(startDt, zone.GetUtcOffset(startDt)),
                new DateTimeOffset(endDt, zone.GetUtcOffset(endDt))).ConfigureAwait(true);

            if (_useGoogle && month == _displayedMonth)
            {
                ShowEvents(events);
            }
        }
        catch (Exception ex)
        {
            if (_useGoogle)
            {
                StatusMessage = $"Senkronizasyon hatası: {ex.Message}";
            }
        }
        finally
        {
            IsBusy = false;
        }

        // The user moved on while the request was running.
        if (!_useGoogle || month != _displayedMonth)
        {
            await LoadMonthEventsAsync().ConfigureAwait(true);
        }
    }

    private void ShowEvents(IReadOnlyList<CalendarEventInfo> events)
    {
        _monthEvents = events;
        UpdateEventMarkers();
        RebuildSelectedDayAgenda();
        StatusMessage = $"{events.Count} etkinlik";
    }

    private void ClearEvents()
    {
        _monthEvents = Array.Empty<CalendarEventInfo>();
        UpdateEventMarkers();
        RebuildSelectedDayAgenda();
    }

    private void RemoveLocalEvent(string? id)
    {
        if (_useGoogle || id is null)
        {
            return;
        }

        try
        {
            _localCalendar.Remove(id);
            _ = LoadMonthEventsAsync();
        }
        catch (Exception)
        {
            StatusMessage = "Silinemedi";
        }
    }

    private void ChangeMonth(int deltaMonths)
    {
        _displayedMonth = _displayedMonth.AddMonths(deltaMonths);
        OnPropertyChanged(nameof(MonthHeaderText));
        RebuildMonthGrid();

        if (IsConnected)
        {
            _ = LoadMonthEventsAsync();
        }
    }

    private void SelectDate(DateOnly date)
    {
        if (date == default)
        {
            return;
        }

        _selectedDate = date;
        if (date.Year != _displayedMonth.Year || date.Month != _displayedMonth.Month)
        {
            _displayedMonth = new DateOnly(date.Year, date.Month, 1);
            OnPropertyChanged(nameof(MonthHeaderText));
            RebuildMonthGrid();
            if (IsConnected)
            {
                _ = LoadMonthEventsAsync();
            }
        }
        else
        {
            foreach (var cell in DayCells)
            {
                cell.IsSelected = cell.Date == _selectedDate;
            }
        }

        OnPropertyChanged(nameof(SelectedDateHeaderText));
        RebuildSelectedDayAgenda();

        if (IsQuickAddOpen)
        {
            QuickAddDate = _selectedDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        }
    }

    private void ToggleQuickAdd()
    {
        if (!IsConnected)
        {
            return;
        }

        if (IsQuickAddOpen)
        {
            IsQuickAddOpen = false;
            return;
        }

        var nextHour = Math.Clamp(DateTime.Now.Hour + 1, 0, 22);
        QuickAddTitle = string.Empty;
        QuickAddDate = _selectedDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        QuickAddStart = $"{nextHour:D2}:00";
        QuickAddEnd = $"{Math.Min(nextHour + 1, 23):D2}:00";
        QuickAddFeedback = string.Empty;
        IsQuickAddOpen = true;
    }

    private async Task SubmitQuickAddAsync()
    {
        if (IsBusy || !IsConnected)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(QuickAddTitle))
        {
            QuickAddFeedback = "Etkinlik başlığı girin";
            return;
        }

        if (!DateOnly.TryParseExact(QuickAddDate.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
        {
            QuickAddFeedback = "Tarih YYYY-AA-GG olmalı";
            return;
        }

        if (!TimeOnly.TryParseExact(QuickAddStart.Trim(), new[] { "HH:mm", "H:mm" }, CultureInfo.InvariantCulture, DateTimeStyles.None, out var start))
        {
            QuickAddFeedback = "Başlangıç SS:dd olmalı";
            return;
        }

        if (!TimeOnly.TryParseExact(QuickAddEnd.Trim(), new[] { "HH:mm", "H:mm" }, CultureInfo.InvariantCulture, DateTimeStyles.None, out var end))
        {
            QuickAddFeedback = "Bitiş SS:dd olmalı";
            return;
        }

        if (end <= start)
        {
            QuickAddFeedback = "Bitiş başlangıçtan sonra olmalı";
            return;
        }

        IsBusy = true;
        QuickAddFeedback = "Kaydediliyor...";
        try
        {
            if (_useGoogle)
            {
                await _service.QuickAddEventAsync(QuickAddTitle.Trim(), date, start, end).ConfigureAwait(true);
            }
            else
            {
                _localCalendar.Add(QuickAddTitle, date, start, end);
            }

            IsQuickAddOpen = false;
            _selectedDate = date;
            if (date.Year != _displayedMonth.Year || date.Month != _displayedMonth.Month)
            {
                _displayedMonth = new DateOnly(date.Year, date.Month, 1);
                OnPropertyChanged(nameof(MonthHeaderText));
                RebuildMonthGrid();
            }

            OnPropertyChanged(nameof(SelectedDateHeaderText));
        }
        catch (Exception ex)
        {
            QuickAddFeedback = ex.Message.Length > 48 ? "Etkinlik eklenemedi" : ex.Message;
            return;
        }
        finally
        {
            IsBusy = false;
        }

        await LoadMonthEventsAsync().ConfigureAwait(true);
        StatusMessage = "Etkinlik eklendi";
    }

    private void RebuildMonthGrid()
    {
        DayCells.Clear();
        var today = DateOnly.FromDateTime(DateTime.Today);
        var start = GetGridStartDate(_displayedMonth);

        for (var i = 0; i < 42; i++)
        {
            var date = start.AddDays(i);
            var cell = new CalendarDayCell(
                date,
                isCurrentMonth: date.Month == _displayedMonth.Month && date.Year == _displayedMonth.Year,
                isToday: date == today)
            {
                IsSelected = date == _selectedDate
            };
            DayCells.Add(cell);
        }

        UpdateEventMarkers();
    }

    private void UpdateEventMarkers()
    {
        foreach (var cell in DayCells)
        {
            cell.HasEvents = _monthEvents.Any(e => e.OccursOnDate(cell.Date));
        }
    }

    private void RebuildSelectedDayAgenda()
    {
        SelectedDayEvents.Clear();
        foreach (var ev in _monthEvents.Where(e => e.OccursOnDate(_selectedDate)))
        {
            SelectedDayEvents.Add(new CalendarAgendaItem(ev.Id, ev.Title, ev.TimeRangeText, ev.IsAllDay, CanRemove: !_useGoogle));
        }

        OnPropertyChanged(nameof(HasSelectedDayEvents));
    }

    private static DateOnly GetGridStartDate(DateOnly firstOfMonth)
    {
        var offset = ((int)firstOfMonth.DayOfWeek + 6) % 7; // Pazartesi = 0 .. Pazar = 6
        return firstOfMonth.AddDays(-offset);
    }

    private void OnServiceStateChanged(CalendarConnectionState state, string message)
    {
        if (_disposed)
        {
            return;
        }

        void Apply()
        {
            var wasConnected = _connectionState == CalendarConnectionState.Connected;
            _connectionState = state;
            if (!_useGoogle)
            {
                return;
            }

            StatusMessage = message;
            NotifySourceChanged();

            if (state == CalendarConnectionState.Connected && !wasConnected)
            {
                _ = LoadMonthEventsAsync();
            }
            else if (state != CalendarConnectionState.Connected && wasConnected)
            {
                IsQuickAddOpen = false;
                ClearEvents();
            }
        }

        if (!_dispatcher.CheckAccess())
        {
            _dispatcher.BeginInvoke(Apply);
        }
        else
        {
            Apply();
        }
    }

    private void NotifySourceChanged()
    {
        OnPropertyChanged(nameof(UsesGoogle));
        OnPropertyChanged(nameof(IsConnected));
        OnPropertyChanged(nameof(IsConnecting));
        OnPropertyChanged(nameof(IsDisconnectedView));
        OnPropertyChanged(nameof(IsNotConnected));
        OnPropertyChanged(nameof(IsConfigured));
        OnPropertyChanged(nameof(ConnectedAccountLabel));
        RaiseCommandStates();
    }

    private void RaiseCommandStates()
    {
        ConnectCommand.RaiseCanExecuteChanged();
        CancelConnectCommand.RaiseCanExecuteChanged();
        RefreshCommand.RaiseCanExecuteChanged();
        ToggleQuickAddCommand.RaiseCanExecuteChanged();
        SubmitQuickAddCommand.RaiseCanExecuteChanged();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _service.StateChanged -= OnServiceStateChanged;
    }
}
