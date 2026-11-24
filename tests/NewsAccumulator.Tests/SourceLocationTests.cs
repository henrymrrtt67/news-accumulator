using Microsoft.Extensions.Configuration;
using NewsAccumulator.Web.Models;
using NewsAccumulator.Web.Services;
using NewsAccumulator.Web.ViewModels;

namespace NewsAccumulator.Tests;

public class SourceLocationTests
{
    private static SourceCatalog LoadRealCatalog([System.Runtime.CompilerServices.CallerFilePath] string thisFile = "")
    {
        // Walk up from this test file to the repo root, then read the real sources.json.
        var dir = new DirectoryInfo(Path.GetDirectoryName(thisFile)!);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "NewsAccumulator.slnx"))) dir = dir.Parent;
        Assert.NotNull(dir);
        var path = Path.Combine(dir.FullName, "src", "NewsAccumulator.Web", "sources.json");

        var config = new ConfigurationBuilder().AddJsonFile(path).Build();
        return config.GetSection("SourceCatalog").Get<SourceCatalog>()!;
    }

    [Fact]
    public void Real_sources_pass_the_location_check()
    {
        var catalog = LoadRealCatalog();
        Assert.NotEmpty(catalog.Sources);
        Assert.Empty(catalog.Validate());
    }

    [Theory]
    [InlineData("abc-top")]
    [InlineData("sbs-news")]
    [InlineData("7news")]
    [InlineData("guardian-au")]
    [InlineData("afr")]
    public void Major_national_outlets_are_nationwide(string id)
    {
        var source = LoadRealCatalog().FindSource(id)!;
        Assert.True(source.IsNationwide);
        Assert.Equal(Locations.Nationwide, source.Location);
    }

    [Theory]
    [InlineData("smh", "NSW")]
    [InlineData("the-age", "VIC")]
    [InlineData("the-west", "WA")]
    [InlineData("bendigo-advertiser", "VIC")]
    public void City_and_regional_papers_have_a_home_state(string id, string state)
    {
        var source = LoadRealCatalog().FindSource(id)!;
        Assert.False(source.IsNationwide);
        Assert.Contains(state, source.States);
    }

    private static SourceCatalog Catalog(params SourceDefinition[] sources) => new()
    {
        Owners = [new OwnerGroup { Key = "o", Name = "Owner" }],
        Sources = [.. sources],
    };

    [Fact]
    public void Flags_a_missing_location()
    {
        var errors = Catalog(new SourceDefinition { Id = "x", Owner = "o" }).Validate();
        Assert.Contains(errors, e => e.Contains("Location is missing"));
    }

    [Fact]
    public void Flags_an_area_without_states()
    {
        var errors = Catalog(new SourceDefinition { Id = "x", Owner = "o", Location = "Bendigo" }).Validate();
        Assert.Contains(errors, e => e.Contains("no States are listed"));
    }

    [Fact]
    public void Flags_nationwide_with_states()
    {
        var errors = Catalog(new SourceDefinition { Id = "x", Owner = "o", Location = "Nationwide", States = ["VIC"] }).Validate();
        Assert.Contains(errors, e => e.Contains("but States are listed"));
    }

    [Fact]
    public void Flags_unknown_state_codes_owners_and_duplicate_ids()
    {
        var errors = Catalog(
            new SourceDefinition { Id = "x", Owner = "o", Location = "Somewhere", States = ["Victoria"] },
            new SourceDefinition { Id = "X", Owner = "nobody", Location = "Nationwide" }).Validate();
        Assert.Contains(errors, e => e.Contains("'Victoria' is not a state"));
        Assert.Contains(errors, e => e.Contains("owner 'nobody'"));
        Assert.Contains(errors, e => e.Contains("used more than once"));
    }

    [Theory]
    [InlineData("vic", "VIC")]
    [InlineData("Nationwide", "nationwide")]
    [InlineData("Victoria", null)]
    [InlineData(null, null)]
    public void Normalises_location_keys(string? input, string? expected) => Assert.Equal(expected, Locations.Normalise(input));

    [Fact]
    public void Location_filter_keeps_stories_covered_by_an_outlet_serving_that_location()
    {
        var owner = new OwnerGroup { Key = "o", Name = "Owner" };
        var national = new SourceDefinition { Id = "n", Location = "Nationwide" };
        var bendigo = new SourceDefinition { Id = "b", Location = "Bendigo", States = ["VIC"] };
        var border = new SourceDefinition { Id = "bm", Location = "Albury-Wodonga", States = ["NSW", "VIC"] };

        Story StoryFrom(int id, params SourceDefinition[] sources) => new(id, Article(id, sources[0]),
            sources.Select((s, i) => Article(id * 10 + i, s)).ToList(), [owner], [], Category.Local);
        ArticleView Article(int id, SourceDefinition s) => new(id, "t", "u", "", DateTime.UtcNow, s, owner, Category.Local);

        var stories = new[] { StoryFrom(1, national), StoryFrom(2, bendigo, national), StoryFrom(3, border) };
        int[] Ids(string? loc) => StoryService.Filter(stories, new StoryFilter(StoryView.Latest, Location: loc)).Select(s => s.Id).ToArray();

        Assert.Equal([2, 3], Ids("VIC"));
        Assert.Equal([3], Ids("NSW"));
        Assert.Equal([1, 2], Ids("nationwide"));
        Assert.Equal([1, 2, 3], Ids(null));
    }

    [Fact]
    public void Local_only_hides_stories_covered_only_by_nationwide_outlets()
    {
        var owner = new OwnerGroup { Key = "o", Name = "Owner" };
        var national = new SourceDefinition { Id = "n", Location = "Nationwide" };
        var bendigo = new SourceDefinition { Id = "b", Location = "Bendigo", States = ["VIC"] };
        var smh = new SourceDefinition { Id = "s", Location = "Sydney & NSW", States = ["NSW"] };
        ArticleView Article(int id, SourceDefinition s) => new(id, "t", "u", "", DateTime.UtcNow, s, owner, Category.Local);
        Story StoryFrom(int id, params SourceDefinition[] sources) => new(id, Article(id, sources[0]),
            sources.Select((s, i) => Article(id * 10 + i, s)).ToList(), [owner], [], Category.Local);

        var stories = new[] { StoryFrom(1, national), StoryFrom(2, national, bendigo), StoryFrom(3, smh), StoryFrom(4, national, national) };
        int[] Ids(StoryFilter f) => StoryService.Filter(stories, f).Select(s => s.Id).ToArray();

        Assert.Equal([2, 3], Ids(new StoryFilter(StoryView.Latest, LocalOnly: true)));
        Assert.Equal([2], Ids(new StoryFilter(StoryView.Latest, LocalOnly: true, Location: "VIC")));
        Assert.Equal([1, 2, 3, 4], Ids(new StoryFilter(StoryView.Latest)));
    }
}
