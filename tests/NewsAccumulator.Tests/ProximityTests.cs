using NewsAccumulator.Web.Models;
using NewsAccumulator.Web.Services;
using NewsAccumulator.Web.ViewModels;

namespace NewsAccumulator.Tests;

public class ProximityTests
{
    private static readonly OwnerGroup Owner = new() { Key = "o", Name = "Owner" };

    private static SourceDefinition Local(string id, string location, string state, double lat, double lon) =>
        new() { Id = id, Name = id, Location = location, States = [state], Latitude = lat, Longitude = lon };

    private static readonly SourceDefinition National = new() { Id = "abc", Name = "ABC", Location = "Nationwide" };
    private static readonly SourceDefinition TheAge = Local("age", "Melbourne & Victoria", "VIC", -37.81, 144.96);
    private static readonly SourceDefinition Bendigo = Local("bendigo", "Bendigo & central Victoria", "VIC", -36.76, 144.28);
    private static readonly SourceDefinition Warrnambool = Local("standard", "Warrnambool", "VIC", -38.38, 142.48);
    private static readonly SourceDefinition Smh = Local("smh", "Sydney & NSW", "NSW", -33.87, 151.21);
    private static readonly SourceDefinition[] All = [National, TheAge, Bendigo, Warrnambool, Smh];

    private static readonly GeoPoint InBendigo = new(-36.8, 144.3);
    private static readonly GeoPoint InAdelaide = new(-34.9, 138.6);

    private static Story StoryFrom(int id, params SourceDefinition[] sources) => new(id,
        Article(id * 10, sources[0]),
        sources.Select((s, i) => Article(id * 10 + i, s)).ToList(), [Owner], [], Category.Local);

    private static ArticleView Article(int id, SourceDefinition s) =>
        new(id, "t", "u", "", DateTime.UtcNow, s, Owner, Category.Local);

    [Theory]
    [InlineData("-36.8:144.3", -36.8, 144.3)]
    [InlineData("-36.76123:144.28", -36.76123, 144.28)]
    public void Parses_points(string value, double lat, double lon) => Assert.Equal(new GeoPoint(lat, lon), GeoPoint.Parse(value));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("-36.8,144.3")]
    [InlineData("abc:def")]
    [InlineData("-99:144")]
    [InlineData("NaN:144")]
    [InlineData("-36.8:144.3:1")]
    public void Rejects_bad_points(string? value) => Assert.Null(GeoPoint.Parse(value));

    [Fact]
    public void Rounds_to_about_ten_kilometres() =>
        Assert.Equal("-36.8:144.3", new GeoPoint(-36.76123, 144.28456).Rounded().ToValue());

    [Fact]
    public void Measures_distance() =>
        Assert.InRange(Smh.Point!.DistanceKm(TheAge.Point!), 700, 730); // Sydney–Melbourne is about 713 km

    [Fact]
    public void Locates_the_reader_by_nearest_outlet()
    {
        var area = Proximity.Locate(InBendigo, All);
        Assert.Same(Bendigo, area.NearestOutlet);
        Assert.Equal(["VIC"], area.States);
        Assert.Equal("Bendigo & central Victoria", area.Name);
    }

    [Fact]
    public void Reader_far_from_every_outlet_gets_no_area()
    {
        var area = Proximity.Locate(InAdelaide, All); // no SA outlets; Warrnambool is ~500 km away
        Assert.Null(area.NearestOutlet);
        Assert.Empty(area.States);
    }

    [Fact]
    public void Classifies_stories_by_closest_covering_outlet()
    {
        var area = Proximity.Locate(InBendigo, All);
        Assert.Equal(ProximityTier.NearYou, Proximity.ForStory(StoryFrom(1, National, Bendigo), area).Tier);
        Assert.Equal(ProximityTier.NearYou, Proximity.ForStory(StoryFrom(2, TheAge), area).Tier);      // ~130 km
        Assert.Equal(ProximityTier.YourState, Proximity.ForStory(StoryFrom(3, Warrnambool), area).Tier); // ~200 km, VIC
        Assert.Equal(ProximityTier.Elsewhere, Proximity.ForStory(StoryFrom(4, Smh), area).Tier);
        Assert.Equal(ProximityTier.Elsewhere, Proximity.ForStory(StoryFrom(5, National), area).Tier);
    }

    [Fact]
    public void Promotes_nearest_first_and_keeps_order_within_each_group()
    {
        var area = Proximity.Locate(InBendigo, All);
        // Incoming order (e.g. newest first): 1..6
        var stories = new[]
        {
            StoryFrom(1, National), StoryFrom(2, Smh), StoryFrom(3, TheAge),
            StoryFrom(4, Warrnambool), StoryFrom(5, Bendigo), StoryFrom(6, Bendigo, National),
        };

        var ids = Proximity.Promote(stories, area).Select(s => s.Id).ToArray();

        // Bendigo outlet (0 km) first, then The Age (~130 km), then the rest of VIC, then everything else in order.
        Assert.Equal([5, 6, 3, 4, 1, 2], ids);
    }

    [Fact]
    public void Promote_changes_nothing_when_no_outlet_is_near()
    {
        var area = Proximity.Locate(InAdelaide, All);
        var stories = new[] { StoryFrom(1, National), StoryFrom(2, Smh), StoryFrom(3, Bendigo) };
        Assert.Equal([1, 2, 3], Proximity.Promote(stories, area).Select(s => s.Id).ToArray());
    }

    [Fact]
    public void Location_check_validates_coordinates()
    {
        var catalog = new SourceCatalog
        {
            Owners = [Owner],
            Sources =
            [
                new() { Id = "a", Owner = "o", Location = "Nationwide", Latitude = -35, Longitude = 149 },
                new() { Id = "b", Owner = "o", Location = "Bendigo", States = ["VIC"], Latitude = -36.76 },
                new() { Id = "c", Owner = "o", Location = "Bendigo", States = ["VIC"], Latitude = 36.76, Longitude = 144.28 },
            ],
        };
        var errors = catalog.Validate();
        Assert.Contains(errors, e => e.StartsWith("a:") && e.Contains("nationwide outlets have no home town"));
        Assert.Contains(errors, e => e.StartsWith("b:") && e.Contains("both Latitude and Longitude"));
        Assert.Contains(errors, e => e.StartsWith("c:") && e.Contains("outside Australia"));
    }
}

public class NearPreferenceTests
{
    [Theory]
    [InlineData("auto:-36.8:144.3", NearMode.Auto)]
    [InlineData("manual:-33.9:151.2", NearMode.Manual)]
    [InlineData("off", NearMode.Off)]
    public void Parses_and_round_trips(string value, NearMode mode)
    {
        var p = NearPreference.Parse(value)!;
        Assert.Equal(mode, p.Mode);
        Assert.Equal(value, p.ToValue());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("-36.8:144.3")]      // old format: forget it and detect again
    [InlineData("auto:")]
    [InlineData("auto:nowhere")]
    [InlineData("sometimes:-36.8:144.3")]
    public void Unknown_values_mean_nothing_stored(string? value) => Assert.Null(NearPreference.Parse(value));

    [Fact]
    public void Off_has_no_active_point()
    {
        Assert.Null(NearPreference.Off.ActivePoint);
        Assert.NotNull(NearPreference.Parse("auto:-36.8:144.3")!.ActivePoint);
    }
}
