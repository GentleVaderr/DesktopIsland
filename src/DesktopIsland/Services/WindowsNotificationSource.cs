using System.Diagnostics;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Windows.ApplicationModel;
using Windows.UI.Notifications;
using Windows.UI.Notifications.Management;

namespace DesktopIsland.Services;

public sealed record NotificationEntry(
    uint Id,
    DateTimeOffset CreatedAt,
    string AppId,
    string AppName,
    string Title,
    string Body,
    ImageSource? Icon = null);

public interface INotificationSource
{
    /// <summary>Must be called on the UI thread: Windows may show a consent dialog.</summary>
    Task<bool> RequestAccessAsync();

    /// <summary>Current notifications, oldest first. Throws when Windows no longer allows access.</summary>
    Task<IReadOnlyList<NotificationEntry>> ReadAsync();

    void Remove(uint id);
}

/// <summary>Reads the Windows notification center. Contents stay in memory and are never written to disk.</summary>
public sealed class WindowsNotificationSource : INotificationSource
{
    private const int MaxTextLength = 600;

    private readonly Dictionary<string, ImageSource?> _icons = new(StringComparer.OrdinalIgnoreCase);
    private Dictionary<uint, NotificationEntry> _known = new();

    public async Task<bool> RequestAccessAsync()
    {
        var status = await UserNotificationListener.Current.RequestAccessAsync();
        return status == UserNotificationListenerAccessStatus.Allowed;
    }

    public async Task<IReadOnlyList<NotificationEntry>> ReadAsync()
    {
        var listener = UserNotificationListener.Current;
        if (listener.GetAccessStatus() != UserNotificationListenerAccessStatus.Allowed)
        {
            throw new UnauthorizedAccessException("Notification access was revoked.");
        }

        var notifications = await listener.GetNotificationsAsync(NotificationKinds.Toast).AsTask().ConfigureAwait(false);
        var next = new Dictionary<uint, NotificationEntry>(notifications.Count);
        foreach (var notification in notifications)
        {
            try
            {
                // Only new notifications pay for reading their text and icon.
                next[notification.Id] =
                    _known.TryGetValue(notification.Id, out var known) && known.CreatedAt == notification.CreationTime
                        ? known
                        : await ReadEntryAsync(notification).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                // One malformed or just-removed notification must not hide the others.
                Debug.WriteLine($"[WindowsNotificationSource] Skipped a notification: {ex.GetType().Name}");
            }
        }

        _known = next;
        return next.Values.OrderBy(x => x.CreatedAt).ToArray();
    }

    public void Remove(uint id)
    {
        try
        {
            UserNotificationListener.Current.RemoveNotification(id);
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[WindowsNotificationSource] Remove failed: {ex.GetType().Name}");
        }
    }

    private async Task<NotificationEntry> ReadEntryAsync(UserNotification notification)
    {
        var texts = notification.Notification.Visual
            .GetBinding(KnownNotificationBindings.ToastGeneric)?
            .GetTextElements()
            .Select(x => x.Text?.Trim() ?? string.Empty)
            .Where(x => x.Length > 0)
            .ToArray() ?? Array.Empty<string>();

        var appId = string.Empty;
        var appName = string.Empty;
        ImageSource? icon = null;
        try
        {
            var app = notification.AppInfo;
            appId = app.AppUserModelId ?? string.Empty;
            appName = app.DisplayInfo.DisplayName ?? string.Empty;
            icon = await GetIconAsync(app, appId).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[WindowsNotificationSource] App info unavailable: {ex.GetType().Name}");
        }

        return new NotificationEntry(
            notification.Id,
            notification.CreationTime,
            appId,
            string.IsNullOrWhiteSpace(appName) ? "Bildirim" : appName,
            Limit(texts.FirstOrDefault() ?? "Yeni bildirim"),
            Limit(string.Join("\n", texts.Skip(1))),
            icon);
    }

    private async Task<ImageSource?> GetIconAsync(AppInfo app, string appId)
    {
        if (_icons.TryGetValue(appId, out var cached))
        {
            return cached;
        }

        BitmapSource? logoBitmap = null;
        try
        {
            var logo = app.DisplayInfo.GetLogo(new Windows.Foundation.Size(32, 32));
            if (logo is not null)
            {
                using var stream = await logo.OpenReadAsync().AsTask().ConfigureAwait(false);
                using var memory = new MemoryStream();
                await stream.AsStreamForRead().CopyToAsync(memory).ConfigureAwait(false);
                memory.Position = 0;

                var bitmap = new BitmapImage();
                bitmap.BeginInit();
                bitmap.CacheOption = BitmapCacheOption.OnLoad;
                bitmap.DecodePixelWidth = 64;
                bitmap.StreamSource = memory;
                bitmap.EndInit();
                bitmap.Freeze();
                logoBitmap = bitmap;
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[WindowsNotificationSource] Icon unavailable: {ex.GetType().Name}");
        }

        logoBitmap ??= AppIconProvider.GetIcon(appId, 64);
        ImageSource? icon = logoBitmap is null ? null : PixelIconFactory.Create(logoBitmap);
        _icons[appId] = icon;
        return icon;
    }

    private static string Limit(string text) =>
        text.Length <= MaxTextLength ? text : text[..MaxTextLength] + "…";
}
