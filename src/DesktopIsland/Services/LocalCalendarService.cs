using System.Diagnostics;
using System.IO;
using System.Text.Json;

namespace DesktopIsland.Services;

/// <summary>Wall-clock times on purpose: an event stays at 09:00 even if the time zone changes.</summary>
public sealed record LocalCalendarEntry(Guid Id, string Title, DateOnly Date, TimeOnly Start, TimeOnly End);

/// <summary>
/// Calendar that needs no account or network. Events live in %AppData%\DesktopIsland\calendar.json.
/// </summary>
public sealed class LocalCalendarService
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    private readonly string _filePath;
    private List<LocalCalendarEntry> _entries;

    public LocalCalendarService(string? filePath = null)
    {
        _filePath = filePath ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "DesktopIsland",
            "calendar.json");
        _entries = Load();
    }

    /// <summary>Events from <paramref name="first"/> up to and including <paramref name="last"/>, in order.</summary>
    public IReadOnlyList<CalendarEventInfo> GetEvents(DateOnly first, DateOnly last) => _entries
        .Where(x => x.Date >= first && x.Date <= last)
        .OrderBy(x => x.Date)
        .ThenBy(x => x.Start)
        .Select(ToEventInfo)
        .ToArray();

    /// <summary>Throws when the event cannot be saved, so the user never believes in a lost event.</summary>
    public void Add(string title, DateOnly date, TimeOnly start, TimeOnly end)
    {
        if (string.IsNullOrWhiteSpace(title))
        {
            throw new ArgumentException("Etkinlik başlığı gerekli.", nameof(title));
        }

        if (end <= start)
        {
            throw new ArgumentException("Bitiş saati başlangıçtan sonra olmalı.", nameof(end));
        }

        Commit([.. _entries, new LocalCalendarEntry(Guid.NewGuid(), title.Trim(), date, start, end)]);
    }

    public bool Remove(string id)
    {
        if (!Guid.TryParse(id, out var parsed) || _entries.All(x => x.Id != parsed))
        {
            return false;
        }

        Commit(_entries.Where(x => x.Id != parsed).ToList());
        return true;
    }

    private void Commit(List<LocalCalendarEntry> next)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_filePath)!);
        var tempPath = _filePath + ".tmp";
        File.WriteAllText(tempPath, JsonSerializer.Serialize(next, JsonOptions));
        File.Move(tempPath, _filePath, overwrite: true);
        _entries = next;
    }

    private List<LocalCalendarEntry> Load()
    {
        if (!File.Exists(_filePath))
        {
            return new List<LocalCalendarEntry>();
        }

        try
        {
            var loaded = JsonSerializer.Deserialize<List<LocalCalendarEntry?>>(File.ReadAllText(_filePath), JsonOptions);
            return (loaded ?? new List<LocalCalendarEntry?>())
                .OfType<LocalCalendarEntry>()
                .Where(x => x.Id != Guid.Empty && !string.IsNullOrWhiteSpace(x.Title))
                .DistinctBy(x => x.Id)
                .ToList();
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[LocalCalendarService] Load failed: {ex.Message}");
            KeepUnreadableFile();
            return new List<LocalCalendarEntry>();
        }
    }

    // The next save would otherwise overwrite events that might still be recoverable by hand.
    private void KeepUnreadableFile()
    {
        try
        {
            File.Copy(_filePath, _filePath + ".bak", overwrite: true);
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[LocalCalendarService] Backup failed: {ex.Message}");
        }
    }

    private static CalendarEventInfo ToEventInfo(LocalCalendarEntry entry)
    {
        var start = entry.Date.ToDateTime(entry.Start);
        var end = entry.Date.ToDateTime(entry.End);
        return new CalendarEventInfo(
            entry.Id.ToString("N"),
            entry.Title,
            new DateTimeOffset(start, TimeZoneInfo.Local.GetUtcOffset(start)),
            new DateTimeOffset(end, TimeZoneInfo.Local.GetUtcOffset(end)),
            IsAllDay: false);
    }
}
