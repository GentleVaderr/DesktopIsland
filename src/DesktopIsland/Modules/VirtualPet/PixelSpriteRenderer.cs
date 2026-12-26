using System.Collections.Concurrent;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DesktopIsland.Services;

namespace DesktopIsland.Modules.VirtualPet;

/// <summary>
/// Renders authentic 1-bit Tamagotchi LCD pixel-art sprites (24x24, see PetSpriteArt) and 8x8 particles
/// as cached frozen WriteableBitmaps, with automatic support for custom PNG/GIF sprites
/// dropped into %AppData%\DesktopIsland\Sprites\.
/// </summary>
public static class PixelSpriteRenderer
{
    public const int SpriteSize = PetSpriteArt.Size;
    public const int ParticleSize = 8;

    public static readonly Color ClassicGreenLcdBg = Color.FromRgb(158, 174, 120);
    public static readonly Color ClassicGreenLcdGrid = Color.FromArgb(34, 30, 44, 20);
    public static readonly Color ClassicGreenLcdPixel = Color.FromRgb(28, 42, 20);
    public static readonly Color ClassicGreenLcdMuted = Color.FromRgb(108, 124, 78);
    public static readonly Color ClassicGreenLcdBorder = Color.FromRgb(82, 98, 56);

    public static readonly Color DefaultLavenderLcdPixel = Color.FromRgb(220, 198, 250);
    public static readonly Color DefaultLavenderLcdMuted = Color.FromRgb(92, 100, 134);

    public static string DefaultCustomSpritesDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "DesktopIsland",
        "Sprites");

    private const int MaxBuiltInSpriteCacheEntries = 128;
    private const int MaxParticleCacheEntries = 64;

    private static readonly ConcurrentDictionary<(PetSpecies, PetAnimationState, bool, uint, uint), BitmapSource[]> BuiltInSpriteCache = new();
    private static readonly ConcurrentDictionary<(PetParticleKind, uint, uint), BitmapSource> ParticleCache = new();
    private static readonly ConcurrentDictionary<(string, PetSpecies, PetAnimationState), BitmapSource[]?> CustomSpriteCache = new();

    private static readonly Color Transparent = Color.FromArgb(0, 0, 0, 0);

    public static void ClearCustomSpriteCache()
    {
        CustomSpriteCache.Clear();
    }

    public static IReadOnlyList<BitmapSource> GetFrames(
        PetSpecies species,
        PetAnimationState state,
        Color? pixelColor = null,
        Color? mutedColor = null,
        string? customSpritesDirectory = null,
        bool compact = false)
    {
        var dir = customSpritesDirectory ?? DefaultCustomSpritesDirectory;
        var custom = TryGetCustomFrames(dir, species, state);
        if (custom is { Length: > 0 })
        {
            return custom;
        }

        var on = pixelColor ?? DefaultLavenderLcdPixel;
        var soft = mutedColor ?? DefaultLavenderLcdMuted;
        var cacheKey = (species, state, compact, PackColor(on), PackColor(soft));
        if (!BuiltInSpriteCache.ContainsKey(cacheKey) && BuiltInSpriteCache.Count >= MaxBuiltInSpriteCacheEntries)
        {
            BuiltInSpriteCache.Clear();
        }

        return BuiltInSpriteCache.GetOrAdd(
            cacheKey,
            key => BuildFrames(key.Item1, key.Item2, key.Item3, on, soft));
    }

    /// <summary>True when the user supplied their own PNG/GIF for this species and state.</summary>
    public static bool HasCustomFrames(PetSpecies species, PetAnimationState state) =>
        TryGetCustomFrames(DefaultCustomSpritesDirectory, species, state) is { Length: > 0 };

    public static BitmapSource GetFrame(
        PetSpecies species,
        PetAnimationState state,
        int frameIndex,
        Color? pixelColor = null,
        Color? mutedColor = null,
        string? customSpritesDirectory = null,
        bool compact = false)
    {
        var frames = GetFrames(species, state, pixelColor, mutedColor, customSpritesDirectory, compact);
        var safeIndex = ((frameIndex % frames.Count) + frames.Count) % frames.Count;
        return frames[safeIndex];
    }

    public static BitmapSource GetParticleSprite(
        PetParticleKind kind,
        Color? pixelColor = null,
        Color? mutedColor = null)
    {
        var on = pixelColor ?? DefaultLavenderLcdPixel;
        var soft = mutedColor ?? DefaultLavenderLcdMuted;
        var cacheKey = (kind, PackColor(on), PackColor(soft));
        if (!ParticleCache.ContainsKey(cacheKey) && ParticleCache.Count >= MaxParticleCacheEntries)
        {
            ParticleCache.Clear();
        }

        return ParticleCache.GetOrAdd(
            cacheKey,
            key => BuildParticleBitmap(key.Item1, on, soft));
    }

    private static BitmapSource[]? TryGetCustomFrames(string directory, PetSpecies species, PetAnimationState state)
    {
        if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory))
        {
            return null;
        }

        return CustomSpriteCache.GetOrAdd(
            (directory, species, state),
            key => LoadCustomFramesFromDisk(key.Item1, key.Item2, key.Item3));
    }

    private static BitmapSource[]? LoadCustomFramesFromDisk(string directory, PetSpecies species, PetAnimationState state)
    {
        try
        {
            if (!Directory.Exists(directory))
            {
                return null;
            }

            var speciesNames = GetSpeciesAliases(species);
            var stateName = state.ToString().ToLowerInvariant();

            // 1. Numbered per-state frames: <species>_<state>_0.png, _1.png, ...
            foreach (var sp in speciesNames)
            {
                var numbered = new List<BitmapSource>();
                for (var idx = 0; idx < 16; idx++)
                {
                    var candidate = Path.Combine(directory, $"{sp}_{stateName}_{idx}.png");
                    if (!File.Exists(candidate))
                    {
                        break;
                    }

                    var bmp = LoadSingleImage(candidate);
                    if (bmp is not null)
                    {
                        numbered.Add(bmp);
                    }
                }

                if (numbered.Count > 0)
                {
                    return numbered.ToArray();
                }
            }

            // 2. Single state GIF or PNG (auto-slices horizontal sprite sheets N*H x H)
            foreach (var sp in speciesNames)
            {
                var gifPath = Path.Combine(directory, $"{sp}_{stateName}.gif");
                if (File.Exists(gifPath))
                {
                    var gifFrames = LoadGifFrames(gifPath);
                    if (gifFrames is { Length: > 0 })
                    {
                        return gifFrames;
                    }
                }

                var pngPath = Path.Combine(directory, $"{sp}_{stateName}.png");
                if (File.Exists(pngPath))
                {
                    var pngFrames = LoadPngOrStrip(pngPath);
                    if (pngFrames is { Length: > 0 })
                    {
                        return pngFrames;
                    }
                }
            }

            // 3. Species-wide fallback GIF or PNG: <species>.gif / <species>.png
            foreach (var sp in speciesNames)
            {
                var gifPath = Path.Combine(directory, $"{sp}.gif");
                if (File.Exists(gifPath))
                {
                    var gifFrames = LoadGifFrames(gifPath);
                    if (gifFrames is { Length: > 0 })
                    {
                        return gifFrames;
                    }
                }

                var pngPath = Path.Combine(directory, $"{sp}.png");
                if (File.Exists(pngPath))
                {
                    var pngFrames = LoadPngOrStrip(pngPath);
                    if (pngFrames is { Length: > 0 })
                    {
                        return pngFrames;
                    }
                }
            }

            return null;
        }
        catch
        {
            return null;
        }
    }

    private static string[] GetSpeciesAliases(PetSpecies species) => species switch
    {
        PetSpecies.Cat => ["cat", "kedi", "mametchi"],
        PetSpecies.Dog => ["dog", "kopek", "köpek"],
        PetSpecies.Dino => ["dino", "dinozor"],
        PetSpecies.Ghost => ["ghost", "hayalet", "slime"],
        PetSpecies.Fox => ["fox", "tilki"],
        PetSpecies.Frog => ["frog", "kurbaga", "kurbağa"],
        _ => ["cat", "kedi"]
    };

    private static BitmapSource? LoadSingleImage(string filePath)
    {
        try
        {
            var bytes = File.ReadAllBytes(filePath);
            using var ms = new MemoryStream(bytes);
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.StreamSource = ms;
            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }
        catch
        {
            return null;
        }
    }

    private static BitmapSource[]? LoadPngOrStrip(string filePath)
    {
        var bmp = LoadSingleImage(filePath);
        if (bmp is null || bmp.PixelWidth <= 0 || bmp.PixelHeight <= 0)
        {
            return null;
        }

        // Auto-slice horizontal square sprite strip (e.g. 64x16 -> 4 frames of 16x16)
        if (bmp.PixelWidth > bmp.PixelHeight && bmp.PixelWidth % bmp.PixelHeight == 0)
        {
            var frameSize = bmp.PixelHeight;
            var count = Math.Min(16, bmp.PixelWidth / frameSize);
            var frames = new BitmapSource[count];
            for (var i = 0; i < count; i++)
            {
                var cropped = new CroppedBitmap(bmp, new Int32Rect(i * frameSize, 0, frameSize, frameSize));
                cropped.Freeze();
                frames[i] = cropped;
            }

            return frames;
        }

        return [bmp];
    }

    private static BitmapSource[]? LoadGifFrames(string filePath)
    {
        try
        {
            var bytes = File.ReadAllBytes(filePath);
            using var ms = new MemoryStream(bytes);
            var decoder = new GifBitmapDecoder(ms, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
            if (decoder.Frames.Count == 0)
            {
                return null;
            }

            var list = new List<BitmapSource>(decoder.Frames.Count);
            foreach (var frame in decoder.Frames)
            {
                var copy = new WriteableBitmap(frame);
                copy.Freeze();
                list.Add(copy);
            }

            return list.ToArray();
        }
        catch
        {
            return null;
        }
    }

    private static BitmapSource[] BuildFrames(PetSpecies species, PetAnimationState state, bool compact, Color on, Color soft)
    {
        var templates = PetSpriteArt.GetFrames(species, state, compact);

        var result = new BitmapSource[templates.Length];
        for (var i = 0; i < templates.Length; i++)
        {
            result[i] = RenderGrid(templates[i], on, soft);
        }

        return result;
    }

    // LCD legend: '.' transparent | '#' active pixel | '~' muted pixel (particles only)
    private static BitmapSource BuildParticleBitmap(PetParticleKind kind, Color on, Color soft)
    {
        string[] pattern = kind switch
        {
            PetParticleKind.Heart =>
            [
                "........",
                ".##..##.",
                "#~######",
                "########",
                ".######.",
                "..####..",
                "...##...",
                "........"
            ],
            PetParticleKind.Bubble =>
            [
                "..####..",
                ".#~..~#.",
                "#~.....#",
                "#......#",
                "#......#",
                ".#....#.",
                "..####..",
                "........"
            ],
            PetParticleKind.FoodCrumb =>
            [
                "........",
                "..###...",
                ".#~###..",
                ".#####..",
                "..###...",
                ".....##.",
                "....##..",
                "........"
            ],
            PetParticleKind.MusicNote =>
            [
                "....###.",
                "....#.#.",
                "....#...",
                "....#...",
                "..###...",
                ".####...",
                "..##....",
                "........"
            ],
            PetParticleKind.SleepZzz =>
            [
                "........",
                ".#####..",
                "....#...",
                "...#....",
                "..#.....",
                ".#####..",
                "........",
                "........"
            ],
            PetParticleKind.Poop =>
            [
                "...#....",
                "..###...",
                "..###...",
                ".#####..",
                ".#~###..",
                "#######.",
                "#######.",
                "........"
            ],
            _ =>
            [
                "........",
                "..####..",
                ".######.",
                "..####..",
                "........",
                "........",
                "........",
                "........"
            ]
        };

        return RenderGrid(pattern, on, soft);
    }

    private static BitmapSource RenderGrid(string[] rows, Color on, Color soft)
    {
        var height = rows.Length;
        var width = rows[0].Length;
        var pixels = new byte[width * height * 4];

        for (var y = 0; y < height; y++)
        {
            var row = rows[y];
            for (var x = 0; x < width; x++)
            {
                var ch = x < row.Length ? row[x] : '.';
                var color = ch switch
                {
                    '#' => on,
                    '~' => soft,
                    _ => Transparent
                };

                var offset = ((y * width) + x) * 4;
                pixels[offset] = color.B;
                pixels[offset + 1] = color.G;
                pixels[offset + 2] = color.R;
                pixels[offset + 3] = color.A;
            }
        }

        var bitmap = new WriteableBitmap(width, height, 96, 96, PixelFormats.Bgra32, null);
        bitmap.WritePixels(new Int32Rect(0, 0, width, height), pixels, width * 4, 0);
        bitmap.Freeze();
        return bitmap;
    }

    private static uint PackColor(Color c) => ((uint)c.A << 24) | ((uint)c.R << 16) | ((uint)c.G << 8) | c.B;
}
