using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using NewsAccumulator.Web.Data;
using NewsAccumulator.Web.Models;

namespace NewsAccumulator.Web.Services;

public sealed class PollingOptions
{
    public int IntervalMinutes { get; set; } = 15;
    public int RetentionDays { get; set; } = 14;
    public int MaxConcurrentFetches { get; set; } = 6;
    public bool Enabled { get; set; } = true;
}

/// <summary>
/// Background worker: polls every enabled feed on a timer, stores new
/// articles, prunes old ones, then tells the story cache to rebuild.
/// </summary>
public sealed class FeedPollingService(
    IServiceScopeFactory scopes,
    IOptions<SourceCatalog> catalog,
    IOptions<PollingOptions> options,
    StoryService stories,
    ILogger<FeedPollingService> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Value.Enabled)
        {
            log.LogInformation("Feed polling is disabled in configuration.");
            return;
        }

        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(Math.Max(1, options.Value.IntervalMinutes)));
        do
        {
            try
            {
                await PollOnceAsync(stoppingToken);
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                log.LogError(ex, "Feed poll failed");
            }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    public async Task PollOnceAsync(CancellationToken ct)
    {
        var sources = catalog.Value.EnabledSources.ToList();
        log.LogInformation("Polling {Count} feeds", sources.Count);

        // Download in parallel (network bound) ...
        using var gate = new SemaphoreSlim(Math.Max(1, options.Value.MaxConcurrentFetches));
        var results = await Task.WhenAll(sources.Select(async source =>
        {
            await gate.WaitAsync(ct);
            try
            {
                using var scope = scopes.CreateScope();
                return await scope.ServiceProvider.GetRequiredService<FeedFetcher>().FetchAsync(source, ct);
            }
            finally { gate.Release(); }
        }));

        // ... then save sequentially through one DbContext (not thread safe).
        using var saveScope = scopes.CreateScope();
        var db = saveScope.ServiceProvider.GetRequiredService<NewsDbContext>();
        var now = DateTime.UtcNow;
        var added = 0;

        var cutoff = now.AddDays(-options.Value.RetentionDays);
        foreach (var result in results)
        {
            added += await SaveAsync(db, result, now, cutoff, ct);
        }

        var pruned = await db.Articles.Where(a => a.PublishedUtc < cutoff).ExecuteDeleteAsync(ct);

        log.LogInformation("Poll complete: {Added} new articles, {Pruned} pruned, {Failed} feeds failed",
            added, pruned, results.Count(r => r.Error is not null && r.Items.Count == 0));

        stories.Invalidate();
    }

    private static async Task<int> SaveAsync(NewsDbContext db, FetchResult result, DateTime now, DateTime cutoff, CancellationToken ct)
    {
        var status = await db.FeedStatuses.FindAsync([result.Source.Id], ct);
        if (status is null)
        {
            status = new FeedStatus { SourceId = result.Source.Id };
            db.FeedStatuses.Add(status);
        }
        status.LastAttemptUtc = now;
        status.LastError = result.Error;
        if (result.Items.Count > 0)
        {
            status.LastSuccessUtc = now;
            status.LastItemCount = result.Items.Count;
        }

        // The same URL can appear twice in one feed, or in two feeds of the same outlet.
        // Skip items already past the retention window (some feeds carry weeks of history).
        var items = result.Items
            .Where(i => i.PublishedUtc is null || i.PublishedUtc >= cutoff)
            .DistinctBy(i => i.Url)
            .ToList();
        var urls = items.Select(i => i.Url).ToList();
        var existing = await db.Articles.Where(a => urls.Contains(a.Url)).ToDictionaryAsync(a => a.Url, ct);

        var added = 0;
        foreach (var item in items)
        {
            if (existing.TryGetValue(item.Url, out var article))
            {
                article.LastSeenUtc = now;
                // Stored under an id this outlet used to have (before outlets were merged): move it to the current id.
                if (article.SourceId != result.Source.Id && result.Source.FormerIds?.Contains(article.SourceId, StringComparer.OrdinalIgnoreCase) == true)
                    article.SourceId = result.Source.Id;
                article.Title = item.Title;            // headlines get rewritten; keep the latest
                if (item.Summary.Length > 0) article.Summary = item.Summary;
                if (item.Categories.Count > 0) article.FeedTags = Categoriser.JoinTags(item.Categories);
                continue;
            }

            // Ignore future dates (bad feed clocks) and missing dates: use first-seen instead.
            var published = item.PublishedUtc is { } p && p <= now.AddMinutes(10) ? p : now;
            db.Articles.Add(new Article
            {
                SourceId = result.Source.Id,
                Title = item.Title,
                Url = item.Url,
                Summary = item.Summary,
                FeedTags = Categoriser.JoinTags(item.Categories),
                PublishedUtc = published,
                FirstSeenUtc = now,
                LastSeenUtc = now,
            });
            added++;
        }

        await db.SaveChangesAsync(ct);
        return added;
    }
}
