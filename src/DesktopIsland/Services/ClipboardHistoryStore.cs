using System.Windows.Media.Imaging;

namespace DesktopIsland.Services;

public enum ClipboardEntryKind
{
    Text,
    Image
}

public sealed record ClipboardEntry(
    Guid Id,
    ClipboardEntryKind Kind,
    string ContentHash,
    string? Text,
    string PreviewText,
    byte[]? ImagePngBytes,
    BitmapSource? Thumbnail,
    DateTimeOffset CapturedAt,
    bool IsPinned = false);

/// <summary>
/// Pure in-memory clipboard history store:
/// - Caps at 20 items (evicting oldest unpinned first)
/// - Deduplicates consecutive identical entries
/// - Suppresses self-triggered re-copies
/// </summary>
public sealed class ClipboardHistoryStore
{
    public const int MaxItems = 20;
    public const long DefaultMaxImageBytes = 12 * 1024 * 1024; // 12 MB total cap across cached clipboard PNGs

    private readonly List<ClipboardEntry> _items = new(MaxItems);
    private readonly int _maxItems;
    private readonly long _maxImageBytes;
    private string? _lastCapturedHash;
    private string? _suppressedSelfCopyHash;

    public ClipboardHistoryStore(int maxItems = MaxItems, long maxImageBytes = DefaultMaxImageBytes)
    {
        _maxItems = Math.Max(1, maxItems);
        _maxImageBytes = Math.Max(1, maxImageBytes);
    }

    public IReadOnlyList<ClipboardEntry> Items => _items;
    public long TotalImageBytes => _items.Sum(static item => (long)(item.ImagePngBytes?.Length ?? 0));

    public void MarkSelfCopy(string contentHash)
    {
        _suppressedSelfCopyHash = contentHash;
    }

    public bool TryAdd(ClipboardEntry entry)
    {
        if (!string.IsNullOrEmpty(_suppressedSelfCopyHash)
            && string.Equals(_suppressedSelfCopyHash, entry.ContentHash, StringComparison.Ordinal))
        {
            _suppressedSelfCopyHash = null;
            return false;
        }

        // Clear stale self-copy suppression if user copied something different.
        _suppressedSelfCopyHash = null;

        // Deduplicate consecutive identical captures.
        if (string.Equals(_lastCapturedHash, entry.ContentHash, StringComparison.Ordinal)
            && _items.Count > 0
            && string.Equals(_items[0].ContentHash, entry.ContentHash, StringComparison.Ordinal))
        {
            return false;
        }

        _lastCapturedHash = entry.ContentHash;
        _items.Insert(0, entry);
        EnforceCap();
        return true;
    }

    public bool TogglePin(Guid id)
    {
        var idx = _items.FindIndex(x => x.Id == id);
        if (idx < 0)
        {
            return false;
        }

        _items[idx] = _items[idx] with { IsPinned = !_items[idx].IsPinned };
        return true;
    }

    public bool Delete(Guid id)
    {
        var idx = _items.FindIndex(x => x.Id == id);
        if (idx < 0)
        {
            return false;
        }

        _items.RemoveAt(idx);
        _lastCapturedHash = _items.Count > 0 ? _items[0].ContentHash : null;
        return true;
    }

    public int ClearUnpinned()
    {
        var removed = _items.RemoveAll(x => !x.IsPinned);
        _lastCapturedHash = _items.Count > 0 ? _items[0].ContentHash : null;
        return removed;
    }

    public void ClearAll()
    {
        _items.Clear();
        _lastCapturedHash = null;
        _suppressedSelfCopyHash = null;
    }

    public ClipboardEntry? FindById(Guid id) => _items.FirstOrDefault(x => x.Id == id);

    private void EnforceCap()
    {
        while (_items.Count > _maxItems)
        {
            // Evict oldest unpinned item first; fall back to oldest overall only if every item is pinned.
            var evictIndex = _items.FindLastIndex(x => !x.IsPinned);
            if (evictIndex < 0)
            {
                evictIndex = _items.Count - 1;
            }

            _items.RemoveAt(evictIndex);
        }

        // Enforce total image memory budget to keep RAM < 80 MB over long sessions.
        while (TotalImageBytes > _maxImageBytes && _items.Count > 1)
        {
            var evictIndex = _items.FindLastIndex(
                _items.Count - 1,
                _items.Count - 1,
                x => x.Kind == ClipboardEntryKind.Image && !x.IsPinned);

            if (evictIndex <= 0)
            {
                evictIndex = _items.FindLastIndex(
                    _items.Count - 1,
                    _items.Count - 1,
                    x => x.Kind == ClipboardEntryKind.Image);
            }

            if (evictIndex <= 0)
            {
                break;
            }

            _items.RemoveAt(evictIndex);
        }
    }
}
