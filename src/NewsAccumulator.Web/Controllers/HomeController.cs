using System.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using NewsAccumulator.Web.Models;
using NewsAccumulator.Web.Services;
using NewsAccumulator.Web.ViewModels;

namespace NewsAccumulator.Web.Controllers;

/// <summary>The news is free. Subscribers also get the owner filter and search back 14 days (see <see cref="PremiumAccess"/>).</summary>
public class HomeController(StoryService stories, IOptions<SourceCatalog> catalog, PremiumAccess premium) : Controller
{
    /// <summary>Front page. ?view=top|latest, ?owner=key[,key…], ?exclusive=true (only the chosen owners), ?category=local|world|business|sport, ?sub=sub-tab (Sport: football|soccer|…|cricket|other; Business: finance|tech|energy|industry|health|media|other), ?q=headline search, ?location=nationwide|state code, ?local=true (local outlets only). ?sport= is the older name for ?sub= within Sport.</summary>
    [HttpGet("")]
    public async Task<IActionResult> Index(string? view, string[]? owner, bool exclusive, string? category, string? sub, string? sport, string? q, string? location, bool local, CancellationToken ct)
    {
        // First visit: show the welcome page once. Only for the plain front page, so shared links to a search,
        // filter or story always open as sent.
        if (!Request.Cookies.ContainsKey(WelcomedCookie) && User.Identity?.IsAuthenticated != true && !Request.QueryString.HasValue && HttpMethods.IsGet(Request.Method))
            return RedirectToAction(nameof(Welcome));

        var subscriber = await premium.IsSubscriberAsync(User);
        var search = HeadlineSearch.Parse(q);
        // A search with no tab chosen looks at every story, newest first: "Widely covered" would hide most matches.
        var storyView = string.Equals(view, "latest", StringComparison.OrdinalIgnoreCase) || (view is null && search is not null)
            ? StoryView.Latest
            : StoryView.Top;
        // Owners: ?owner=nine,acm or ?owner=nine&owner=acm (the picker's checkboxes). Unknown keys are ignored;
        // the list is kept in catalogue order so the same choice always gives the same URL.
        var ownerKeys = (owner ?? []).SelectMany(o => o.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var ownerFilters = catalog.Value.ActiveOwners.Where(o => ownerKeys.Contains(o.Key)).ToList();
        // The owner filter is a subscriber feature: for anyone else it isn't applied, and the page says why.
        IReadOnlyList<OwnerGroup> lockedOwners = [];
        if (!subscriber && ownerFilters.Count > 0) (lockedOwners, ownerFilters) = (ownerFilters, []);
        if (ownerFilters.Count == 0) exclusive = false;
        var categoryFilter = Categoriser.FromSlug(category);
        // Sub-tab (?sub=, or the older ?sport=). A sub-tab belongs to one category, so it selects that category too.
        var subFilter = sport is not null
            ? SubCategories.Resolve(Category.Sport, sport)
            : SubCategories.Resolve(categoryFilter, sub);
        if (subFilter is { } resolved) categoryFilter = resolved.Category;
        var locationFilter = Locations.Normalise(location);
        // Near me: no cookie yet → the page tries to detect the location on load; until it succeeds nothing is promoted.
        var nearPreference = NearPreference.Parse(Request.Cookies[NearCookie]);
        var near = ReaderArea(nearPreference);

        var snapshot = await stories.GetAsync(ct);
        var filter = new StoryFilter(storyView, ownerFilters.Select(o => o.Key).ToList(), exclusive, categoryFilter, search, locationFilter, near, subFilter?.Slug, local);
        var list = await stories.ListAsync(filter, ct);

        // Featured space (breaking + most written about) on the unfiltered front page only; its stories are then
        // left out of the list below so they don't appear twice.
        var unfiltered = search is null && ownerFilters.Count == 0 && categoryFilter is null && locationFilter is null && !local;
        var featured = unfiltered ? await stories.FeaturedAsync(ct) : FeaturedSet.Empty;
        if (!featured.IsEmpty)
        {
            var ids = featured.StoryIds.ToHashSet();
            list = list.Where(s => !ids.Contains(s.Id)).ToList();
        }
        // Search also looks past the story window (up to 14 days): subscribers see those headlines, others the count.
        var archive = search is null ? [] : await stories.SearchArchiveAsync(search, ct);
        var counts = await stories.CountByCategoryAsync(filter, ct);
        var subCounts = await stories.CountBySubAsync(filter, ct);

        return View(new StoryListViewModel
        {
            Stories = list,
            Featured = featured,
            View = storyView,
            Owners = catalog.Value.ActiveOwners.ToList(),
            OwnerFilters = ownerFilters,
            CategoryFilter = categoryFilter,
            SubFilter = subFilter?.Slug,
            SubTabs = categoryFilter is { } c ? SubCategories.For(c) : [],
            SubCounts = subCounts,
            Search = search,
            LocationFilter = locationFilter,
            LocalOnly = local,
            Locations = catalog.Value.ActiveLocationKeys.ToList(),
            Near = near,
            NearPreference = nearPreference,
            Proximities = near is null ? new Dictionary<int, StoryProximity>() : list.ToDictionary(s => s.Id, s => Proximity.ForStory(s, near)),
            MapStates = MapRegions.Build(catalog.Value.EnabledSources),
            CategoryCounts = counts,
            AllCount = counts.Values.Sum(),
            Exclusive = exclusive,
            TotalArticles = snapshot.ArticleCount,
            BuiltUtc = snapshot.BuiltUtc,
            IsSubscriber = subscriber,
            LockedOwners = lockedOwners,
            ArchiveMatches = subscriber ? archive : [],
            ArchiveMatchCount = archive.Count,
        });
    }

    /// <summary>Cookie holding the reader's near-me choice ("auto:lat:lon", "manual:lat:lon" or "off"). Only read by this site.</summary>
    public const string NearCookie = "near";

    /// <summary>
    /// Updates "near me", then returns to the page the reader was on:
    /// <list type="bullet">
    /// <item>?at=lat:lon&amp;mode=auto: location detected by the browser on page load;</item>
    /// <item>?at=lat:lon (mode=manual): an area the reader picked; detection won't override it;</item>
    /// <item>?mode=off: the reader turned it off; detection won't turn it back on;</item>
    /// <item>nothing (or an invalid point): forget the choice, so the next page load detects the location again.</item>
    /// </list>
    /// Points are rounded to ~10 km before they're stored, and live only in the reader's cookie:
    /// nothing is logged or saved on the server.
    /// </summary>
    /// <summary>How many articles the stories are built from. The front page asks this while it waits for the first poll.</summary>
    [HttpGet("status")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> Status(CancellationToken ct) =>
        Json(new { articles = (await stories.GetAsync(ct)).ArticleCount });

    [HttpGet("near")]
    public IActionResult Near(string? at, string? mode, string? returnUrl)
    {
        NearPreference? preference = mode == "off"
            ? NearPreference.Off
            : GeoPoint.Parse(at) is { } point
                ? new NearPreference(mode == "auto" ? NearMode.Auto : NearMode.Manual, point.Rounded())
                : null;

        if (preference is null)
        {
            Response.Cookies.Delete(NearCookie);
        }
        else
        {
            Response.Cookies.Append(NearCookie, preference.ToValue(), new CookieOptions
            {
                HttpOnly = true,
                IsEssential = true,
                SameSite = SameSiteMode.Lax,
                Secure = Request.IsHttps,
                MaxAge = TimeSpan.FromDays(30),
            });
        }
        return LocalRedirect(Url.IsLocalUrl(returnUrl) ? returnUrl! : "/");
    }

    /// <summary>One story: every outlet's headline side by side, grouped by owner.</summary>
    [HttpGet("story/{id:int}")]
    public async Task<IActionResult> Story(int id, CancellationToken ct)
    {
        var story = await stories.FindAsync(id, ct);
        if (story is null) return NotFound();
        // Stories are re-clustered every poll; redirect old links to the story's current id.
        if (story.Id != id) return RedirectToAction(nameof(Story), new { id = story.Id });
        // Outlets sharing a headline are listed closest to the reader first.
        ViewData["Near"] = ReaderArea(NearPreference.Parse(Request.Cookies[NearCookie]));
        return View(story);
    }

    /// <summary>The reader's area from their near-me choice, or null when near-me is off or unknown.</summary>
    private UserArea? ReaderArea(NearPreference? preference) =>
        preference?.ActivePoint is { } point ? Proximity.Locate(point, catalog.Value.EnabledSources) : null;

    /// <summary>Set once the reader has seen the welcome page, so the front page stops sending them there.</summary>
    public const string WelcomedCookie = "welcomed";

    /// <summary>The landing page: what the site does, with live numbers and a real example story.</summary>
    [HttpGet("welcome")]
    public async Task<IActionResult> Welcome(CancellationToken ct)
    {
        Response.Cookies.Append(WelcomedCookie, "1", new CookieOptions
        {
            HttpOnly = true,
            IsEssential = true,
            SameSite = SameSiteMode.Lax,
            Secure = Request.IsHttps,
            MaxAge = TimeSpan.FromDays(365),
        });
        var cat = catalog.Value;
        var snapshot = await stories.GetAsync(ct);
        var featured = await stories.FeaturedAsync(ct);
        var enabled = cat.EnabledSources.ToList();
        return View(new WelcomeViewModel
        {
            OutletCount = enabled.Count,
            ArticleCount = snapshot.ArticleCount,
            SharedStoryCount = snapshot.Stories.Count(s => s.CoveredBy.Count >= 2),
            AreaCount = enabled.Where(s => s.Point is not null && !s.IsNationwide).Select(s => s.Location).Distinct().Count(),
            Owners = cat.ActiveOwners
                .Select(o => (Owner: o, Outlets: enabled.Count(s => s.Owner == o.Key)))
                .OrderByDescending(x => x.Outlets)
                .ToList(),
            Example = featured.MostCovered.FirstOrDefault()?.Story
                      ?? snapshot.Stories.OrderByDescending(s => s.CoveredBy.Count).ThenByDescending(s => s.Articles.Count).FirstOrDefault(),
            BuiltUtc = snapshot.ArticleCount == 0 ? null : snapshot.BuiltUtc,
        });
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
