using NewsAccumulator.Web.ViewModels;

namespace NewsAccumulator.Web.Services;

/// <summary>
/// One headline within an owner's column on a story page, and every outlet of that owner that ran it.
/// A network story (e.g. one ACM piece in 40 regional papers) is a single group; a headline only one
/// outlet ran is a group of one.
/// </summary>
public sealed record HeadlineGroup(IReadOnlyList<ArticleView> Articles)
{
    /// <summary>The outlet shown in full: the one closest to the reader, or the first to publish.</summary>
    public ArticleView Lead => Articles[0];
    public int Count => Articles.Count;
    public bool IsSyndicated => Count > 1;
}

/// <summary>
/// Groups an owner's articles by headline for the story page and orders each group's outlets, closest to
/// the reader first. Long groups are shortened to <see cref="VisibleOutlets"/> with a "show more" below.
/// </summary>
public static class SyndicatedHeadlines
{
    /// <summary>Outlets shown for a shared headline before "Show more".</summary>
    public const int VisibleOutlets = 5;

    public static IReadOnlyList<HeadlineGroup> Group(IEnumerable<ArticleView> articles, UserArea? near) =>
        articles
            .GroupBy(a => HeadlineKey(a.Title))
            .Select(g => new HeadlineGroup(Order(g, near).ToList()))
            .OrderBy(g => g.Articles.Min(a => a.PublishedUtc))
            .ToList();

    /// <summary>Same key for the same headline regardless of case, punctuation or curly quotes.</summary>
    public static string HeadlineKey(string title)
    {
        var key = string.Join(' ', TextTools.Tokenise(title));
        return key.Length > 0 ? key : title.Trim().ToLowerInvariant();
    }

    /// <summary>
    /// Closest outlet first when the reader's location is known: outlets based nearby by distance, then
    /// outlets serving the reader's state, then the rest. Otherwise (and to break ties) first published first.
    /// </summary>
    public static IEnumerable<ArticleView> Order(IEnumerable<ArticleView> articles, UserArea? near) =>
        near is null
            ? articles.OrderBy(a => a.PublishedUtc)
            : articles
                .OrderBy(a => Rank(a.Source, near).Tier)
                .ThenBy(a => Rank(a.Source, near).Km)
                .ThenBy(a => a.PublishedUtc);

    /// <summary>Distance from the reader to the outlet's home town, if it has one.</summary>
    public static double? DistanceKm(Models.SourceDefinition source, UserArea near) =>
        source.Point is { } p ? p.DistanceKm(near.Point) : null;

    private static (int Tier, double Km) Rank(Models.SourceDefinition source, UserArea near)
    {
        if (DistanceKm(source, near) is { } km) return (0, km);
        if (source.States.Intersect(near.States).Any()) return (1, 0);
        return (2, 0);
    }
}
