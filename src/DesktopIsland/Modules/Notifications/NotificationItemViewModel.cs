using System.Windows.Media;
using DesktopIsland.Services;

namespace DesktopIsland.Modules.Notifications;

public sealed class NotificationItemViewModel
{
    public NotificationItemViewModel(NotificationEntry entry)
    {
        Entry = entry;
        TimeText = entry.CreatedAt.ToLocalTime() is var local && local.Date == DateTime.Today
            ? local.ToString("HH:mm")
            : local.ToString("dd.MM HH:mm");
    }

    public NotificationEntry Entry { get; }
    public string AppName => Entry.AppName;
    public string Title => Entry.Title;
    public string Body => Entry.Body;
    public bool HasBody => Entry.Body.Length > 0;
    public string SingleLineText => HasBody ? $"{Title}: {Body.ReplaceLineEndings(" ")}" : Title;
    public string TimeText { get; }
    public ImageSource? Icon => Entry.Icon;
    public bool HasIcon => Entry.Icon is not null;
    public string Initial => AppName[..1].ToUpperInvariant();
}
