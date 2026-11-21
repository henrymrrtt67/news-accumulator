using System.Globalization;
using NewsAccumulator.Web.Models;
using NewsAccumulator.Web.ViewModels;

namespace NewsAccumulator.Web.Services;

/// <summary>A point on the map. Users' points are rounded to 0.1° (about 10 km) before they're stored.</summary>
public sealed record GeoPoint(double Latitude, double Longitude)
{
    private const double EarthRadiusKm = 6371;

    /// <summary>Parses "lat:lon" (the cookie format). Null unless it's a real coordinate.</summary>
    public static GeoPoint? Parse(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var parts = value.Split(':');
        if (parts.Length != 2
            || !double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var lat)
            || !double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var lon)
            || double.IsNaN(lat) || double.IsNaN(lon)
            || lat is < -90 or > 90 || lon is < -180 or > 180)
            return null;
        return new GeoPoint(lat, lon);
    }

    /// <summary>Rounded to one decimal place, so the stored value can't pinpoint anyone.</summary>
    public GeoPoint Rounded() => new(Math.Round(Latitude, 1), Math.Round(Longitude, 1));

    public string ToValue() => string.Create(CultureInfo.InvariantCulture, $"{Latitude:0.0}:{Longitude:0.0}");

    /// <summary>Great-circle distance (haversine).</summary>
    public double DistanceKm(GeoPoint other)
    {
        static double Rad(double d) => d * Math.PI / 180;
        var dLat = Rad(other.Latitude - Latitude);
        var dLon = Rad(other.Longitude - Longitude);
        var a = Math.Pow(Math.Sin(dLat / 2), 2)
              + Math.Cos(Rad(Latitude)) * Math.Cos(Rad(other.Latitude)) * Math.Pow(Math.Sin(dLon / 2), 2);
        return 2 * EarthRadiusKm * Math.Asin(Math.Min(1, Math.Sqrt(a)));
    }
}

public enum ProximityTier { NearYou = 0, YourState = 1, Elsewhere = 2 }

/// <summary>How "near me" was set: detected from the browser on page load, chosen by the reader, or turned off.</summary>
public enum NearMode { Auto, Manual, Off }

/// <summary>
/// The reader's near-me choice, as stored in the cookie: "auto:lat:lon", "manual:lat:lon" or "off".
/// No cookie means nothing is known yet, so the page tries to detect the location.
/// </summary>
public sealed record NearPreference(NearMode Mode, GeoPoint? Point)
{
    public static readonly NearPreference Off = new(NearMode.Off, null);

    /// <summary>The point to promote news around, or null when near-me isn't active.</summary>
    public GeoPoint? ActivePoint => Mode == NearMode.Off ? null : Point;

    public static NearPreference? Parse(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        if (value == "off") return Off;
        var split = value.IndexOf(':');
        if (split < 0) return null;
        var mode = value[..split] switch { "auto" => NearMode.Auto, "manual" => NearMode.Manual, _ => (NearMode?)null };
        return mode is { } m && GeoPoint.Parse(value[(split + 1)..]) is { } point ? new NearPreference(m, point) : null;
    }

    public string ToValue() => Mode switch
    {
        NearMode.Off => "off",
        NearMode.Auto => "auto:" + Point!.ToValue(),
        _ => "manual:" + Point!.ToValue(),
    };
}

/// <summary>Where the user is, in terms of the outlets we read.</summary>
public sealed record UserArea(
    GeoPoint Point,
    SourceDefinition? NearestOutlet,
    double? NearestKm,
    IReadOnlyList<string> States)
{
    /// <summary>A name for the user's area ("Bendigo &amp; central Victoria"), or null if no outlet is close.</summary>
    public string? Name => NearestOutlet?.Location;
}

/// <summary>How close a story is to the user, and which outlet makes it so.</summary>
public sealed record StoryProximity(ProximityTier Tier, SourceDefinition? Outlet, double? DistanceKm);

/// <summary>
/// Promotes the stories closest to the user. A story is "near you" when an outlet based within
/// <see cref="NearRadiusKm"/> covers it, and "your state" when an outlet serving the user's state does.
/// </summary>
public static class Proximity
{
    /// <summary>An outlet based this close to the user counts as local.</summary>
    public const double NearRadiusKm = 150;

    /// <summary>The user's state is taken from the nearest outlet, if it's at least this close.</summary>
    public const double StateRadiusKm = 300;

    /// <summary>Near-you stories are ordered by outlet distance in steps this size, then by the page's normal order.</summary>
    private const double DistanceStepKm = 25;

    public static UserArea Locate(GeoPoint point, IEnumerable<SourceDefinition> sources)
    {
        var nearest = sources
            .Where(s => s.Point is not null)
            .Select(s => (Source: s, Km: s.Point!.DistanceKm(point)))
            .OrderBy(x => x.Km)
            .FirstOrDefault();

        return nearest.Source is not null && nearest.Km <= StateRadiusKm
            ? new UserArea(point, nearest.Source, nearest.Km, nearest.Source.States)
            : new UserArea(point, null, null, []);
    }

    public static StoryProximity ForStory(Story story, UserArea area)
    {
        var near = story.Articles
            .Select(a => a.Source)
            .Where(s => s.Point is not null)
            .Select(s => (Source: s, Km: s.Point!.DistanceKm(area.Point)))
            .Where(x => x.Km <= NearRadiusKm)
            .OrderBy(x => x.Km)
            .FirstOrDefault();
        if (near.Source is not null)
            return new StoryProximity(ProximityTier.NearYou, near.Source, near.Km);

        var inState = story.Articles
            .Select(a => a.Source)
            .FirstOrDefault(s => s.States.Intersect(area.States).Any());
        return inState is not null
            ? new StoryProximity(ProximityTier.YourState, inState, null)
            : new StoryProximity(ProximityTier.Elsewhere, null, null);
    }

    /// <summary>
    /// Reorders stories nearest first: near-you stories (closest outlet first), then your-state stories, then the
    /// rest. The sort is stable, so within each group the incoming order (coverage or recency) is kept.
    /// </summary>
    public static IEnumerable<Story> Promote(IEnumerable<Story> stories, UserArea area)
    {
        return stories
            .Select(s => (Story: s, P: ForStory(s, area)))
            .OrderBy(x => x.P.Tier)
            .ThenBy(x => x.P.DistanceKm is { } km ? Math.Floor(km / DistanceStepKm) : 0)
            .Select(x => x.Story);
    }
}
