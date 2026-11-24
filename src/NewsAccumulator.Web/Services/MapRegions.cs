using NewsAccumulator.Web.Models;

namespace NewsAccumulator.Web.Services;

/// <summary>An area the reader can pick on the map: a local outlet's home town, named by the area it serves.</summary>
public sealed record MapRegion(string Name, GeoPoint Point, double X, double Y, IReadOnlyList<string> Outlets)
{
    /// <summary>The value /near takes for this area ("lat:lon").</summary>
    public string Value => Point.ToValue();
}

/// <summary>A state or territory on the map, with the areas we have local outlets for.</summary>
public sealed record MapState(string Code, string Name, IReadOnlyList<MapRegion> Regions);

public static class MapRegions
{
    public static readonly IReadOnlyDictionary<string, string> StateNames = new Dictionary<string, string>
    {
        ["ACT"] = "Australian Capital Territory",
        ["NSW"] = "New South Wales",
        ["NT"] = "Northern Territory",
        ["QLD"] = "Queensland",
        ["SA"] = "South Australia",
        ["TAS"] = "Tasmania",
        ["VIC"] = "Victoria",
        ["WA"] = "Western Australia",
    };

    /// <summary>
    /// Every state and territory (in <see cref="Locations.States"/> order), each with the areas served by local
    /// outlets based there. Outlets sharing a Location are one area. An area serving more than one state
    /// (e.g. Albury–Wodonga) is listed under each.
    /// </summary>
    public static IReadOnlyList<MapState> Build(IEnumerable<SourceDefinition> sources)
    {
        var regions = sources
            .Where(s => s.Point is not null && !s.IsNationwide)
            .GroupBy(s => s.Location)
            .Select(g =>
            {
                var point = g.First().Point!;
                var (x, y) = MapProjection.Project(point);
                var region = new MapRegion(g.Key, point, Math.Round(x, 1), Math.Round(y, 1),
                    g.Select(s => s.Name).Distinct().OrderBy(n => n).ToList());
                return (Region: region, States: g.SelectMany(s => s.States).Distinct().ToList());
            })
            .ToList();

        return Locations.States
            .Select(code => new MapState(code, StateNames[code], regions
                .Where(r => r.States.Contains(code))
                .Select(r => r.Region)
                .OrderBy(r => r.Name, StringComparer.OrdinalIgnoreCase)
                .ToList()))
            .ToList();
    }
}
