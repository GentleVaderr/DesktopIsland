using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using DesktopIsland.Core.Win32;

namespace DesktopIsland.Services;

/// <summary>
/// Resolves Explorer file-type icons by extension without touching the disk. Cached per extension; UI thread only.
/// </summary>
public static class ShellIconProvider
{
    private const string FolderKey = "<dir>";
    private const int MaxCacheEntries = 64;
    private static readonly Dictionary<string, BitmapSource?> Cache = new(StringComparer.OrdinalIgnoreCase);

    public static BitmapSource? GetIcon(string path, bool isDirectory)
    {
        var key = isDirectory ? FolderKey : Path.GetExtension(path);
        if (Cache.TryGetValue(key, out var cached))
        {
            return cached;
        }

        if (Cache.Count >= MaxCacheEntries)
        {
            Cache.Clear();
        }

        var icon = LoadIcon(isDirectory ? "folder" : "file" + key, isDirectory);
        Cache[key] = icon;
        return icon;
    }

    private static BitmapSource? LoadIcon(string name, bool isDirectory)
    {
        var info = new NativeMethods.SHFILEINFO();
        var result = NativeMethods.SHGetFileInfo(
            name,
            isDirectory ? NativeMethods.FILE_ATTRIBUTE_DIRECTORY : NativeMethods.FILE_ATTRIBUTE_NORMAL,
            ref info,
            (uint)Marshal.SizeOf<NativeMethods.SHFILEINFO>(),
            NativeMethods.SHGFI_ICON | NativeMethods.SHGFI_USEFILEATTRIBUTES);
        if (result == 0 || info.hIcon == 0)
        {
            return null;
        }

        try
        {
            var bitmap = Imaging.CreateBitmapSourceFromHIcon(info.hIcon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            bitmap.Freeze();
            return bitmap;
        }
        catch (Exception)
        {
            return null;
        }
        finally
        {
            NativeMethods.DestroyIcon(info.hIcon);
        }
    }
}
