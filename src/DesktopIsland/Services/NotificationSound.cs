using System.Runtime.InteropServices;

namespace DesktopIsland.Services;

/// <summary>
/// Plays the notification sound chosen in the Windows sound settings. Windows itself stays quiet
/// while its banners are silenced, so the island plays it instead.
/// </summary>
public static class NotificationSound
{
    private const string EventAlias = "Notification.Default";
    private const uint Async = 0x0001;
    private const uint NoDefault = 0x0002;
    private const uint Alias = 0x00010000;
    private const uint SystemSounds = 0x00200000;

    public static bool Play() => PlaySound(EventAlias, 0, Async | NoDefault | Alias | SystemSounds);

    [DllImport("winmm.dll", EntryPoint = "PlaySoundW", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PlaySound(string sound, nint module, uint flags);
}
