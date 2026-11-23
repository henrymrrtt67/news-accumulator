using Microsoft.Extensions.Configuration;
using NewsAccumulator.Web.Models;
using NewsAccumulator.Web.Services;

namespace NewsAccumulator.Tests;

public class OwnershipCheckTests
{
    private static readonly DateTime Now = new(2026, 11, 24, 17, 0, 0, DateTimeKind.Utc);
    private static readonly OwnerGroup Acm = new() { Key = "acm", Name = "Australian Community Media", OwnershipMarkers = ["austcommunitymedia", "Australian Community Media"] };
    private static readonly OwnerGroup Seven = new() { Key = "seven", Name = "Seven Media Group", OwnershipMarkers = ["West Australian Newspapers"] };
    private static readonly OwnerGroup Guardian = new() { Key = "guardian", Name = "Guardian Media Group", OwnershipMarkers = ["Guardian News & Media"] };
    private static readonly OwnerGroup Independent = new() { Key = "independent", Name = "Independent" };
    private static readonly IReadOnlyList<OwnerGroup> Owners = [Acm, Seven, Guardian, Independent];

    private static SourceDefinition Source(string id, string owner, string feed, List<string>? markers = null) =>
        new() { Id = id, Name = id, Owner = owner, FeedUrl = feed, Location = "Somewhere", OwnershipMarkers = markers };

    private static OwnershipResult Analyse(SourceDefinition s, OwnerGroup owner, string html, string? finalUrl = null)
    {
        var site = OwnershipChecker.SiteFor(s);
        return OwnershipAnalyser.Analyse(s, owner, Owners, site, finalUrl is null ? site : new Uri(finalUrl), html, Now);
    }

    [Fact]
    public void Confirms_an_owner_whose_markers_are_on_the_page()
    {
        var r = Analyse(Source("bendigo", "acm", "https://www.bendigoadvertiser.com.au/rss.xml"), Acm,
            "<html><script src='https://cdn.austcommunitymedia.com.au/x.js'></script><p>News</p></html>");
        Assert.Equal(OwnershipStatus.Confirmed, r.Status);
        Assert.False(r.NeedsReview);
    }

    [Fact]
    public void Flags_a_paper_now_carrying_another_owners_markers()
    {
        // e.g. an ACM paper bought by Seven.
        var r = Analyse(Source("paper", "acm", "https://www.paper.com.au/rss.xml"), Acm,
            "<footer>© West Australian Newspapers Limited 2026</footer>");
        Assert.Equal(OwnershipStatus.Changed, r.Status);
        Assert.Contains("Seven Media Group", r.Detail);
        Assert.True(r.NeedsReview);
    }

    [Fact]
    public void Flags_a_paper_with_no_owner_markers_and_records_who_the_site_names()
    {
        // The Wimmera Mail-Times case: sold by ACM to a local publisher.
        var r = Analyse(Source("wimmera", "acm", "https://www.mailtimes.com.au/rss.xml"), Acm,
            "<footer><a>Careers at WMN</a> © Copyright Wimmera Mallee News 2023 Terms | Privacy</footer>");
        Assert.Equal(OwnershipStatus.Unconfirmed, r.Status);
        Assert.Equal("Wimmera Mallee News 2023", r.Copyright);
        Assert.True(r.NeedsReview);
    }

    [Fact]
    public void Flags_a_site_that_now_redirects_to_another_domain()
    {
        var r = Analyse(Source("kiama", "acm", "https://www.kiamaindependent.com.au/rss.xml"), Acm,
            "<p>austcommunitymedia</p>", finalUrl: "https://www.illawarramercury.com.au/");
        Assert.Equal(OwnershipStatus.Moved, r.Status);
        Assert.Equal("kiamaindependent.com.au now redirects to illawarramercury.com.au", r.Detail);
    }

    [Fact]
    public void A_www_redirect_is_not_a_move() =>
        Assert.Equal(OwnershipStatus.Confirmed, Analyse(Source("x", "acm", "https://example.com.au/rss.xml"), Acm,
            "Australian Community Media", finalUrl: "https://www.example.com.au/").Status);

    [Fact]
    public void Independent_outlets_use_their_own_markers()
    {
        var crikey = Source("crikey", "independent", "https://www.crikey.com.au/feed/", ["Private Media"]);
        Assert.Equal(OwnershipStatus.Confirmed, Analyse(crikey, Independent, "Copyright © 2026 Private Media Pty Ltd.").Status);
        Assert.Equal(OwnershipStatus.NoMarkers, Analyse(Source("other", "independent", "https://x.com.au/feed"), Independent, "hello").Status);
    }

    [Fact]
    public void Markers_match_through_html_entities()
    {
        var r = Analyse(Source("guardian-au", "guardian", "https://www.theguardian.com/australia-news/rss"), Guardian,
            "<p>© 2026 Guardian News &amp; Media Limited or its affiliated companies.</p>");
        Assert.Equal(OwnershipStatus.Confirmed, r.Status);
    }

    [Theory]
    [InlineData("<p>© 2026 Guardian News &amp; Media Limited or its affiliated companies. All rights reserved</p>", "Guardian News & Media Limited or its affiliated companies")]
    [InlineData("<p>Copyright © 2010–2026, The Conversation Media Group Ltd</p>", "The Conversation Media Group Ltd")]
    [InlineData("<p>The BBC case: Copyright Infringement claims</p><footer>© 2026 ABC Follow the ABC</footer>", "ABC Follow the ABC")]
    [InlineData("<p>Copyright © 2026 Subscribe</p>", "Subscribe")]
    [InlineData("<p>© All times AEDT (GMT +11)</p>", null)]
    [InlineData("<p>no notice here</p>", null)]
    public void Reads_the_copyright_holder(string html, string? expected) => Assert.Equal(expected, OwnershipAnalyser.Copyright(html));

    [Fact]
    public void Uses_the_site_url_when_the_feed_is_on_another_domain()
    {
        var riotact = new SourceDefinition { Id = "riotact", FeedUrl = "https://the-riotact.com/feed", SiteUrl = "https://region.com.au/" };
        Assert.Equal("https://region.com.au/", OwnershipChecker.SiteFor(riotact).ToString());
        Assert.Equal("https://www.smh.com.au/", OwnershipChecker.SiteFor(new SourceDefinition { FeedUrl = "https://www.smh.com.au/rss/feed.xml" }).ToString());
    }

    [Fact]
    public void Next_run_is_the_next_4am_in_sydney()
    {
        var zone = OwnershipCheckService.ResolveZone("Australia/Sydney");
        var four = new TimeOnly(4, 0);

        // 25 Nov 2026 01:00 AEDT (UTC+11) → same day 04:00 AEDT.
        var night = new DateTimeOffset(2026, 11, 24, 14, 0, 0, TimeSpan.Zero);
        Assert.Equal(new DateTimeOffset(2026, 11, 25, 4, 0, 0, TimeSpan.FromHours(11)), OwnershipCheckService.NextRun(night, four, zone));

        // 25 Nov 2026 09:00 AEDT → next day 04:00.
        var morning = new DateTimeOffset(2026, 11, 24, 22, 0, 0, TimeSpan.Zero);
        Assert.Equal(new DateTimeOffset(2026, 11, 26, 4, 0, 0, TimeSpan.FromHours(11)), OwnershipCheckService.NextRun(morning, four, zone));

        // Across the April daylight-saving change, the run stays at 04:00 local (now AEST, UTC+10).
        var beforeChange = new DateTimeOffset(2027, 4, 4, 12, 0, 0, TimeSpan.Zero);
        var next = OwnershipCheckService.NextRun(beforeChange, four, zone);
        Assert.Equal(4, TimeZoneInfo.ConvertTime(next, zone).Hour);
        Assert.Equal(TimeSpan.FromHours(10), next.Offset);
    }

    [Fact]
    public void The_store_keeps_results_and_reports_status_changes()
    {
        var path = Path.Combine(Path.GetTempPath(), $"ownership-{Guid.NewGuid():N}.json");
        try
        {
            var store = new OwnershipStore(path);
            var first = store.Save([new("a", OwnershipStatus.Confirmed, "ok", Now), new("b", OwnershipStatus.Confirmed, "ok", Now)], Now);
            Assert.Equal(2, first.Count); // both new

            var later = Now.AddDays(1);
            var second = new OwnershipStore(path).Save(
                [new("a", OwnershipStatus.Confirmed, "ok", later), new("b", OwnershipStatus.Changed, "now Seven", later)], later);

            var change = Assert.Single(second);
            Assert.Equal("b", change.Now.SourceId);
            Assert.Equal(OwnershipStatus.Confirmed, change.Before!.Status);

            var reloaded = new OwnershipStore(path).Load();
            Assert.Equal(later, reloaded.LastRunUtc);
            Assert.Equal(Now, reloaded.Results["a"].StatusSinceUtc);   // unchanged since the first run
            Assert.Equal(later, reloaded.Results["b"].StatusSinceUtc); // changed today
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Real_sources_all_have_ownership_markers()
    {
        var dir = new DirectoryInfo(Path.GetDirectoryName(ThisFile())!);
        while (!File.Exists(Path.Combine(dir!.FullName, "NewsAccumulator.slnx"))) dir = dir.Parent;
        var catalog = new ConfigurationBuilder()
            .AddJsonFile(Path.Combine(dir.FullName, "src", "NewsAccumulator.Web", "sources.json"))
            .Build().GetSection("SourceCatalog").Get<SourceCatalog>()!;

        foreach (var s in catalog.Sources)
        {
            var owner = catalog.FindOwner(s.Owner)!;
            Assert.True(OwnershipAnalyser.MarkersFor(s, owner).Count > 0, $"{s.Id} has no ownership markers");
        }
    }

    private static string ThisFile([System.Runtime.CompilerServices.CallerFilePath] string path = "") => path;
}
