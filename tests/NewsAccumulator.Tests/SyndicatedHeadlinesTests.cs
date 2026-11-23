using NewsAccumulator.Web.Models;
using NewsAccumulator.Web.Services;
using NewsAccumulator.Web.ViewModels;

namespace NewsAccumulator.Tests;

public class SyndicatedHeadlinesTests
{
    private static readonly OwnerGroup Acm = new() { Key = "acm", Name = "ACM" };
    private static readonly DateTime T0 = new(2026, 11, 24, 0, 0, 0, DateTimeKind.Utc);

    private static SourceDefinition Paper(string id, double lat, double lon, string state = "NSW") =>
        new() { Id = id, Name = id, Owner = "acm", Location = id, States = [state], Latitude = lat, Longitude = lon };

    private static readonly SourceDefinition Dubbo = Paper("daily-liberal", -32.25, 148.60);
    private static readonly SourceDefinition Bathurst = Paper("western-advocate", -33.42, 149.58);
    private static readonly SourceDefinition Newcastle = Paper("newcastle-herald", -32.93, 151.78);
    private static readonly SourceDefinition Bendigo = Paper("bendigo-advertiser", -36.76, 144.28, "VIC");

    private static ArticleView Article(int id, SourceDefinition s, string title, double hours) =>
        new(id, title, $"https://example.com/{id}", "", T0.AddHours(hours), s, Acm, Category.Local);

    private const string Shared = "Our cursive is cactus as handwriting gets worse";

    [Fact]
    public void Same_headline_is_one_group_and_different_headlines_stay_separate()
    {
        var groups = SyndicatedHeadlines.Group(
        [
            Article(1, Newcastle, Shared, 1),
            Article(2, Dubbo, "Our cursive is CACTUS, as handwriting gets worse!", 2), // same headline, different punctuation
            Article(3, Bendigo, Shared, 3),
            Article(4, Bathurst, "Bathurst council approves new library", 0),
        ], near: null);

        Assert.Equal(2, groups.Count);
        Assert.Equal([4], groups[0].Articles.Select(a => a.Id)); // ordered by first published
        Assert.Equal(3, groups[1].Count);
        Assert.True(groups[1].IsSyndicated);
        Assert.False(groups[0].IsSyndicated);
    }

    [Fact]
    public void Closest_outlet_to_the_reader_comes_first()
    {
        var reader = Proximity.Locate(new GeoPoint(-32.3, 148.6), [Dubbo, Bathurst, Newcastle, Bendigo]); // in Dubbo
        var group = Assert.Single(SyndicatedHeadlines.Group(
        [
            Article(1, Newcastle, Shared, 0),
            Article(2, Bendigo, Shared, 0),
            Article(3, Bathurst, Shared, 0),
            Article(4, Dubbo, Shared, 5),   // published last, but it's the reader's local paper
        ], reader));

        Assert.Equal(["daily-liberal", "western-advocate", "newcastle-herald", "bendigo-advertiser"],
            group.Articles.Select(a => a.Source.Id));
        Assert.Equal("daily-liberal", group.Lead.Source.Id);
    }

    [Fact]
    public void Without_a_location_the_first_to_publish_leads()
    {
        var group = Assert.Single(SyndicatedHeadlines.Group(
            [Article(1, Newcastle, Shared, 3), Article(2, Dubbo, Shared, 1), Article(3, Bendigo, Shared, 2)], near: null));
        Assert.Equal([2, 3, 1], group.Articles.Select(a => a.Id));
    }

    [Fact]
    public void Nationwide_outlets_rank_after_located_ones_and_same_state_ones()
    {
        var reader = Proximity.Locate(new GeoPoint(-32.3, 148.6), [Dubbo]);
        var nswWide = new SourceDefinition { Id = "nsw-wide", Name = "NSW-wide", Location = "NSW", States = ["NSW"] };
        var national = new SourceDefinition { Id = "national", Name = "National", Location = "Nationwide" };
        var ordered = SyndicatedHeadlines.Order(
            [Article(1, national, Shared, 0), Article(2, nswWide, Shared, 0), Article(3, Bendigo, Shared, 0)], reader);
        Assert.Equal(["bendigo-advertiser", "nsw-wide", "national"], ordered.Select(a => a.Source.Id));
    }
}
