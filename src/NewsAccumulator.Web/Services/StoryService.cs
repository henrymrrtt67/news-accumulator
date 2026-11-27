using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using NewsAccumulator.Web.Data;
using NewsAccumulator.Web.Models;
using NewsAccumulator.Web.ViewModels;

namespace NewsAccumulator.Web.Services;

public sealed class StoryOptions
{
    /// <summary>How far back the front page looks.</summary>
    public int WindowHours { get; set; } = 48;

    /// <summary>How far back subscribers' search reaches. No more than Polling:RetentionDays, which is what's kept.</summary>
    public int ArchiveDays { get; set; } = 14;
}

/// <summary>An article older than the story window, found by the subscribers' 14-day search.</summary>
public sealed record ArchivedArticle(int Id, string Title, string Url, DateTime PublishedUtc, SourceDefinition Source, OwnerGroup Owner);

/// <summary>
/// Builds stories (clusters of articles) from the database. Clustering runs
/// once per feed poll and the result is cached until the next poll.
/// </summary>
public sealed class StoryService(
    IServiceScopeFactory scopes,
    IOptions<SourceCatalog> catalog,
    IOptions<StoryOptions> options,
    TimeProvider clock)
{
    private readonly SemaphoreSlim _lock = new(1, 1);
    private Snapshot? _snapshot;

    public sealed record Snapshot(IReadOnlyList<Story> Stories, int ArticleCount, DateTime BuiltUtc);

    public int WindowHours => options.Value.WindowHours;

    /// <summary>How long an outlet's articles stay on the site: its own WindowHours, or the default.</summary>
    public int WindowFor(SourceDefinition source) => source.WindowHours ?? options.Value.WindowHours;

    public void Invalidate() => _snapshot = null;

    public async Task<Snapshot> GetAsync(CancellationToken ct = default)
    {
        if (_snapshot is { } cached) return cached;
        await _lock.WaitAsync(ct);
        try
        {
            return _snapshot ??= await BuildAsync(ct);
        }
        finally { _lock.Release(); }
    }

    private async Task<Snapshot> BuildAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var cat = catalog.Value;
        // Load enough for the longest window; each article is then kept for its own outlet's window.
        var longest = cat.Sources.Select(s => WindowFor(s)).Append(options.Value.WindowHours).Max();
        var since = now.AddHours(-longest);

        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<NewsDbContext>();
        var rows = await db.Articles.AsNoTracking()
            .Where(a => a.PublishedUtc >= since)
            .ToListAsync(ct);

        // Attach source and owner; drop articles from sources no longer in the catalogue.
        var articles = rows
            .Select(a => (a, src: cat.FindSource(a.SourceId)))
            .Where(x => x.src is not null && cat.FindOwner(x.src.Owner) is not null)
            .Where(x => x.a.PublishedUtc >= now.AddHours(-WindowFor(x.src!)))
            .Select(x => new ArticleView(x.a.Id, x.a.Title, x.a.Url, x.a.Summary, x.a.PublishedUtc,
                x.src!, cat.FindOwner(x.src!.Owner)!,
                Categoriser.Classify(x.a.SourceId, x.a.Url, Categoriser.SplitTags(x.a.FeedTags), x.a.Title, x.a.Summary),
                SportClassifier.Classify(x.a.Url, Categoriser.SplitTags(x.a.FeedTags), x.a.Title, x.a.Summary, x.src!.States),
                BusinessClassifier.Classify(x.a.Url, Categoriser.SplitTags(x.a.FeedTags), x.a.Title, x.a.Summary)))
            .ToDictionary(a => a.Id);

        var clusters = StoryClusterer.Cluster(
            articles.Values.Select(a => new ClusterItem(a.Id, a.Title, a.Summary, a.PublishedUtc, a.Source.IsNationwide ? null : a.Source.Location)).ToList());

        var activeOwners = cat.ActiveOwners.ToList();
        var stories = clusters.Select(ids =>
        {
            var members = ids.Select(id => articles[id])
                .OrderBy(a => a.PublishedUtc)
                .ToList();
            var covered = activeOwners.Where(o => members.Any(m => m.Owner.Key == o.Key)).ToList();
            var missing = activeOwners.Except(covered).ToList();
            var lead = PickLead(members);
            var category = Categoriser.ForStory(members.Select(m => m.Category), lead.Category);
            var sport = category == Category.Sport
                ? SportClassifier.ForStory(members.Select(m => m.Sport), lead.Sport)
                : SportType.Other;
            var sector = category == Category.Business
                ? BusinessClassifier.ForStory(members.Select(m => m.Sector), lead.Sector)
                : BusinessSector.Other;
            return new Story(members.Min(m => m.Id), lead, members, covered, missing, category, sport, sector);
        }).ToList();

        return new Snapshot(stories, articles.Count, now);
    }

    /// <summary>
    /// The headline we show for the story: the one whose wording overlaps most
    /// with the other headlines, i.e. the most "typical" description of it.
    /// </summary>
    private static ArticleView PickLead(IReadOnlyList<ArticleView> members)
    {
        if (members.Count <= 2) return members[0];
        var tokens = members.Select(m => TextTools.Tokenise(m.Title).ToHashSet()).ToList();
        var best = 0;
        var bestScore = -1;
        for (var i = 0; i < members.Count; i++)
        {
            var score = tokens.Where((_, j) => j != i).Sum(t => t.Count(tokens[i].Contains));
            if (score > bestScore) (best, bestScore) = (i, score);
        }
        return members[best];
    }

    public async Task<IReadOnlyList<Story>> ListAsync(StoryFilter filter, CancellationToken ct)
    {
        var query = Filter((await GetAsync(ct)).Stories, filter);

        var (ordered, limit) = filter.View switch
        {
            // Top: stories carried by several owner groups, widest coverage first.
            StoryView.Top when !filter.Exclusive => (query
                .OrderByDescending(s => s.CoveredBy.Count)
                .ThenByDescending(s => s.OutletCount)
                .ThenByDescending(s => s.LatestUtc), 60),
            _ => (query.OrderByDescending(s => s.LatestUtc), 150),
        };

        // Near me: stories closest to the reader move up, before the page-size limit so they aren't cut off.
        IEnumerable<Story> result = filter.Near is { } near ? Proximity.Promote(ordered, near) : ordered;
        return result.Take(limit).ToList();
    }

    /// <summary>Stories per category for the filter (its own category ignored), before the page-size limit.</summary>
    public async Task<IReadOnlyDictionary<Category, int>> CountByCategoryAsync(StoryFilter filter, CancellationToken ct)
    {
        var counts = Filter((await GetAsync(ct)).Stories, filter with { Category = null, Sub = null })
            .GroupBy(s => s.Category)
            .ToDictionary(g => g.Key, g => g.Count());
        foreach (var c in Enum.GetValues<Category>()) counts.TryAdd(c, 0);
        return counts;
    }

    /// <summary>Stories per sub-tab of the filter's category (its own sub-tab ignored), before the page-size limit.</summary>
    public async Task<IReadOnlyDictionary<string, int>> CountBySubAsync(StoryFilter filter, CancellationToken ct)
    {
        if (filter.Category is not { } category) return new Dictionary<string, int>();
        var counts = Filter((await GetAsync(ct)).Stories, filter with { Sub = null })
            .Select(SubCategories.Of)
            .Where(t => t is not null)
            .GroupBy(t => t!.Slug)
            .ToDictionary(g => g.Key, g => g.Count());
        foreach (var t in SubCategories.For(category)) counts.TryAdd(t.Slug, 0);
        return counts;
    }

    public static IEnumerable<Story> Filter(IEnumerable<Story> query, StoryFilter f)
    {
        // A story matches when any outlet's headline for it contains every search term.
        if (f.Search is { } search)
            query = query.Where(s => s.Articles.Any(a => search.Matches(a.Title)));

        if (f.Category is not null)
            query = query.Where(s => s.Category == f.Category);

        // Sub-tab within the category (a Sport code or a Business sector).
        if (f.Sub is { } sub && f.Category is not null)
            query = query.Where(s => SubCategories.Of(s)?.Slug == sub);

        // Local outlets only: at least one outlet covering the story serves a specific area (not nationwide).
        if (f.LocalOnly)
            query = query.Where(s => s.Articles.Any(a => !a.Source.IsNationwide));

        // Location: at least one outlet covering the story is relevant to that location
        // ("nationwide" = covered by a nationwide outlet; a state = covered by an outlet serving it).
        if (f.Location is { } location)
            query = query.Where(s => s.Articles.Any(a => a.Source.ServesLocation(location)));

        // Owners: stories covered by any of the chosen owners. Exclusive ("Only these owners"): stories that
        // nobody else covered, i.e. every owner covering the story is one of the chosen ones.
        if (f.OwnerKeys is { Count: > 0 } ownerKeys)
        {
            query = f.Exclusive
                ? query.Where(s => s.CoveredBy.All(o => ownerKeys.Contains(o.Key)))
                : query.Where(s => s.CoveredBy.Any(o => ownerKeys.Contains(o.Key)));
        }

        // Top: only stories carried by several owner groups.
        if (f.View == StoryView.Top && !f.Exclusive)
            query = query.Where(s => s.CoveredBy.Count >= 2);

        return query;
    }

    /// <summary>The front page's featured space, from every story (not the page's filters).</summary>
    public async Task<FeaturedSet> FeaturedAsync(CancellationToken ct) =>
        Featured.Pick((await GetAsync(ct)).Stories, clock.GetUtcNow().UtcDateTime);

    /// <summary>
    /// Headlines matching the search from the last <see cref="StoryOptions.ArchiveDays"/> days that are no longer in a
    /// story (older than their outlet's window), newest first. Subscribers see them; others see how many there are.
    /// </summary>
    public async Task<IReadOnlyList<ArchivedArticle>> SearchArchiveAsync(HeadlineSearch search, CancellationToken ct, int max = 200)
    {
        var inStories = (await GetAsync(ct)).Stories.SelectMany(s => s.Articles).Select(a => a.Id).ToHashSet();
        var since = clock.GetUtcNow().UtcDateTime.AddDays(-options.Value.ArchiveDays);
        var cat = catalog.Value;

        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<NewsDbContext>();
        var rows = await db.Articles.AsNoTracking()
            .Where(a => a.PublishedUtc >= since)
            .Select(a => new { a.Id, a.Title, a.Url, a.SourceId, a.PublishedUtc })
            .ToListAsync(ct);

        return rows
            .Where(r => !inStories.Contains(r.Id) && search.Matches(r.Title))
            .Select(r => (r, src: cat.FindSource(r.SourceId)))
            .Where(x => x.src is not null && cat.FindOwner(x.src.Owner) is not null)
            .OrderByDescending(x => x.r.PublishedUtc)
            .Take(max)
            .Select(x => new ArchivedArticle(x.r.Id, x.r.Title, x.r.Url, x.r.PublishedUtc, x.src!, cat.FindOwner(x.src!.Owner)!))
            .ToList();
    }

    /// <summary>
    /// Coverage gaps: widely covered stories (carried by at least <paramref name="minOwners"/> owner groups) that the
    /// owner didn't run, most widely covered first.
    /// </summary>
    public async Task<IReadOnlyList<Story>> GapsAsync(string ownerKey, CancellationToken ct, int minOwners = 3) =>
        (await GetAsync(ct)).Stories
            .Where(s => s.CoveredBy.Count >= minOwners && s.CoveredBy.All(o => o.Key != ownerKey))
            .OrderByDescending(s => s.CoveredBy.Count)
            .ThenByDescending(s => s.Articles.Count)
            .ThenByDescending(s => s.LatestUtc)
            .ToList();

    public async Task<Story?> FindAsync(int id, CancellationToken ct) =>
        (await GetAsync(ct)).Stories.FirstOrDefault(s => s.Id == id || s.Articles.Any(a => a.Id == id));
}
