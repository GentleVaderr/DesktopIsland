using System.Text;

namespace DesktopIsland.UI.Controls;

/// <summary>
/// Shared Retro Terminal (TUI) formatting helpers for segmented block bars and bracketed indicators.
/// </summary>
public static class TuiFormatters
{
    public const char FilledBlock = '█';
    public const char EmptyBlock = '░';

    public static string FormatBlockBar(double percent, int segments = 10, bool includeBrackets = true)
    {
        var safeSegments = Math.Max(1, segments);
        var clamped = Math.Clamp(percent, 0.0, 100.0);
        var filled = (int)Math.Round((clamped / 100.0) * safeSegments, MidpointRounding.AwayFromZero);
        filled = Math.Clamp(filled, 0, safeSegments);

        var sb = new StringBuilder(safeSegments + (includeBrackets ? 2 : 0));
        if (includeBrackets)
        {
            sb.Append('[');
        }

        sb.Append(FilledBlock, filled);
        sb.Append(EmptyBlock, safeSegments - filled);

        if (includeBrackets)
        {
            sb.Append(']');
        }

        return sb.ToString();
    }
}
