namespace BSS.Core.Layout;

/// <summary>Maps board coordinates (Y up) to screen coordinates (Y down).</summary>
public sealed class BoardViewport
{
    private const double MinZoom = 0.2;
    private const double MaxZoom = 500;

    private double _fitScale = 1;
    private double _offsetX;
    private double _offsetY;

    /// <summary>Screen units per board unit.</summary>
    public double Scale { get; private set; } = 1;

    public (double X, double Y) ToScreen(double boardX, double boardY) =>
        ((boardX * Scale) + _offsetX, _offsetY - (boardY * Scale));

    public (double X, double Y) ToBoard(double screenX, double screenY) =>
        ((screenX - _offsetX) / Scale, (_offsetY - screenY) / Scale);

    public void PanBy(double screenDx, double screenDy)
    {
        _offsetX += screenDx;
        _offsetY += screenDy;
    }

    /// <summary>Zooms while keeping the board point under the given screen point in place.</summary>
    public void ZoomAt(double screenX, double screenY, double factor)
    {
        var (boardX, boardY) = ToBoard(screenX, screenY);
        Scale = Math.Clamp(Scale * factor, _fitScale * MinZoom, _fitScale * MaxZoom);
        _offsetX = screenX - (boardX * Scale);
        _offsetY = screenY + (boardY * Scale);
    }

    /// <summary>Centers the area at the largest scale that shows all of it. Returns false if there is no usable size.</summary>
    public bool Fit(BoardRect area, double screenWidth, double screenHeight, double padding = 12)
    {
        var scale = Math.Min(
            Math.Max(screenWidth - (2 * padding), 1) / area.Width,
            Math.Max(screenHeight - (2 * padding), 1) / area.Height);
        if (screenWidth <= 0 || screenHeight <= 0 || !double.IsNormal(scale) || scale < 0)
        {
            return false;
        }

        _fitScale = Scale = scale;
        _offsetX = (screenWidth / 2) - ((area.MinX + (area.Width / 2)) * scale);
        _offsetY = (screenHeight / 2) + ((area.MinY + (area.Height / 2)) * scale);
        return true;
    }
}
