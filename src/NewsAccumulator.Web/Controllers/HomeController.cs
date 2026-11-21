using System.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using NewsAccumulator.Web.Models;
using NewsAccumulator.Web.Services;
using NewsAccumulator.Web.ViewModels;

namespace NewsAccumulator.Web.Controllers;

public class HomeController(StoryService stories, IOptions<SourceCatalog> catalog) : Controller
{
    /// <summary>Front page. ?view=top|latest, ?owner=key, ?exclusive=true, ?category=local|world|business|sport, ?q=headline search, ?location=nationwide|state code</summary>
    [HttpGet("")]
    public async Task<IActionResult> Index(string? view, string? owner, bool exclusive, string? category, string? q, string? location, CancellationToken ct)
    {
        var search = HeadlineSearch.Parse(q);
        // A search with no tab chosen looks at every story, newest first: "Widely covered" would hide most matches.
        var storyView = string.Equals(view, "latest", StringComparison.OrdinalIgnoreCase) || (view is null && search is not null)
            ? StoryView.Latest
            : StoryView.Top;
        var ownerFilter = owner is null ? null : catalog.Value.FindOwner(owner);
        if (ownerFilter is null) exclusive = false;
        var categoryFilter = Categoriser.FromSlug(category);
        var locationFilter = Locations.Normalise(location);

        var snapshot = await stories.GetAsync(ct);
        var filter = new StoryFilter(storyView, ownerFilter?.Key, exclusive, categoryFilter, search, locationFilter);
        var list = await stories.ListAsync(filter, ct);
        var counts = await stories.CountByCategoryAsync(filter, ct);

        return View(new StoryListViewModel
        {
            Stories = list,
            View = storyView,
            Owners = catalog.Value.ActiveOwners.ToList(),
            OwnerFilter = ownerFilter,
            CategoryFilter = categoryFilter,
            Search = search,
            LocationFilter = locationFilter,
            Locations = catalog.Value.ActiveLocationKeys.ToList(),
            CategoryCounts = counts,
            AllCount = counts.Values.Sum(),
            Exclusive = exclusive,
            TotalArticles = snapshot.ArticleCount,
            BuiltUtc = snapshot.BuiltUtc,
        });
    }

    /// <summary>One story: every outlet's headline side by side, grouped by owner.</summary>
    [HttpGet("story/{id:int}")]
    public async Task<IActionResult> Story(int id, CancellationToken ct)
    {
        var story = await stories.FindAsync(id, ct);
        if (story is null) return NotFound();
        // Stories are re-clustered every poll; redirect old links to the story's current id.
        if (story.Id != id) return RedirectToAction(nameof(Story), new { id = story.Id });
        return View(story);
    }

    [HttpGet("about")]
    public IActionResult About() => View();

    [Route("error")]
    [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
    public IActionResult Error(int? code)
    {
        ViewData["StatusCode"] = code;
        return View(new ErrorViewModel { RequestId = Activity.Current?.Id ?? HttpContext.TraceIdentifier });
    }
}
