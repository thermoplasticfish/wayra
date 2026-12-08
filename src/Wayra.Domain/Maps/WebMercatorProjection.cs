namespace Wayra.Domain.Maps;

public sealed record TileCoordinate(int Row, int Col, int Zoom, int TileX, int TileY);

public sealed record CenteredTileGrid(
    int Zoom,
    int CenterTileX,
    int CenterTileY,
    double GridCanvasLeft,
    double GridCanvasTop,
    IReadOnlyList<TileCoordinate> Tiles);

/// <summary>
/// Computes Slippy Map Web Mercator tile coordinates and pixel offsets for a 3x3 centered tile grid.
/// </summary>
public static class WebMercatorProjection
{
    private const double MinLatitude = -85.05112878;
    private const double MaxLatitude = 85.05112878;
    private const double MinLongitude = -179.999999;
    private const double MaxLongitude = 179.999999;
    private const double TileSize = 256.0;

    public static CenteredTileGrid ComputeCentered3x3Grid(double latitude, double longitude, int zoom = 15)
    {
        var clampedZoom = Math.Clamp(zoom, 0, 19);
        var clampedLat = Math.Clamp(latitude, MinLatitude, MaxLatitude);
        var clampedLon = Math.Clamp(longitude, MinLongitude, MaxLongitude);

        var n = 1 << clampedZoom;
        var exactX = (clampedLon + 180.0) / 360.0 * n;
        var latRad = clampedLat * Math.PI / 180.0;
        var exactY = (1.0 - Math.Log(Math.Tan(latRad) + 1.0 / Math.Cos(latRad)) / Math.PI) / 2.0 * n;

        var centerX = Math.Clamp((int)Math.Floor(exactX), 0, n - 1);
        var centerY = Math.Clamp((int)Math.Floor(exactY), 0, n - 1);

        var offsetInTileX = (exactX - centerX) * TileSize;
        var offsetInTileY = (exactY - centerY) * TileSize;

        var gridCanvasLeft = -(TileSize + offsetInTileX);
        var gridCanvasTop = -(TileSize + offsetInTileY);

        var tiles = new List<TileCoordinate>(9);
        for (var row = 0; row < 3; row++)
        {
            for (var col = 0; col < 3; col++)
            {
                var tileX = ((centerX + col - 1) % n + n) % n;
                var tileY = Math.Clamp(centerY + row - 1, 0, n - 1);
                tiles.Add(new TileCoordinate(row, col, clampedZoom, tileX, tileY));
            }
        }

        return new CenteredTileGrid(clampedZoom, centerX, centerY, gridCanvasLeft, gridCanvasTop, tiles);
    }
}
