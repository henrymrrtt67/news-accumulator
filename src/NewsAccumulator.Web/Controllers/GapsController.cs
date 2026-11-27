using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using NewsAccumulator.Web.Models;
using NewsAccumulator.Web.Services;
using NewsAccumulator.Web.ViewModels;

namespace NewsAccumulator.Web.Controllers;

/// <summary>
/// Coverage-gap reports: for each owner, the widely covered stories it didn't run. Built only from Bullpen's own
/// coverage data. Everyone sees how many gaps each owner has and a short preview; subscribers see every gap.
/// </summary>
public class GapsController(StoryService stories, IOptions<SourceCatalog> catalog, PremiumAccess premium) : Controller
{
    /// <summary>A story counts as widely covered when this many owner groups carried it.</summary>
    public const int MinOwners = 3;

    /// <summary>Gaps shown to readers without a subscription, as a preview.</summary>
    public const int FreePreview = 3;

    public sealed record OwnerGaps(OwnerGroup Owner, int Count, Story? Top);
    public sealed record GapsIndexPage(IReadOnlyList<OwnerGaps> Owners, int WidelyCovered, int WindowHours, DateTime BuiltUtc);
    public sealed record GapsPage(OwnerGroup Owner, IReadOnlyList<Story> Shown, int Total, int WidelyCovered, bool IsSubscriber, int WindowHours);

    [HttpGet("gaps")]
    public async Task<IActionResult> Index(CancellationToken ct)
    {
        var snapshot = await stories.GetAsync(ct);
        var owners = new List<OwnerGaps>();
        foreach (var o in ReportedOwners())
        {
            var gaps = await stories.GapsAsync(o.Key, ct, MinOwners);
            owners.Add(new OwnerGaps(o, gaps.Count, gaps.FirstOrDefault()));
        }
        return View(new GapsIndexPage(owners.OrderByDescending(g => g.Count).ToList(),
            snapshot.Stories.Count(s => s.CoveredBy.Count >= MinOwners), stories.WindowHours, snapshot.BuiltUtc));
    }

    [HttpGet("gaps/{key}")]
    public async Task<IActionResult> Owner(string key, CancellationToken ct)
    {
        var owner = ReportedOwners().FirstOrDefault(o => o.Key.Equals(key, StringComparison.OrdinalIgnoreCase));
        if (owner is null) return NotFound();
        var subscriber = await premium.IsSubscriberAsync(User);
        var gaps = await stories.GapsAsync(owner.Key, ct, MinOwners);
        var widely = (await stories.GetAsync(ct)).Stories.Count(s => s.CoveredBy.Count >= MinOwners);
        return View(new GapsPage(owner, subscriber ? gaps : gaps.Take(FreePreview).ToList(), gaps.Count, widely, subscriber, stories.WindowHours));
    }

    /// <summary>Owners we read with a profile (not the catch-all "Independent" group, nor owners we can't read).</summary>
    private IEnumerable<OwnerGroup> ReportedOwners() => catalog.Value.ActiveOwners.Where(o => o.Profile);
}
