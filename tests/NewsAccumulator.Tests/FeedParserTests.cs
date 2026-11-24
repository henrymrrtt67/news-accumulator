using NewsAccumulator.Web.Services;

namespace NewsAccumulator.Tests;

public class FeedParserTests
{
    [Fact]
    public void Resolves_relative_links_against_the_sites_address()
    {
        // Woroni's feed: <link>/words/…/</link>, with the site in the channel's own <link>.
        var items = FeedParser.Parse("""<rss version="2.0"><channel><title>Woroni</title><link>https://www.woroni.com.au</link>"""
            + """<item><title>The 12th Juror</title><link>/words/the-12th-juror/</link></item></channel></rss>""");
        Assert.Equal("https://www.woroni.com.au/words/the-12th-juror/", Assert.Single(items).Url);
    }

    [Fact]
    public void Falls_back_to_the_feed_address_for_relative_links()
    {
        var items = FeedParser.Parse("""<rss version="2.0"><channel><title>T</title>"""
            + """<item><title>Story</title><link>/news/story</link></item></channel></rss>""", new Uri("https://example.com.au/feed/"));
        Assert.Equal("https://example.com.au/news/story", Assert.Single(items).Url);
    }

    [Fact]
    public void Absolute_links_are_left_alone()
    {
        var items = FeedParser.Parse("""<rss version="2.0"><channel><title>T</title><link>https://other.example</link>"""
            + """<item><title>Story</title><link>https://example.com.au/a</link></item></channel></rss>""");
        Assert.Equal("https://example.com.au/a", Assert.Single(items).Url);
    }

    [Theory]
    [InlineData("\t")]               // Times News Group's feeds
    [InlineData("\n\n  ")]
    [InlineData("﻿")]           // byte-order mark first: allowed by XML anyway
    [InlineData("\r\n﻿")]       // whitespace, then a byte-order mark
    public void Tolerates_whitespace_before_the_xml_declaration(string prefix)
    {
        var items = FeedParser.Parse(prefix + """<?xml version="1.0" encoding="UTF-8"?><rss version="2.0"><channel><title>T</title>"""
            + """<item><title>Hello</title><link>https://example.com/a</link><pubDate>Tue, 24 Nov 2026 04:00:24 +0000</pubDate></item></channel></rss>""");
        Assert.Equal("Hello", Assert.Single(items).Title);
    }

    [Fact]
    public void Parses_rss_items_with_html_descriptions()
    {
        const string xml = """
            <?xml version="1.0" encoding="UTF-8"?>
            <rss version="2.0"><channel><title>Test</title>
              <item>
                <title>Budget &amp; tax cuts: what it means</title>
                <link>https://example.com.au/news/budget?utm_source=rss#top</link>
                <description><![CDATA[<p>The <b>federal</b> budget&nbsp;was handed down.</p>]]></description>
                <pubDate>Sat, 21 Nov 2026 10:30:00 +1100</pubDate>
              </item>
              <item><title>No link, skipped</title></item>
            </channel></rss>
            """;

        var items = FeedParser.Parse(xml);

        var item = Assert.Single(items);
        Assert.Equal("Budget & tax cuts: what it means", item.Title);
        Assert.Equal("https://example.com.au/news/budget", item.Url);
        Assert.Equal("The federal budget was handed down.", item.Summary);
        Assert.Equal(new DateTime(2026, 11, 20, 23, 30, 0, DateTimeKind.Utc), item.PublishedUtc);
    }

    [Fact]
    public void Parses_atom_entries()
    {
        const string xml = """
            <feed xmlns="http://www.w3.org/2005/Atom">
              <title>Atom test</title>
              <entry>
                <title>Reef bleaching worsens</title>
                <link rel="alternate" href="https://example.org/reef"/>
                <summary>Scientists warn of a sixth mass event.</summary>
                <published>2026-11-20T08:00:00Z</published>
              </entry>
            </feed>
            """;

        var item = Assert.Single(FeedParser.Parse(xml));
        Assert.Equal("https://example.org/reef", item.Url);
        Assert.Equal(new DateTime(2026, 11, 20, 8, 0, 0, DateTimeKind.Utc), item.PublishedUtc);
    }

    [Theory]
    [InlineData("Sat, 21 Nov 2026 10:30:00 GMT", 2026, 11, 21, 10, 30)]
    [InlineData("Sat, 21 Nov 2026 10:30:00 AEDT", 2026, 11, 20, 23, 30)]
    [InlineData("Sat, 21 Nov 2026 10:30:00 +1000", 2026, 11, 21, 0, 30)]
    [InlineData("2026-11-21T10:30:00+11:00", 2026, 11, 20, 23, 30)]
    [InlineData("Fri, 21 Nov 2026 10:30:00 GMT", 2026, 11, 21, 10, 30)] // wrong weekday is tolerated
    public void Parses_common_date_formats(string input, int y, int mo, int d, int h, int mi)
    {
        Assert.Equal(new DateTime(y, mo, d, h, mi, 0, DateTimeKind.Utc), FeedParser.ParseDate(input));
    }

    [Fact]
    public void Unparseable_date_is_null() => Assert.Null(FeedParser.ParseDate("sometime last week"));

    [Fact]
    public void Reads_rss_and_atom_categories()
    {
        const string rss = """
            <rss version="2.0"><channel>
              <item><title>T</title><link>https://example.com/a</link>
                <category><![CDATA[Sport / Cricket]]></category><category>Life &amp; luxury</category><category>sport / cricket</category>
              </item>
            </channel></rss>
            """;
        Assert.Equal(["Sport / Cricket", "Life & luxury"], Assert.Single(FeedParser.Parse(rss)).Categories);

        const string atom = """
            <feed xmlns="http://www.w3.org/2005/Atom"><entry>
              <title>T</title><link href="https://example.org/a"/><category term="world"/><category term="x" label="Business"/>
            </entry></feed>
            """;
        Assert.Equal(["world", "Business"], Assert.Single(FeedParser.Parse(atom)).Categories);
    }
}
