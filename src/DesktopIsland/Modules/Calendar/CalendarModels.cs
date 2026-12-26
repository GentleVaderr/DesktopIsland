using DesktopIsland.Core;

namespace DesktopIsland.Modules.Calendar;

public sealed class CalendarDayCell : ObservableObject
{
    private bool _isSelected;
    private bool _hasEvents;

    public CalendarDayCell(DateOnly date, bool isCurrentMonth, bool isToday)
    {
        Date = date;
        IsCurrentMonth = isCurrentMonth;
        IsToday = isToday;
    }

    public DateOnly Date { get; }
    public string DayNumberText => Date.Day.ToString();
    public bool IsCurrentMonth { get; }
    public bool IsToday { get; }

    public bool IsSelected
    {
        get => _isSelected;
        set => SetProperty(ref _isSelected, value);
    }

    public bool HasEvents
    {
        get => _hasEvents;
        set => SetProperty(ref _hasEvents, value);
    }
}

public sealed record CalendarAgendaItem(string Id, string Title, string TimeRangeText, bool IsAllDay, bool CanRemove);
