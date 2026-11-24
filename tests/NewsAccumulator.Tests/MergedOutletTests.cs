using Microsoft.Extensions.Configuration;
using NewsAccumulator.Web.Models;

namespace NewsAccumulator.Tests;

/// <summary>One outlet read from several feeds (e.g. SBS), replacing outlets that used to be separate.</summary>
public class MergedOutletTests
{
    private static SourceCatalog Catalog(params SourceDefinition[] sources) => new()
    {
        Owners = [new OwnerGroup { Key = "o", Name = "Owner" }],
        Sources = [.. sources],
    };

    private static SourceDefinition Merged() => new()
    {
        Id = "news", Name = "News", Owner = "o", Location = Locations.Nationwide, FeedUrl = "https://example.com/feed",
        ExtraFeedUrls = ["https://example.com/australia/feed"], FormerIds = ["news-top", "news-australia"],
    };

    [Fact]
    public void Reads_every_feed_in_order() =>
        Assert.Equal(["https://example.com/feed", "https://example.com/australia/feed"], Merged().AllFeedUrls);

    [Fact]
    public void A_single_feed_outlet_reads_just_its_feed() =>
        Assert.Equal(["https://x.com/rss"], new SourceDefinition { FeedUrl = "https://x.com/rss" }.AllFeedUrls);

    [Fact]
    public void Articles_stored_under_a_former_id_belong_to_the_merged_outlet()
    {
        var catalog = Catalog(Merged());
        Assert.Equal("news", catalog.FindSource("news-australia")!.Id);
        Assert.Equal("news", catalog.FindSource("NEWS-TOP")!.Id);
        Assert.Null(catalog.FindSource("something-else"));
    }

    [Fact]
    public void A_former_id_still_in_use_is_an_error()
    {
        var stillThere = new SourceDefinition { Id = "news-top", Name = "Old", Owner = "o", Location = Locations.Nationwide, FeedUrl = "https://example.com/old" };
        Assert.Contains(Catalog(Merged(), stillThere).Validate(), e => e.Contains("former id 'news-top' is still used"));
    }

    [Fact]
    public void An_extra_feed_must_be_a_web_address()
    {
        var bad = Merged();
        bad.ExtraFeedUrls = ["not a url"];
        Assert.Contains(Catalog(bad).Validate(), e => e.Contains("extra feed"));
    }

    [Fact]
    public void Sbs_is_one_outlet_reading_both_its_feeds()
    {
        var dir = new DirectoryInfo(Path.GetDirectoryName(ThisFile())!);
        while (!File.Exists(Path.Combine(dir!.FullName, "NewsAccumulator.slnx"))) dir = dir.Parent;
        var catalog = new ConfigurationBuilder()
            .AddJsonFile(Path.Combine(dir.FullName, "src", "NewsAccumulator.Web", "sources.json"))
            .Build().GetSection("SourceCatalog").Get<SourceCatalog>()!;

        var sbs = Assert.Single(catalog.EnabledSources, s => s.Owner == "sbs");
        Assert.Equal("SBS News", sbs.Name);
        Assert.Equal(2, sbs.AllFeedUrls.Count());
        Assert.Same(sbs, catalog.FindSource("sbs-australia"));
    }

    private static string ThisFile([System.Runtime.CompilerServices.CallerFilePath] string path = "") => path;
}
