namespace NewsAccumulator.Web.Services;

/// <summary>
/// Places points on the front page's map of Australia (an SVG, viewBox 0 0 <see cref="Width"/> <see cref="Height"/>).
/// A simple equirectangular projection, with longitude shrunk by cos(27°S) so the country isn't stretched sideways.
/// The state outlines in Views/Shared/_AustraliaMapPaths.cshtml were made with the same numbers by
/// scripts/build-au-map.mjs; change both together.
/// </summary>
public static class MapProjection
{
    public const double MinLon = 112.5, MaxLon = 154.5, MaxLat = -9.5, MinLat = -44.0;
    public const double Width = 1000;

    private static readonly double LonFactor = Math.Cos(27 * Math.PI / 180);
    public static readonly double Scale = Width / ((MaxLon - MinLon) * LonFactor);
    public static readonly double Height = Math.Round((MaxLat - MinLat) * Scale);

    public static (double X, double Y) Project(GeoPoint p) =>
        ((p.Longitude - MinLon) * LonFactor * Scale, (MaxLat - p.Latitude) * Scale);
}
