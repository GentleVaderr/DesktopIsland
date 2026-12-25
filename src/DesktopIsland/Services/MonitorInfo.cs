namespace DesktopIsland.Services;

public sealed record PixelRect(int Left, int Top, int Right, int Bottom)
{
    public int Width => Right - Left;
    public int Height => Bottom - Top;

    public bool Contains(int x, int y) =>
        x >= Left && x < Right && y >= Top && y < Bottom;
}

public sealed record MonitorInfo(
    string DeviceName,
    string FriendlyName,
    PixelRect BoundsPx,
    PixelRect WorkAreaPx,
    uint DpiX,
    uint DpiY,
    bool IsPrimary)
{
    public double ScaleX => DpiX > 0 ? DpiX / 96.0 : 1.0;
    public double ScaleY => DpiY > 0 ? DpiY / 96.0 : 1.0;

    public (int LeftPx, int TopPx, int WidthPx, int HeightPx) GetTopCenterPlacementPx(
        double hostWidthDip,
        double hostHeightDip)
    {
        var widthPx = (int)Math.Round(hostWidthDip * ScaleX);
        var heightPx = (int)Math.Round(hostHeightDip * ScaleY);
        var leftPx = BoundsPx.Left + ((BoundsPx.Width - widthPx) / 2);
        var topPx = BoundsPx.Top;
        return (leftPx, topPx, widthPx, heightPx);
    }

    public PixelRect GetTopCenterHotzonePx(double widthDip, double heightDip)
    {
        var (leftPx, topPx, widthPx, heightPx) = GetTopCenterPlacementPx(widthDip, heightDip);
        return new PixelRect(leftPx, topPx, leftPx + widthPx, topPx + heightPx);
    }

    public (double LeftDip, double TopDip) GetTopCenterDip(double hostWidthDip)
    {
        var leftDip = (BoundsPx.Left / ScaleX) + (((BoundsPx.Width / ScaleX) - hostWidthDip) / 2.0);
        var topDip = BoundsPx.Top / ScaleY;
        return (leftDip, topDip);
    }

    public override string ToString() => FriendlyName;
}
