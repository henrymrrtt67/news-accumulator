using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace NewsAccumulator.Web.Services;

public sealed record FeedItem(string Title, string Url, string Summary, DateTime? PublishedUtc)
{
    /// <summary>Publisher section/topic tags: RSS &lt;category&gt; text or Atom &lt;category term&gt;.</summary>
    public IReadOnlyList<string> Categories { get; init; } = [];
}

/// <summary>
/// A tolerant RSS 2.0 / RSS 1.0 (RDF) / Atom parser. Matches elements by
/// local name so namespace quirks don't matter, and copes with the many
/// non-standard date formats publishers use.
/// </summary>
public static partial class FeedParser
{
    public const int MaxSummaryLength = 280;

    /// <param name="feedUrl">Where the feed came from, used to resolve relative article links if the feed doesn't give its site's address.</param>
    public static IReadOnlyList<FeedItem> Parse(Stream xml, Uri? feedUrl = null)
    {
        var settings = new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Ignore, // never resolve external entities
            XmlResolver = null,
            IgnoreComments = true,
        };
        using var trimmed = SkipLeadingWhitespace(xml);
        using var reader = XmlReader.Create(trimmed, settings);
        return Parse(XDocument.Load(reader), feedUrl);
    }

    /// <summary>
    /// Some feeds (WordPress sites with a misbehaving plugin, e.g. Times News Group's) send whitespace before the
    /// &lt;?xml declaration, which strict XML parsers reject. Browsers and feed readers ignore it, so we do too.
    /// A byte-order mark is kept only if it's the very first thing, where the parser expects it.
    /// </summary>
    private static MemoryStream SkipLeadingWhitespace(Stream xml)
    {
        var buffer = new MemoryStream();
        xml.CopyTo(buffer);
        var bytes = buffer.GetBuffer();
        var length = (int)buffer.Length;
        var start = 0;
        while (start < length)
        {
            if (bytes[start] is (byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n') start++;
            else if (start > 0 && start + 2 < length && bytes[start] == 0xEF && bytes[start + 1] == 0xBB && bytes[start + 2] == 0xBF) start += 3;
            else break;
        }
        return new MemoryStream(bytes, start, length - start, writable: false);
    }

    public static IReadOnlyList<FeedItem> Parse(string xml, Uri? feedUrl = null)
    {
        using var stream = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(xml));
        return Parse(stream, feedUrl);
    }

    public static IReadOnlyList<FeedItem> Parse(XDocument doc, Uri? feedUrl = null)
    {
        var root = doc.Root ?? throw new FormatException("Feed has no root element.");
        var isAtom = root.Name.LocalName == "feed";
        var entries = root.Descendants().Where(e => e.Name.LocalName == (isAtom ? "entry" : "item"));
        // Base for relative article links (e.g. Woroni's "/words/…"): the site address the feed gives, else the feed's own URL.
        var siteLink = isAtom ? AtomLink(root) : root.Elements().FirstOrDefault(c => c.Name.LocalName == "channel") is { } channel ? Child(channel, "link") : null;
        var baseUri = Uri.TryCreate(siteLink, UriKind.Absolute, out var site) && site.Scheme.StartsWith("http") ? site : feedUrl;

        var items = new List<FeedItem>();
        foreach (var e in entries)
        {
            var title = TextTools.ToPlainText(Child(e, "title"));
            var url = isAtom ? AtomLink(e) : Child(e, "link") ?? PermalinkGuid(e);
            if (url is not null && baseUri is not null && !Uri.IsWellFormedUriString(url, UriKind.Absolute)
                && Uri.TryCreate(baseUri, url, out var resolved))
                url = resolved.ToString();
            url = TextTools.NormaliseUrl(url);
            if (string.IsNullOrWhiteSpace(title) || url is null) continue;

            var summaryHtml = isAtom
                ? Child(e, "summary") ?? Child(e, "content")
                : Child(e, "description") ?? Child(e, "encoded");
            var summary = TextTools.Truncate(TextTools.ToPlainText(summaryHtml), MaxSummaryLength);
            if (summary.Equals(title, StringComparison.OrdinalIgnoreCase)) summary = "";

            var date = ParseDate(isAtom
                ? Child(e, "published") ?? Child(e, "updated")
                : Child(e, "pubDate") ?? Child(e, "date") ?? Child(e, "updated"));

            items.Add(new FeedItem(TextTools.Truncate(title, 300), url, summary, date) { Categories = Categories(e) });
        }
        return items;
    }

    private static List<string> Categories(XElement e) => e.Elements()
        .Where(c => c.Name.LocalName is "category" or "subject")
        .Select(c => TextTools.ToPlainText((string?)c.Attribute("label") ?? (string?)c.Attribute("term") ?? c.Value))
        .Where(t => t.Length is > 0 and <= 100)
        .Distinct(StringComparer.OrdinalIgnoreCase)
        .ToList();

    private static string? Child(XElement e, string localName) =>
        e.Elements().FirstOrDefault(c => c.Name.LocalName == localName)?.Value is { Length: > 0 } v ? v.Trim() : null;

    private static string? AtomLink(XElement entry)
    {
        var links = entry.Elements().Where(c => c.Name.LocalName == "link").ToList();
        var alt = links.FirstOrDefault(l => (string?)l.Attribute("rel") is null or "alternate");
        return (string?)alt?.Attribute("href") ?? Child(entry, "id");
    }

    private static string? PermalinkGuid(XElement item)
    {
        var guid = item.Elements().FirstOrDefault(c => c.Name.LocalName == "guid");
        if (guid is null) return null;
        return (string?)guid.Attribute("isPermaLink") == "false" ? null : guid.Value;
    }

    // Abbreviations seen in Australian and international feeds.
    private static readonly Dictionary<string, string> Zones = new(StringComparer.OrdinalIgnoreCase)
    {
        ["GMT"] = "+00:00", ["UTC"] = "+00:00", ["UT"] = "+00:00", ["Z"] = "+00:00",
        ["AEST"] = "+10:00", ["AEDT"] = "+11:00", ["ACST"] = "+09:30", ["ACDT"] = "+10:30",
        ["AWST"] = "+08:00", ["NZST"] = "+12:00", ["NZDT"] = "+13:00",
        ["EST"] = "-05:00", ["EDT"] = "-04:00", ["CST"] = "-06:00", ["CDT"] = "-05:00",
        ["MST"] = "-07:00", ["MDT"] = "-06:00", ["PST"] = "-08:00", ["PDT"] = "-07:00",
        ["BST"] = "+01:00",
    };

    [GeneratedRegex(@"\s([A-Za-z]{1,4})$")] private static partial Regex TrailingZoneName();
    [GeneratedRegex(@"([+-])(\d{2}):?(\d{2})$")] private static partial Regex TrailingOffset();
    [GeneratedRegex(@"^[A-Za-z]{3,9},?\s+")] private static partial Regex LeadingWeekday();

    // The weekday is stripped first: feeds often get it wrong, and .NET rejects a mismatch.
    private static readonly string[] Rfc822Formats =
    [
        "d MMM yyyy HH:mm:ss zzz", "d MMM yyyy HH:mm zzz", "d MMMM yyyy HH:mm:ss zzz", "d MMM yy HH:mm:ss zzz",
    ];

    /// <summary>Parses RFC 822 (RSS) and ISO 8601 (Atom) dates to UTC. Null if unparseable.</summary>
    public static DateTime? ParseDate(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var s = value.Trim();

        // ISO 8601 / Atom
        if (DateTimeOffset.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var iso)
            && s.Length >= 10 && char.IsDigit(s[0]))
            return iso.UtcDateTime;

        // RFC 822: drop the weekday, replace a named zone with an offset, normalise +hhmm → +hh:mm
        s = LeadingWeekday().Replace(s, "");
        s = TrailingZoneName().Replace(s, m => Zones.TryGetValue(m.Groups[1].Value, out var off) ? " " + off : m.Value);
        s = TrailingOffset().Replace(s, "$1$2:$3");

        if (DateTimeOffset.TryParseExact(s, Rfc822Formats, CultureInfo.InvariantCulture,
                DateTimeStyles.AllowWhiteSpaces, out var rfc))
            return rfc.UtcDateTime;

        return DateTimeOffset.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var any)
            ? any.UtcDateTime
            : null;
    }
}
