using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using NewsAccumulator.Web.Data;
using NewsAccumulator.Web.Models;
using NewsAccumulator.Web.Services;
using NewsAccumulator.Web.ViewModels;

namespace NewsAccumulator.Web.Controllers;

/// <summary>Who owns what, how much each group published, and feed health. Subscribers only.</summary>
[Authorize(Policy = SubscriptionAccess.SubscriberPolicy)]
public class SourcesController(NewsDbContext db, StoryService stories, IOptions<SourceCatalog> catalog, OwnershipStore ownership) : Controller
{
    [HttpGet("sources")]
    public async Task<IActionResult> Index(CancellationToken ct)
    {
        var snapshot = await stories.GetAsync(ct);
        var statuses = await db.FeedStatuses.AsNoTracking().ToDictionaryAsync(s => s.SourceId, ct);

        var perSource = snapshot.Stories
            .SelectMany(s => s.Articles)
            .GroupBy(a => a.Source.Id)
            .ToDictionary(g => g.Key, g => g.Count());

        var owners = catalog.Value.Owners.Select(o =>
        {
            var sources = catalog.Value.Sources
                .Where(s => s.Owner == o.Key)
                .Select(s => new SourceSummary(s, statuses.GetValueOrDefault(s.Id), perSource.GetValueOrDefault(s.Id)))
                .ToList();
            var storyCount = snapshot.Stories.Count(s => s.CoveredBy.Any(c => c.Key == o.Key));
            return new OwnerSummary(o, sources.Sum(s => s.ArticleCount), storyCount, sources);
        })
        .OrderByDescending(o => o.ArticleCount)
        .ToList();

        return View(new SourcesViewModel
        {
            Owners = owners,
            TotalArticles = snapshot.ArticleCount,
            WindowHours = stories.WindowHours,
            Ownership = ownership.Load(),
        });
    }

    /// <summary>Profile of one owner group: its own description, every outlet it owns, and recent coverage.</summary>
    [HttpGet("owners/{key}")]
    public async Task<IActionResult> Owner(string key, CancellationToken ct)
    {
        var owner = catalog.Value.FindOwner(key);
        if (owner is null || !owner.Profile) return NotFound();
        if (owner.Key != key) return RedirectToAction(nameof(Owner), new { key = owner.Key });

        var snapshot = await stories.GetAsync(ct);
        var statuses = await db.FeedStatuses.AsNoTracking().ToDictionaryAsync(s => s.SourceId, ct);
        var perSource = snapshot.Stories
            .SelectMany(s => s.Articles)
            .GroupBy(a => a.Source.Id)
            .ToDictionary(g => g.Key, g => g.Count());

        var sources = catalog.Value.Sources
            .Where(s => s.Owner == owner.Key)
            .Select(s => new SourceSummary(s, statuses.GetValueOrDefault(s.Id), perSource.GetValueOrDefault(s.Id)))
            .OrderByDescending(s => s.Source.Enabled)
            .ThenBy(s => s.Source.Name)
            .ToList();
        var covered = snapshot.Stories.Where(s => s.CoveredBy.Any(o => o.Key == owner.Key)).ToList();

        return View(new OwnerProfileViewModel
        {
            Owner = owner,
            Sources = sources,
            ArticleCount = sources.Sum(s => s.ArticleCount),
            TotalArticles = snapshot.ArticleCount,
            StoryCount = covered.Count,
            ExclusiveCount = covered.Count(s => s.CoveredBy.Count == 1),
            RecentStories = covered.OrderByDescending(s => s.LatestUtc).Take(6).ToList(),
            WindowHours = stories.WindowHours,
            Ownership = ownership.Load(),
        });
    }
}
