using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text;

namespace DesktopIsland.Core;

/// <summary>
/// Appends timestamped crash diagnostics to %AppData%\DesktopIsland\logs\crash.log
/// while enforcing a strict maximum file size so logs never grow unbounded.
/// </summary>
public static class CrashLogger
{
    public const long DefaultMaxBytes = 512 * 1024; // 512 KB cap

    private static readonly object Sync = new();
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    public static string DefaultLogPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "DesktopIsland",
        "logs",
        "crash.log");

    public static void LogException(
        string source,
        Exception? exception,
        bool isTerminating = false,
        string? logFilePath = null,
        long maxBytes = DefaultMaxBytes)
    {
        var message = exception?.ToString() ?? "(null exception)";
        LogRaw(source, message, isTerminating, logFilePath, maxBytes);
    }

    public static void LogRaw(
        string source,
        string details,
        bool isTerminating = false,
        string? logFilePath = null,
        long maxBytes = DefaultMaxBytes)
    {
        Debug.WriteLine($"[DesktopIsland:{source}] {details}");

        try
        {
            var path = string.IsNullOrWhiteSpace(logFilePath) ? DefaultLogPath : logFilePath;
            var cap = Math.Max(1024, maxBytes);
            var version = typeof(CrashLogger).Assembly.GetName().Version?.ToString(3) ?? "1.0.0";
            var entry =
                $"[{DateTimeOffset.Now:O}] [{source}] [v{version}] [Terminating={isTerminating}]{Environment.NewLine}" +
                $"{details}{Environment.NewLine}" +
                $"--------------------------------------------------------------------------------{Environment.NewLine}";

            lock (Sync)
            {
                var dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrWhiteSpace(dir))
                {
                    Directory.CreateDirectory(dir);
                }

                File.AppendAllText(path, entry, Utf8NoBom);
                EnforceSizeCapLocked(path, cap);
            }
        }
        catch
        {
            // Never throw inside a crash logger.
        }
    }

    private static void EnforceSizeCapLocked(string path, long maxBytes)
    {
        var info = new FileInfo(path);
        if (!info.Exists || info.Length <= maxBytes)
        {
            return;
        }

        // Retain the newest ~75% of the cap aligned on a UTF-8 newline boundary.
        var targetBytes = (int)Math.Max(512, Math.Min(maxBytes, (maxBytes * 3) / 4));
        byte[] tail;
        using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
        {
            var startOffset = Math.Max(0, fs.Length - targetBytes);
            fs.Seek(startOffset, SeekOrigin.Begin);
            tail = new byte[fs.Length - startOffset];
            var totalRead = 0;
            while (totalRead < tail.Length)
            {
                var read = fs.Read(tail, totalRead, tail.Length - totalRead);
                if (read <= 0)
                {
                    break;
                }

                totalRead += read;
            }

            if (totalRead != tail.Length)
            {
                Array.Resize(ref tail, totalRead);
            }
        }

        var sliceStart = 0;
        var firstNewline = Array.IndexOf(tail, (byte)'\n');
        if (firstNewline >= 0 && firstNewline + 1 < tail.Length)
        {
            sliceStart = firstNewline + 1;
        }

        var tempPath = path + ".tmp";
        using (var outFs = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            outFs.Write(tail, sliceStart, tail.Length - sliceStart);
        }

        File.Move(tempPath, path, overwrite: true);
    }
}
