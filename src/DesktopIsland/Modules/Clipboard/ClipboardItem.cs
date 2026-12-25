using System.Windows.Media.Imaging;
using DesktopIsland.Core;
using DesktopIsland.Services;

namespace DesktopIsland.Modules.Clipboard;

public sealed class ClipboardItemViewModel : ObservableObject
{
    public ClipboardItemViewModel(ClipboardEntry entry)
    {
        Id = entry.Id;
        Kind = entry.Kind;
        PreviewText = entry.PreviewText;
        Thumbnail = entry.Thumbnail;
        IsPinned = entry.IsPinned;
        TimestampText = entry.CapturedAt.ToLocalTime().ToString("HH:mm");
    }

    public Guid Id { get; }
    public ClipboardEntryKind Kind { get; }
    public bool IsText => Kind == ClipboardEntryKind.Text;
    public bool IsImage => Kind == ClipboardEntryKind.Image;
    public string PreviewText { get; }
    public BitmapSource? Thumbnail { get; }
    public bool IsPinned { get; }
    public string TimestampText { get; }
}
