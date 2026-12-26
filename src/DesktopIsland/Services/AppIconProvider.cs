using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;

namespace DesktopIsland.Services;

/// <summary>Resolves the Start menu icon of an installed app, including classic desktop apps without a package logo.</summary>
public static class AppIconProvider
{
    private const int IconOnly = 0x4;

    public static BitmapSource? GetIcon(string appUserModelId, int sizePx)
    {
        if (string.IsNullOrWhiteSpace(appUserModelId))
        {
            return null;
        }

        nint bitmap = 0;
        object? item = null;
        try
        {
            var factoryId = typeof(IShellItemImageFactory).GUID;
            if (SHCreateItemFromParsingName($@"shell:AppsFolder\{appUserModelId}", 0, ref factoryId, out item) != 0
                || item is not IShellItemImageFactory factory
                || factory.GetImage(new NativeSize { Width = sizePx, Height = sizePx }, IconOnly, out bitmap) != 0)
            {
                return null;
            }

            var source = Imaging.CreateBitmapSourceFromHBitmap(bitmap, 0, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            source.Freeze();
            return source;
        }
        catch (Exception)
        {
            return null;
        }
        finally
        {
            if (bitmap != 0)
            {
                DeleteObject(bitmap);
            }

            if (item is not null)
            {
                Marshal.ReleaseComObject(item);
            }
        }
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHCreateItemFromParsingName(
        string path,
        nint bindContext,
        ref Guid interfaceId,
        [MarshalAs(UnmanagedType.Interface)] out object? item);

    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeleteObject(nint handle);

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeSize
    {
        public int Width;
        public int Height;
    }

    [ComImport]
    [Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItemImageFactory
    {
        [PreserveSig]
        int GetImage(NativeSize size, int flags, out nint bitmap);
    }
}
