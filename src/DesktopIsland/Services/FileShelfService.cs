using System.Diagnostics;
using System.IO;
using System.Text.Json;

namespace DesktopIsland.Services;

public sealed record ShelfEntry(Guid Id, string Path, bool IsDirectory);

/// <summary>Outcome of a drop: newly added, already shelved (moved to top), and rejected (missing or shelf full).</summary>
public sealed record ShelfAddResult(int Added, int AlreadyShelved, int Rejected, bool IsFull);

/// <summary>
/// Holds references (paths only) to dropped files and folders and persists them to
/// %AppData%\DesktopIsland\shelf.json. Never copies, moves or deletes the files themselves.
/// </summary>
public sealed class FileShelfService
{
    public const int MaxItems = 50;

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    private readonly string _filePath;
    private readonly List<ShelfEntry> _items;

    public FileShelfService(string? filePath = null)
    {
        _filePath = filePath ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "DesktopIsland",
            "shelf.json");
        _items = Load();
    }

    /// <summary>Newest first.</summary>
    public IReadOnlyList<ShelfEntry> Items => _items.ToArray();

    public event Action? Changed;

    public ShelfAddResult AddPaths(IEnumerable<string> paths)
    {
        var added = 0;
        var alreadyShelved = 0;
        var rejected = 0;
        var isFull = false;
        var insertAt = 0;

        foreach (var rawPath in paths)
        {
            if (!TryResolve(rawPath, out var path, out var isDirectory))
            {
                rejected++;
                continue;
            }

            var existingIndex = _items.FindIndex(x => string.Equals(x.Path, path, StringComparison.OrdinalIgnoreCase));
            if (existingIndex >= 0)
            {
                alreadyShelved++;
                if (existingIndex >= insertAt)
                {
                    var existing = _items[existingIndex];
                    _items.RemoveAt(existingIndex);
                    _items.Insert(insertAt++, existing);
                }

                continue;
            }

            // Reject instead of silently evicting something the user parked here.
            if (_items.Count >= MaxItems)
            {
                rejected++;
                isFull = true;
                continue;
            }

            _items.Insert(insertAt++, new ShelfEntry(Guid.NewGuid(), path, isDirectory));
            added++;
        }

        if (added > 0 || alreadyShelved > 0)
        {
            SaveAndNotify();
        }

        return new ShelfAddResult(added, alreadyShelved, rejected, isFull);
    }

    public bool Remove(Guid id)
    {
        if (_items.RemoveAll(x => x.Id == id) == 0)
        {
            return false;
        }

        SaveAndNotify();
        return true;
    }

    public void Clear()
    {
        if (_items.Count == 0)
        {
            return;
        }

        _items.Clear();
        SaveAndNotify();
    }

    private static bool TryResolve(string? rawPath, out string path, out bool isDirectory)
    {
        path = string.Empty;
        isDirectory = false;

        if (string.IsNullOrWhiteSpace(rawPath))
        {
            return false;
        }

        try
        {
            path = Path.TrimEndingDirectorySeparator(Path.GetFullPath(rawPath));
            isDirectory = File.GetAttributes(path).HasFlag(FileAttributes.Directory);
            return true;
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[FileShelfService] Cannot shelve path: {ex.Message}");
            return false;
        }
    }

    private List<ShelfEntry> Load()
    {
        try
        {
            if (!File.Exists(_filePath))
            {
                return new List<ShelfEntry>();
            }

            var loaded = JsonSerializer.Deserialize<List<ShelfEntry?>>(File.ReadAllText(_filePath), JsonOptions);
            return (loaded ?? new List<ShelfEntry?>())
                .OfType<ShelfEntry>()
                .Where(x => x.Id != Guid.Empty && !string.IsNullOrWhiteSpace(x.Path))
                .DistinctBy(x => x.Path, StringComparer.OrdinalIgnoreCase)
                .Take(MaxItems)
                .ToList();
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[FileShelfService] Load failed: {ex.Message}");
            return new List<ShelfEntry>();
        }
    }

    private void SaveAndNotify()
    {
        try
        {
            var directory = Path.GetDirectoryName(_filePath);
            if (!string.IsNullOrWhiteSpace(directory))
            {
                Directory.CreateDirectory(directory);
            }

            var tempPath = _filePath + ".tmp";
            File.WriteAllText(tempPath, JsonSerializer.Serialize(_items, JsonOptions));
            File.Move(tempPath, _filePath, overwrite: true);
        }
        catch (Exception ex)
        {
            // The shelf keeps working in memory when the profile folder is not writable.
            Debug.WriteLine($"[FileShelfService] Save failed: {ex.Message}");
        }

        Changed?.Invoke();
    }
}
