using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;

namespace DesktopIsland.Services;

public interface IQuietHoursProfile
{
    string Get();
    void Set(string profile);
}

/// <summary>
/// Silences Windows' own notification banners while the island shows them, and puts the user's
/// original Do Not Disturb profile back afterwards. The original is kept on disk so that a crash
/// can be repaired on the next start. Blocking; call off the UI thread.
/// </summary>
public sealed class DoNotDisturbService
{
    // PriorityOnly would still let the user's priority apps show Windows banners.
    public const string SilentProfile = ProfilePrefix + "AlarmsOnly";
    private const string ProfilePrefix = "Microsoft.QuietHoursProfile.";
    private const int VerifyAttempts = 20;

    private readonly object _gate = new();
    private readonly IQuietHoursProfile _profile;
    private readonly string _markerPath;
    private readonly TimeSpan _verifyDelay;

    public DoNotDisturbService(IQuietHoursProfile? profile = null, string? markerPath = null, TimeSpan? verifyDelay = null)
    {
        _profile = profile ?? new ShellQuietHoursProfile();
        _markerPath = markerPath ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "DesktopIsland",
            "dnd_restore.txt");
        _verifyDelay = verifyDelay ?? TimeSpan.FromMilliseconds(100);
    }

    /// <summary>Silences Windows banners. Safe to call repeatedly; returns false when Windows refused.</summary>
    public bool Acquire()
    {
        lock (_gate)
        {
            try
            {
                var current = _profile.Get();
                if (!File.Exists(_markerPath))
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(_markerPath)!);
                    File.WriteAllText(_markerPath, current);
                }

                return current == SilentProfile || SetAndVerify(SilentProfile);
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[DoNotDisturbService] Acquire failed: {ex.Message}");
                return false;
            }
        }
    }

    /// <summary>Restores the profile saved by <see cref="Acquire"/>, unless the user changed it in the meantime.</summary>
    public bool Release()
    {
        lock (_gate)
        {
            try
            {
                if (!File.Exists(_markerPath))
                {
                    return true;
                }

                var original = File.ReadAllText(_markerPath).Trim();
                if (!original.StartsWith(ProfilePrefix, StringComparison.Ordinal))
                {
                    original = ProfilePrefix + "Unrestricted";
                }

                if (_profile.Get() == SilentProfile && original != SilentProfile && !SetAndVerify(original))
                {
                    // Keep the marker so the next start tries again.
                    return false;
                }

                File.Delete(_markerPath);
                return true;
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[DoNotDisturbService] Release failed: {ex.Message}");
                return false;
            }
        }
    }

    // Windows applies the change asynchronously, so an immediate read still returns the old profile.
    private bool SetAndVerify(string profile)
    {
        _profile.Set(profile);
        for (var i = 0; i < VerifyAttempts; i++)
        {
            if (_profile.Get() == profile)
            {
                return true;
            }

            Thread.Sleep(_verifyDelay);
        }

        return false;
    }

    /// <summary>Undocumented shell interface behind the Windows Do Not Disturb switch.</summary>
    private sealed class ShellQuietHoursProfile : IQuietHoursProfile
    {
        private static readonly Guid ClassId = new("f53321fa-34f8-4b7f-b9a3-361877cb94cf");

        public string Get() => Use(settings =>
        {
            settings.GetUserSelectedProfile(out var profile);
            return profile;
        });

        public void Set(string profile) => Use(settings =>
        {
            settings.SetUserSelectedProfile(profile);
            return true;
        });

        private static T Use<T>(Func<IQuietHoursSettings, T> action)
        {
            var type = Type.GetTypeFromCLSID(ClassId, throwOnError: true)!;
            var instance = Activator.CreateInstance(type)!;
            try
            {
                return action((IQuietHoursSettings)instance);
            }
            finally
            {
                Marshal.ReleaseComObject(instance);
            }
        }

        [ComImport]
        [Guid("6bff4732-81ec-4ffb-ae67-b6c1bc29631f")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IQuietHoursSettings
        {
            void GetUserSelectedProfile([MarshalAs(UnmanagedType.LPWStr)] out string profile);
            void SetUserSelectedProfile([MarshalAs(UnmanagedType.LPWStr)] string profile);
        }
    }
}
