using System.Globalization;
using System.IO;
using System.Windows.Media.Imaging;
using DesktopIsland.Core;
using DesktopIsland.Services;

namespace DesktopIsland.Modules.Clipboard;

public sealed class ShelfItemViewModel : ObservableObject
{
    private static readonly CultureInfo TurkishCulture = CultureInfo.GetCultureInfo("tr-TR");

    private string _detailText = string.Empty;
    private bool _isMissing;

    public ShelfItemViewModel(ShelfEntry entry)
    {
        Id = entry.Id;
        Path = entry.Path;
        IsDirectory = entry.IsDirectory;
        var name = System.IO.Path.GetFileName(entry.Path);
        Name = string.IsNullOrEmpty(name) ? entry.Path : name;
        Icon = ShellIconProvider.GetIcon(entry.Path, entry.IsDirectory);
        _detailText = entry.IsDirectory ? "Klasör" : string.Empty;
    }

    public Guid Id { get; }
    public string Path { get; }
    public string Name { get; }
    public bool IsDirectory { get; }
    public BitmapSource? Icon { get; }

    public string DetailText
    {
        get => _detailText;
        private set => SetProperty(ref _detailText, value);
    }

    public bool IsMissing
    {
        get => _isMissing;
        private set => SetProperty(ref _isMissing, value);
    }

    /// <summary>Applies a disk probe result; a null size means the target no longer exists.</summary>
    public void ApplyProbe(long? sizeBytes)
    {
        IsMissing = sizeBytes is null;
        DetailText = sizeBytes is null
            ? "bulunamadı"
            : IsDirectory ? "Klasör" : FormatSize(sizeBytes.Value);
    }

    /// <summary>Safe to call from a background thread. Returns 0 for folders and null when missing.</summary>
    public static long? Probe(string path, bool isDirectory)
    {
        try
        {
            if (isDirectory)
            {
                return Directory.Exists(path) ? 0 : null;
            }

            var info = new FileInfo(path);
            return info.Exists ? info.Length : null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    public static string FormatSize(long bytes)
    {
        if (bytes < 1024)
        {
            return $"{bytes} B";
        }

        var units = new[] { "KB", "MB", "GB", "TB" };
        var value = bytes / 1024.0;
        var unit = 0;
        while (value >= 1024.0 && unit < units.Length - 1)
        {
            value /= 1024.0;
            unit++;
        }

        return value.ToString("0.#", TurkishCulture) + " " + units[unit];
    }
}
