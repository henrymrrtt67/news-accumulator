using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using NewsAccumulator.Web.Data;
using NewsAccumulator.Web.Models;
using NewsAccumulator.Web.Services;
using NewsAccumulator.Web.ViewModels;

namespace NewsAccumulator.Web.Controllers;

/// <summary>Who owns what, how much each group published, and feed health.</summary>
public class SourcesController(NewsDbContext db, StoryService stories, IOptions<SourceCatalog> catalog) : Controller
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
        });
    }
}
