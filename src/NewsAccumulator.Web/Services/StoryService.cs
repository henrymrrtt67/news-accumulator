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
}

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
        var since = now.AddHours(-options.Value.WindowHours);
        var cat = catalog.Value;

        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<NewsDbContext>();
        var rows = await db.Articles.AsNoTracking()
            .Where(a => a.PublishedUtc >= since)
            .ToListAsync(ct);

        // Attach source and owner; drop articles from sources no longer in the catalogue.
        var articles = rows
            .Select(a => (a, src: cat.FindSource(a.SourceId)))
            .Where(x => x.src is not null && cat.FindOwner(x.src.Owner) is not null)
            .Select(x => new ArticleView(x.a.Id, x.a.Title, x.a.Url, x.a.Summary, x.a.PublishedUtc,
                x.src!, cat.FindOwner(x.src!.Owner)!))
            .ToDictionary(a => a.Id);

        var clusters = StoryClusterer.Cluster(
            articles.Values.Select(a => new ClusterItem(a.Id, a.Title, a.Summary, a.PublishedUtc)).ToList());

        var activeOwners = cat.ActiveOwners.ToList();
        var stories = clusters.Select(ids =>
        {
            var members = ids.Select(id => articles[id])
                .OrderBy(a => a.PublishedUtc)
                .ToList();
            var covered = activeOwners.Where(o => members.Any(m => m.Owner.Key == o.Key)).ToList();
            var missing = activeOwners.Except(covered).ToList();
            return new Story(members.Min(m => m.Id), PickLead(members), members, covered, missing);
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

    public async Task<IReadOnlyList<Story>> ListAsync(StoryView view, string? ownerKey, bool exclusive, CancellationToken ct)
    {
        var snapshot = await GetAsync(ct);
        IEnumerable<Story> query = snapshot.Stories;

        if (ownerKey is not null)
        {
            query = exclusive
                ? query.Where(s => s.CoveredBy.Count == 1 && s.CoveredBy[0].Key == ownerKey)
                : query.Where(s => s.CoveredBy.Any(o => o.Key == ownerKey));
        }

        return view switch
        {
            // Top: stories carried by several owner groups, widest coverage first.
            StoryView.Top when !exclusive => query
                .Where(s => s.CoveredBy.Count >= 2)
                .OrderByDescending(s => s.CoveredBy.Count)
                .ThenByDescending(s => s.OutletCount)
                .ThenByDescending(s => s.LatestUtc)
                .Take(60)
                .ToList(),
            _ => query
                .OrderByDescending(s => s.LatestUtc)
                .Take(150)
                .ToList(),
        };
    }

    public async Task<Story?> FindAsync(int id, CancellationToken ct) =>
        (await GetAsync(ct)).Stories.FirstOrDefault(s => s.Id == id || s.Articles.Any(a => a.Id == id));
}
