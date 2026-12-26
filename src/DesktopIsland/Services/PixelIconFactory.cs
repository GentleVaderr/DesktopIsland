using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace DesktopIsland.Services;

/// <summary>
/// Reduces an app icon to a 16x16 mask with a few opacity levels. Filled with the theme's accent color
/// it reads as one of the island's own pixel drawings while the app stays recognizable.
/// </summary>
public static class PixelIconFactory
{
    public const int GridSize = 16;

    // WPF smooths opacity masks when enlarging, so every pixel is stored as a block and only ever shrunk.
    public const int BlockSize = 4;

    private const double MinCoverage = 0.4;
    private const double MinContrast = 0.12;
    private static readonly double[] Levels = { 0.22, 0.48, 0.74, 1.0 };

    public static BitmapSource? Create(BitmapSource source)
    {
        var bgra = new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);
        int width = bgra.PixelWidth, height = bgra.PixelHeight;
        var pixels = new byte[width * height * 4];
        bgra.CopyPixels(pixels, width * 4, 0);

        var bounds = FindVisibleSquare(pixels, width, height);
        if (bounds.IsEmpty)
        {
            return null;
        }

        var coverage = new double[GridSize * GridSize];
        var brightness = new double[GridSize * GridSize];
        for (var i = 0; i < coverage.Length; i++)
        {
            (coverage[i], brightness[i]) = Sample(pixels, width, height, bounds, i % GridSize, i / GridSize);
        }

        var visible = Enumerable.Range(0, coverage.Length).Where(i => coverage[i] >= MinCoverage).ToArray();
        if (visible.Length == 0)
        {
            return null;
        }

        var sorted = visible.Select(i => brightness[i]).Order().ToArray();
        double low = sorted[sorted.Length / 50], high = sorted[^(1 + sorted.Length / 50)];

        // On a light tile the dark symbol is what matters, so let the symbol glow instead of the tile.
        var isTile = visible.Length > coverage.Length * 0.7;
        var invert = isTile && sorted[sorted.Length / 2] > (low + high) / 2;

        const int size = GridSize * BlockSize;
        var mask = new byte[size * size * 4];
        foreach (var i in visible)
        {
            var level = 1.0;
            if (high - low >= MinContrast)
            {
                level = Math.Clamp((brightness[i] - low) / (high - low), 0, 1);
                level = invert ? 1 - level : level;
            }

            var step = Math.Min(Levels.Length - 1, (int)(level * Levels.Length));
            for (var block = 0; block < BlockSize * BlockSize; block++)
            {
                var x = i % GridSize * BlockSize + block % BlockSize;
                var y = i / GridSize * BlockSize + block / BlockSize;
                var p = (y * size + x) * 4;
                mask[p] = mask[p + 1] = mask[p + 2] = 255;
                mask[p + 3] = (byte)(Levels[step] * 255);
            }
        }

        var result = BitmapSource.Create(size, size, 96, 96, PixelFormats.Bgra32, null, mask, size * 4);
        result.Freeze();
        return result;
    }

    /// <summary>Smallest centered square around the visible pixels; package logos often carry wide padding.</summary>
    private static Rect FindVisibleSquare(byte[] pixels, int width, int height)
    {
        int left = width, top = height, right = -1, bottom = -1;
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                if (pixels[(y * width + x) * 4 + 3] > 40)
                {
                    left = Math.Min(left, x);
                    right = Math.Max(right, x);
                    top = Math.Min(top, y);
                    bottom = Math.Max(bottom, y);
                }
            }
        }

        if (right < 0)
        {
            return Rect.Empty;
        }

        double size = Math.Max(right - left, bottom - top) + 1;
        return new Rect((left + right + 1 - size) / 2, (top + bottom + 1 - size) / 2, size, size);
    }

    private static (double Coverage, double Brightness) Sample(
        byte[] pixels, int width, int height, Rect bounds, int column, int row)
    {
        const int samplesPerAxis = 6;
        var cell = bounds.Width / GridSize;
        double alphaSum = 0, brightnessSum = 0;
        for (var i = 0; i < samplesPerAxis * samplesPerAxis; i++)
        {
            var x = (int)Math.Floor(bounds.X + (column + (i % samplesPerAxis + 0.5) / samplesPerAxis) * cell);
            var y = (int)Math.Floor(bounds.Y + (row + (i / samplesPerAxis + 0.5) / samplesPerAxis) * cell);
            if (x < 0 || y < 0 || x >= width || y >= height)
            {
                continue;
            }

            var p = (y * width + x) * 4;
            var alpha = pixels[p + 3] / 255.0;
            alphaSum += alpha;
            brightnessSum += alpha * (0.114 * pixels[p] + 0.587 * pixels[p + 1] + 0.299 * pixels[p + 2]) / 255.0;
        }

        return (alphaSum / (samplesPerAxis * samplesPerAxis), alphaSum > 0 ? brightnessSum / alphaSum : 0);
    }
}
