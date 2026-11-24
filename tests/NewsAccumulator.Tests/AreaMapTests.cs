using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Configuration;
using NewsAccumulator.Web.Models;
using NewsAccumulator.Web.Services;

namespace NewsAccumulator.Tests;

public class AreaMapTests
{
    private static readonly string Root = FindRoot();

    /// <summary>Each state's bounding box, as written into the generated outlines partial.</summary>
    private static readonly Dictionary<string, (double X1, double Y1, double X2, double Y2)> Boxes =
        Regex.Matches(File.ReadAllText(Path.Combine(Root, "src", "NewsAccumulator.Web", "Views", "Shared", "_AustraliaMapPaths.cshtml")),
                "data-state=\"(\\w+)\"[^>]*data-bbox=\"([\\d. ]+)\"")
            .ToDictionary(m => m.Groups[1].Value, m =>
            {
                var n = m.Groups[2].Value.Split(' ').Select(v => double.Parse(v, CultureInfo.InvariantCulture)).ToArray();
                return (n[0], n[1], n[2], n[3]);
            });

    [Theory]
    [InlineData("NSW", -33.87, 151.21)] // Sydney
    [InlineData("WA", -31.95, 115.86)]  // Perth
    [InlineData("NT", -12.46, 130.84)]  // Darwin
    [InlineData("TAS", -42.88, 147.33)] // Hobart
    [InlineData("VIC", -37.81, 144.96)] // Melbourne
    [InlineData("QLD", -19.26, 146.82)] // Townsville
    [InlineData("SA", -34.93, 138.60)]  // Adelaide
    [InlineData("ACT", -35.28, 149.13)] // Canberra
    public void The_projection_matches_the_generated_outlines(string state, double lat, double lon)
    {
        var (x, y) = MapProjection.Project(new GeoPoint(lat, lon));
        var b = Boxes[state];
        Assert.InRange(x, b.X1, b.X2);
        Assert.InRange(y, b.Y1, b.Y2);
    }

    [Fact]
    public void The_outlines_cover_every_state_and_territory() =>
        Assert.Equal(Locations.States.OrderBy(s => s), Boxes.Keys.OrderBy(s => s));

    [Fact]
    public void An_area_serving_two_states_is_listed_under_both()
    {
        var sources = new[]
        {
            new SourceDefinition { Id = "border", Name = "Border Mail", Location = "Albury–Wodonga", States = ["NSW", "VIC"], Latitude = -36.08, Longitude = 146.92 },
            new SourceDefinition { Id = "bendigo", Name = "Bendigo Advertiser", Location = "Bendigo", States = ["VIC"], Latitude = -36.76, Longitude = 144.28 },
            new SourceDefinition { Id = "abc", Name = "ABC", Location = Locations.Nationwide },
        };
        var map = MapRegions.Build(sources).ToDictionary(s => s.Code);

        Assert.Equal(["Albury–Wodonga"], map["NSW"].Regions.Select(r => r.Name));
        Assert.Equal(["Albury–Wodonga", "Bendigo"], map["VIC"].Regions.Select(r => r.Name));
        Assert.Empty(map["WA"].Regions);
        Assert.Equal("-36.1:146.9", map["NSW"].Regions[0].Value);
    }

    [Fact]
    public void Every_local_outlet_in_the_real_catalogue_is_on_the_map()
    {
        var catalog = new ConfigurationBuilder()
            .AddJsonFile(Path.Combine(Root, "src", "NewsAccumulator.Web", "sources.json"))
            .Build().GetSection("SourceCatalog").Get<SourceCatalog>()!;
        var map = MapRegions.Build(catalog.EnabledSources);

        foreach (var s in catalog.EnabledSources.Where(s => s.Point is not null && !s.IsNationwide))
            foreach (var st in s.States)
                Assert.Contains(map.Single(m => m.Code == st).Regions, r => r.Name == s.Location && r.Outlets.Contains(s.Name));

        // Every dot lands on the map.
        foreach (var r in map.SelectMany(m => m.Regions))
        {
            Assert.InRange(r.X, 0, MapProjection.Width);
            Assert.InRange(r.Y, 0, MapProjection.Height);
        }
    }

    private static string FindRoot([System.Runtime.CompilerServices.CallerFilePath] string path = "")
    {
        var dir = new DirectoryInfo(Path.GetDirectoryName(path)!);
        while (!File.Exists(Path.Combine(dir!.FullName, "NewsAccumulator.slnx"))) dir = dir.Parent;
        return dir.FullName;
    }
}
