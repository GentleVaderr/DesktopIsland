using System.IO;
using System.Text;

namespace DesktopIsland.Services;

public sealed record NoteFileInfo(string FileName, string DisplayName, DateTimeOffset LastModifiedUtc);

/// <summary>
/// Manages plain .md / .txt note files stored under %AppData%\DesktopIsland\Notes\.
/// </summary>
public sealed class NotesService
{
    private static readonly HashSet<string> SupportedExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".md",
        ".txt"
    };

    private static readonly HashSet<string> ReservedDeviceNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9"
    };

    private static readonly char[] InvalidNameChars = Path.GetInvalidFileNameChars();
    private readonly string _notesDirectory;

    public NotesService(string? notesDirectory = null)
    {
        var dir = notesDirectory ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "DesktopIsland",
            "Notes");
        _notesDirectory = Path.GetFullPath(dir);
    }

    public string NotesDirectory => _notesDirectory;

    public IReadOnlyList<NoteFileInfo> ListNotes()
    {
        EnsureDirectory();

        var list = new List<NoteFileInfo>();
        foreach (var path in Directory.EnumerateFiles(_notesDirectory))
        {
            var ext = Path.GetExtension(path);
            if (!SupportedExtensions.Contains(ext))
            {
                continue;
            }

            var fileName = Path.GetFileName(path);
            var info = new FileInfo(path);
            list.Add(new NoteFileInfo(
                fileName,
                Path.GetFileNameWithoutExtension(fileName),
                info.LastWriteTimeUtc));
        }

        list.Sort((a, b) => b.LastModifiedUtc.CompareTo(a.LastModifiedUtc));
        return list;
    }

    public string ReadNote(string fileName)
    {
        var path = ResolveSafePath(fileName);
        if (!File.Exists(path))
        {
            return string.Empty;
        }

        return File.ReadAllText(path, Encoding.UTF8);
    }

    public NoteFileInfo SaveNote(string fileName, string content)
    {
        EnsureDirectory();
        var path = ResolveSafePath(fileName);
        var tempPath = path + ".tmp";

        File.WriteAllText(tempPath, content ?? string.Empty, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        File.Move(tempPath, path, overwrite: true);

        var safeName = Path.GetFileName(path);
        return new NoteFileInfo(
            safeName,
            Path.GetFileNameWithoutExtension(safeName),
            File.GetLastWriteTimeUtc(path));
    }

    public NoteFileInfo CreateNote(string? desiredName = null)
    {
        EnsureDirectory();

        string candidate;
        if (string.IsNullOrWhiteSpace(desiredName))
        {
            var index = 1;
            do
            {
                candidate = $"Not {index}.md";
                index++;
            }
            while (File.Exists(ResolveSafePath(candidate)));
        }
        else
        {
            var sanitized = SanitizeFileName(desiredName, ".md");
            var baseName = Path.GetFileNameWithoutExtension(sanitized);
            var ext = Path.GetExtension(sanitized);
            candidate = sanitized;

            var suffix = 2;
            while (File.Exists(ResolveSafePath(candidate)))
            {
                candidate = $"{baseName} ({suffix}){ext}";
                suffix++;
            }
        }

        return SaveNote(candidate, string.Empty);
    }

    public NoteFileInfo RenameNote(string oldFileName, string newName)
    {
        EnsureDirectory();
        var oldPath = ResolveSafePath(oldFileName);
        if (!File.Exists(oldPath))
        {
            throw new FileNotFoundException("Note file does not exist.", oldFileName);
        }

        var oldExt = Path.GetExtension(oldPath);
        var defaultExt = SupportedExtensions.Contains(oldExt) ? oldExt : ".md";
        var sanitizedNew = SanitizeFileName(newName, defaultExt);
        var newPath = ResolveSafePath(sanitizedNew);

        if (string.Equals(oldPath, newPath, StringComparison.OrdinalIgnoreCase))
        {
            // Allow case-only rename on Windows via intermediate temp path.
            if (!string.Equals(oldPath, newPath, StringComparison.Ordinal))
            {
                var tempPath = oldPath + ".rename.tmp";
                File.Move(oldPath, tempPath);
                File.Move(tempPath, newPath);
            }
        }
        else
        {
            if (File.Exists(newPath))
            {
                throw new IOException($"'{sanitizedNew}' adında bir not zaten var.");
            }

            File.Move(oldPath, newPath);
        }

        var safeName = Path.GetFileName(newPath);
        return new NoteFileInfo(
            safeName,
            Path.GetFileNameWithoutExtension(safeName),
            File.GetLastWriteTimeUtc(newPath));
    }

    public bool DeleteNote(string fileName)
    {
        var path = ResolveSafePath(fileName);
        if (!File.Exists(path))
        {
            return false;
        }

        File.Delete(path);
        return true;
    }

    public static string SanitizeFileName(string? rawName, string defaultExtension = ".md")
    {
        var extFallback = SupportedExtensions.Contains(defaultExtension) ? defaultExtension : ".md";
        var trimmed = (rawName ?? string.Empty).Trim();

        // Strip any directory segments or path separators.
        trimmed = trimmed.Replace('/', ' ').Replace('\\', ' ').Trim();

        var builder = new StringBuilder(trimmed.Length);
        foreach (var ch in trimmed)
        {
            if (Array.IndexOf(InvalidNameChars, ch) < 0)
            {
                builder.Append(ch);
            }
        }

        var cleaned = builder.ToString().Trim().TrimEnd('.');
        if (string.IsNullOrWhiteSpace(cleaned))
        {
            return "Untitled" + extFallback;
        }

        var ext = Path.GetExtension(cleaned);
        string baseName;
        if (SupportedExtensions.Contains(ext))
        {
            baseName = Path.GetFileNameWithoutExtension(cleaned).Trim().TrimEnd('.');
        }
        else
        {
            baseName = cleaned;
            ext = extFallback;
        }

        if (string.IsNullOrWhiteSpace(baseName))
        {
            baseName = "Untitled";
        }

        if (baseName.Length > 80)
        {
            baseName = baseName[..80].TrimEnd();
        }

        if (ReservedDeviceNames.Contains(baseName))
        {
            baseName = "_" + baseName;
        }

        return baseName + ext;
    }

    private string ResolveSafePath(string fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName)
            || fileName.Contains('/')
            || fileName.Contains('\\')
            || fileName.Contains(".."))
        {
            throw new ArgumentException("Invalid note filename.", nameof(fileName));
        }

        var fullPath = Path.GetFullPath(Path.Combine(_notesDirectory, fileName));
        var rootWithSep = _notesDirectory.EndsWith(Path.DirectorySeparatorChar)
            ? _notesDirectory
            : _notesDirectory + Path.DirectorySeparatorChar;

        if (!fullPath.StartsWith(rootWithSep, StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException("Note path escapes notes directory.", nameof(fileName));
        }

        return fullPath;
    }

    private void EnsureDirectory()
    {
        Directory.CreateDirectory(_notesDirectory);
    }
}
