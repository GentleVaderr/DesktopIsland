using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using DesktopIsland.Core.Win32;

namespace DesktopIsland.Services;

/// <summary>
/// Hooks Win32 AddClipboardFormatListener on an active IslandWindow handle and captures
/// text and image entries safely without locking the clipboard or stealing focus.
/// </summary>
public sealed class ClipboardService : IDisposable
{
    private const int MaxClipboardRetries = 4;
    private const int ClipboardRetryDelayMs = 30;
    private const int MaxStoredImageBytes = 2 * 1024 * 1024; // 2 MB cap per image to protect <80MB RAM budget

    private readonly Dispatcher _dispatcher;
    private readonly ClipboardHistoryStore _store = new();
    private readonly object _sync = new();

    private nint _hookedHwnd;
    private HwndSource? _hwndSource;
    private uint _lastSequenceNumber;
    private bool _isSelfWriting;
    private int _captureGeneration;
    private bool _disposed;

    public event Action<IReadOnlyList<ClipboardEntry>>? HistoryChanged;

    public ClipboardService(Dispatcher dispatcher)
    {
        _dispatcher = dispatcher;
    }

    public IReadOnlyList<ClipboardEntry> GetSnapshot()
    {
        lock (_sync)
        {
            return _store.Items.ToArray();
        }
    }

    public void AttachWindow(nint hwnd)
    {
        if (_disposed || hwnd == 0 || _hookedHwnd == hwnd)
        {
            return;
        }

        DetachCurrentWindow();

        var source = HwndSource.FromHwnd(hwnd);
        if (source is null)
        {
            return;
        }

        if (!NativeMethods.AddClipboardFormatListener(hwnd))
        {
            Debug.WriteLine($"[ClipboardService] AddClipboardFormatListener failed: {Marshal.GetLastWin32Error()}");
            return;
        }

        _hookedHwnd = hwnd;
        _hwndSource = source;
        _hwndSource.AddHook(WndProc);
        _lastSequenceNumber = NativeMethods.GetClipboardSequenceNumber();
    }

    public void DetachWindow(nint hwnd)
    {
        if (hwnd != 0 && hwnd == _hookedHwnd)
        {
            DetachCurrentWindow();
        }
    }

    public bool CopyToClipboard(Guid id)
    {
        ClipboardEntry? entry;
        lock (_sync)
        {
            entry = _store.FindById(id);
            if (entry is null)
            {
                return false;
            }

            _store.MarkSelfCopy(entry.ContentHash);
        }

        for (var attempt = 0; attempt < MaxClipboardRetries; attempt++)
        {
            try
            {
                _isSelfWriting = true;
                try
                {
                    if (entry.Kind == ClipboardEntryKind.Text && entry.Text is not null)
                    {
                        Clipboard.SetDataObject(entry.Text, copy: true);
                        _lastSequenceNumber = NativeMethods.GetClipboardSequenceNumber();
                        return true;
                    }

                    if (entry.Kind == ClipboardEntryKind.Image && entry.ImagePngBytes is not null)
                    {
                        var bitmap = DecodeBitmapFromPng(entry.ImagePngBytes, decodeWidth: null);
                        if (bitmap is not null)
                        {
                            Clipboard.SetImage(bitmap);
                            _lastSequenceNumber = NativeMethods.GetClipboardSequenceNumber();
                            return true;
                        }
                    }

                    return false;
                }
                finally
                {
                    _isSelfWriting = false;
                }
            }
            catch (COMException)
            {
                Thread.Sleep(ClipboardRetryDelayMs);
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[ClipboardService] CopyToClipboard failed: {ex.Message}");
                return false;
            }
        }

        return false;
    }

    public void TogglePin(Guid id)
    {
        IReadOnlyList<ClipboardEntry>? snapshot = null;
        lock (_sync)
        {
            if (_store.TogglePin(id))
            {
                snapshot = _store.Items.ToArray();
            }
        }

        if (snapshot is not null)
        {
            HistoryChanged?.Invoke(snapshot);
        }
    }

    public void Delete(Guid id)
    {
        IReadOnlyList<ClipboardEntry>? snapshot = null;
        lock (_sync)
        {
            if (_store.Delete(id))
            {
                snapshot = _store.Items.ToArray();
            }
        }

        if (snapshot is not null)
        {
            HistoryChanged?.Invoke(snapshot);
        }
    }

    public void ClearUnpinned()
    {
        IReadOnlyList<ClipboardEntry>? snapshot = null;
        lock (_sync)
        {
            if (_store.ClearUnpinned() > 0)
            {
                snapshot = _store.Items.ToArray();
            }
        }

        if (snapshot is not null)
        {
            HistoryChanged?.Invoke(snapshot);
        }
    }

    private nint WndProc(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
    {
        if (msg == NativeMethods.WM_CLIPBOARDUPDATE && !_disposed)
        {
            var seq = NativeMethods.GetClipboardSequenceNumber();
            if (_isSelfWriting)
            {
                _lastSequenceNumber = seq;
                return 0;
            }

            if (seq != _lastSequenceNumber)
            {
                _lastSequenceNumber = seq;
                var gen = Interlocked.Increment(ref _captureGeneration);
                _ = CaptureClipboardDeferredAsync(gen);
            }
        }

        return 0;
    }

    private async Task CaptureClipboardDeferredAsync(int generation)
    {
        // Brief yield lets the source app finish releasing clipboard ownership on rapid copies.
        await Task.Delay(35);

        for (var attempt = 0; attempt < MaxClipboardRetries; attempt++)
        {
            if (_disposed || generation != Volatile.Read(ref _captureGeneration))
            {
                return;
            }

            var captured = await _dispatcher.InvokeAsync(TryReadClipboardEntry);
            if (captured.Status == ClipboardReadStatus.Captured && captured.Entry is not null)
            {
                IReadOnlyList<ClipboardEntry>? snapshot = null;
                lock (_sync)
                {
                    if (_store.TryAdd(captured.Entry))
                    {
                        snapshot = _store.Items.ToArray();
                    }
                }

                if (snapshot is not null)
                {
                    HistoryChanged?.Invoke(snapshot);
                }

                return;
            }

            if (captured.Status == ClipboardReadStatus.Unsupported)
            {
                return;
            }

            await Task.Delay(ClipboardRetryDelayMs * (attempt + 1));
        }
    }

    private static (ClipboardReadStatus Status, ClipboardEntry? Entry) TryReadClipboardEntry()
    {
        try
        {
            if (Clipboard.ContainsText())
            {
                var text = Clipboard.GetText();
                if (string.IsNullOrWhiteSpace(text))
                {
                    return (ClipboardReadStatus.Unsupported, null);
                }

                var hash = ComputeTextHash(text);
                var preview = BuildTextPreview(text);
                var entry = new ClipboardEntry(
                    Id: Guid.NewGuid(),
                    Kind: ClipboardEntryKind.Text,
                    ContentHash: hash,
                    Text: text,
                    PreviewText: preview,
                    ImagePngBytes: null,
                    Thumbnail: null,
                    CapturedAt: DateTimeOffset.Now);
                return (ClipboardReadStatus.Captured, entry);
            }

            if (Clipboard.ContainsImage())
            {
                var image = Clipboard.GetImage();
                if (image is null)
                {
                    return (ClipboardReadStatus.Unsupported, null);
                }

                var pngBytes = EncodePng(image);
                if (pngBytes is null || pngBytes.Length == 0 || pngBytes.Length > MaxStoredImageBytes)
                {
                    return (ClipboardReadStatus.Unsupported, null);
                }

                var hash = ComputeBytesHash(pngBytes);
                var thumbnail = DecodeBitmapFromPng(pngBytes, decodeWidth: 96);
                var entry = new ClipboardEntry(
                    Id: Guid.NewGuid(),
                    Kind: ClipboardEntryKind.Image,
                    ContentHash: hash,
                    Text: null,
                    PreviewText: $"Görsel · {image.PixelWidth}×{image.PixelHeight}",
                    ImagePngBytes: pngBytes,
                    Thumbnail: thumbnail,
                    CapturedAt: DateTimeOffset.Now);
                return (ClipboardReadStatus.Captured, entry);
            }

            return (ClipboardReadStatus.Unsupported, null);
        }
        catch (COMException)
        {
            return (ClipboardReadStatus.Locked, null);
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[ClipboardService] Read error: {ex.Message}");
            return (ClipboardReadStatus.Unsupported, null);
        }
    }

    private static byte[]? EncodePng(BitmapSource source)
    {
        try
        {
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(source));
            using var ms = new MemoryStream();
            encoder.Save(ms);
            return ms.ToArray();
        }
        catch
        {
            return null;
        }
    }

    private static BitmapSource? DecodeBitmapFromPng(byte[] pngBytes, int? decodeWidth)
    {
        try
        {
            using var ms = new MemoryStream(pngBytes, writable: false);
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            if (decodeWidth.HasValue)
            {
                bitmap.DecodePixelWidth = decodeWidth.Value;
            }

            bitmap.StreamSource = ms;
            bitmap.EndInit();
            bitmap.Freeze();
            return bitmap;
        }
        catch
        {
            return null;
        }
    }

    private static string BuildTextPreview(string text)
    {
        var singleLine = text.Replace("\r\n", " ").Replace('\n', ' ').Replace('\r', ' ').Trim();
        return singleLine.Length <= 88 ? singleLine : singleLine[..87] + "…";
    }

    private static string ComputeTextHash(string text)
    {
        var bytes = Encoding.UTF8.GetBytes(text);
        return "T:" + Convert.ToHexString(SHA256.HashData(bytes));
    }

    private static string ComputeBytesHash(byte[] data)
    {
        return "I:" + Convert.ToHexString(SHA256.HashData(data));
    }

    private void DetachCurrentWindow()
    {
        if (_hwndSource is not null)
        {
            _hwndSource.RemoveHook(WndProc);
            _hwndSource = null;
        }

        if (_hookedHwnd != 0)
        {
            NativeMethods.RemoveClipboardFormatListener(_hookedHwnd);
            _hookedHwnd = 0;
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Interlocked.Increment(ref _captureGeneration);
        DetachCurrentWindow();
        lock (_sync)
        {
            _store.ClearAll();
        }
    }

    private enum ClipboardReadStatus
    {
        Captured,
        Locked,
        Unsupported
    }
}
