using NewsAccumulator.Web.Services;

namespace NewsAccumulator.Tests;

public class CategoriserTests
{
    [Theory]
    // Feed tags as Nine, SBS, ABC and the AFR send them.
    [InlineData("smh", "Sport / Cricket", Category.Sport)]
    [InlineData("smh", "National / Victoria", Category.Local)]
    [InlineData("afr", "World / North America", Category.World)]
    [InlineData("afr", "Markets / Equity markets", Category.Business)]
    [InlineData("sbs-news", "World", Category.World)]
    [InlineData("sbs-news", "Australia", Category.Local)]
    [InlineData("abc-top", "World Politics|War", Category.World)]
    [InlineData("abc-justin", "Stock Market|Unemployment", Category.Business)]
    [InlineData("abc-justin", "Crime|Police|Courts", Category.Local)]
    public void Uses_feed_tags(string source, string tags, Category expected)
    {
        var c = Categoriser.Classify(source, "https://example.com/a/b/slug", Categoriser.SplitTags(tags), "Headline", "");
        Assert.Equal(expected, c);
    }

    [Theory]
    [InlineData("https://7news.com.au/sport/afl/some-story-c-123", Category.Sport)]
    [InlineData("https://www.perthnow.com.au/news/world/some-story-c-123", Category.World)]
    [InlineData("https://www.perthnow.com.au/news/business/some-story-c-123", Category.Business)]
    [InlineData("https://thewest.com.au/news/kalgoorlie-miner/some-story-c-123", Category.Local)]
    [InlineData("https://www.theguardian.com/australia-news/2026/nov/21/story", Category.Local)]
    [InlineData("https://www.theguardian.com/world/2026/nov/21/story", Category.World)]
    [InlineData("https://www.afr.com/companies/retail/story-20261121-p5abc", Category.Business)]
    public void Uses_url_sections(string url, Category expected)
    {
        Assert.Equal(expected, Categoriser.Classify("x", url, [], "Headline", ""));
    }

    [Fact]
    public void Url_slug_is_not_a_section()
    {
        // "/news/world-cup-draw" — the slug mentions world, but the section is just "news".
        Assert.Equal(Category.Local, Categoriser.Classify("x", "https://7news.com.au/news/world-cup-draw", [], "Council meeting", ""));
    }

    [Theory]
    [InlineData("Matildas name squad for Olympic qualifiers", Category.Sport)]
    [InlineData("ASX slumps as RBA holds interest rates", Category.Business)]
    [InlineData("Ukraine says Russian drones hit Kyiv", Category.World)]
    [InlineData("Man charged after Bondi stabbing", Category.Local)]
    [InlineData("Socceroos qualify for World Cup", Category.Sport)] // "world" alone mustn't win
    public void Falls_back_to_headline_keywords(string title, Category expected)
    {
        Assert.Equal(expected, Categoriser.Classify("canberra-times", "https://www.canberratimes.com.au/story/123/slug/", [], title, ""));
    }

    [Fact]
    public void Afr_leans_business_without_other_signals()
    {
        Assert.Equal(Category.Business, Categoriser.Classify("afr", "https://www.afr.com/story", [], "Chanticleer: a quiet week", ""));
    }

    [Fact]
    public void Tags_outweigh_headline_keywords()
    {
        // An Australian story that mentions Trump in the headline, tagged National by the publisher.
        var c = Categoriser.Classify("smh", "https://www.smh.com.au/national/story", ["National / NSW"], "NSW farmers react to Trump", "");
        Assert.Equal(Category.Local, c);
    }

    [Fact]
    public void Story_takes_majority_and_lead_breaks_ties()
    {
        Assert.Equal(Category.Sport, Categoriser.ForStory([Category.Sport, Category.Sport, Category.Local], Category.Local));
        Assert.Equal(Category.World, Categoriser.ForStory([Category.World, Category.Business], Category.World));
        Assert.Equal(Category.Business, Categoriser.ForStory([Category.World, Category.Business], Category.Business));
    }

    [Theory]
    [InlineData("local", Category.Local)]
    [InlineData("Sport", Category.Sport)]
    [InlineData("nonsense", null)]
    [InlineData("7", null)]
    [InlineData(null, null)]
    public void Parses_slugs(string? slug, Category? expected) => Assert.Equal(expected, Categoriser.FromSlug(slug));

    [Fact]
    public void Joins_and_splits_tags()
    {
        var joined = Categoriser.JoinTags(["Sport / Cricket", "sport / cricket", " ", "A|B"]);
        Assert.Equal("Sport / Cricket|A/B", joined);
        Assert.Equal(["Sport / Cricket", "A/B"], Categoriser.SplitTags(joined));
        Assert.True(Categoriser.JoinTags(Enumerable.Repeat("x", 1).Concat(Enumerable.Range(0, 200).Select(i => $"tag {i}"))).Length <= Categoriser.MaxStoredTagsLength);
    }
}
