using NewsAccumulator.Web.Models;
using NewsAccumulator.Web.Services;

namespace NewsAccumulator.Web.ViewModels;

public sealed record ArticleView(
    int Id,
    string Title,
    string Url,
    string Summary,
    DateTime PublishedUtc,
    SourceDefinition Source,
    OwnerGroup Owner,
    Category Category,
    SportType Sport = SportType.Other,
    BusinessSector Sector = BusinessSector.Other);

/// <summary>One real-world story and every article we found about it.</summary>
public sealed record Story(
    int Id,
    ArticleView Lead,
    IReadOnlyList<ArticleView> Articles,
    IReadOnlyList<OwnerGroup> CoveredBy,
    IReadOnlyList<OwnerGroup> NotCoveredBy,
    Category Category,
    SportType Sport = SportType.Other,
    BusinessSector Sector = BusinessSector.Other)
{
    /// <summary>The first article published — "first reported by".</summary>
    public ArticleView First => Articles.MinBy(a => a.PublishedUtc)!;
    public DateTime LatestUtc => Articles.Max(a => a.PublishedUtc);
    public int OutletCount => Articles.Select(a => a.Source.Name).Distinct().Count();
}

public enum StoryView { Top, Latest }

/// <summary>Everything the front page can filter stories by.</summary>
public sealed record StoryFilter(
    StoryView View,
    IReadOnlyList<string>? OwnerKeys = null,
    bool Exclusive = false,
    Category? Category = null,
    HeadlineSearch? Search = null,
    string? Location = null,
    UserArea? Near = null,
    string? Sub = null,
    bool LocalOnly = false);

public sealed class StoryListViewModel
{
    public required IReadOnlyList<Story> Stories { get; init; }
    /// <summary>The featured space (unfiltered front page only); its stories aren't repeated in <see cref="Stories"/>.</summary>
    public FeaturedSet Featured { get; init; } = FeaturedSet.Empty;
    public required StoryView View { get; init; }
    public required IReadOnlyList<OwnerGroup> Owners { get; init; }
    /// <summary>Owners chosen in the owner picker (any number); empty for all owners.</summary>
    public IReadOnlyList<OwnerGroup> OwnerFilters { get; init; } = [];
    /// <summary>The chosen owners as the ?owner= value ("nine,acm"); null when none are chosen.</summary>
    public string? OwnerParam => OwnerFilters.Count == 0 ? null : string.Join(",", OwnerFilters.Select(o => o.Key));

    /// <summary>Subscriber (or admin): gets the owner filter and 14-day search.</summary>
    public bool IsSubscriber { get; init; }

    /// <summary>Owners a non-subscriber tried to filter by. The filter isn't applied; the page says it's for subscribers.</summary>
    public IReadOnlyList<OwnerGroup> LockedOwners { get; init; } = [];

    /// <summary>Older matching headlines (past the story window, up to 14 days). Empty for non-subscribers.</summary>
    public IReadOnlyList<ArchivedArticle> ArchiveMatches { get; init; } = [];

    /// <summary>How many older headlines match, shown to non-subscribers as what they'd get.</summary>
    public int ArchiveMatchCount { get; init; }

    /// <summary>The ?owner= value after adding or removing one owner (for the legend chips).</summary>
    public string? OwnerParamToggling(string key)
    {
        var keys = OwnerFilters.Select(o => o.Key).ToList();
        if (!keys.Remove(key)) keys.Add(key);
        return keys.Count == 0 ? null : string.Join(",", Owners.Where(o => keys.Contains(o.Key)).Select(o => o.Key));
    }
    public Category? CategoryFilter { get; init; }
    /// <summary>Sub-tab slug within the selected category (Sport codes, Business sectors); null for all.</summary>
    public string? SubFilter { get; init; }
    /// <summary>The selected category's sub-tabs (empty if it has none) and how many stories each would show.</summary>
    public IReadOnlyList<SubTab> SubTabs { get; init; } = [];
    public IReadOnlyDictionary<string, int> SubCounts { get; init; } = new Dictionary<string, int>();
    public HeadlineSearch? Search { get; init; }
    /// <summary>"nationwide" or a state code; null for all locations.</summary>
    public string? LocationFilter { get; init; }
    /// <summary>Only stories covered by at least one local (non-nationwide) outlet.</summary>
    public bool LocalOnly { get; init; }
    public required IReadOnlyList<string> Locations { get; init; }
    /// <summary>The reader's area when "near me" is on; null otherwise.</summary>
    public UserArea? Near { get; init; }
    /// <summary>The stored near-me choice; null when nothing is stored yet (the page will try to detect the location).</summary>
    public NearPreference? NearPreference { get; init; }
    /// <summary>How close each listed story is to the reader (only when "near me" is on).</summary>
    public IReadOnlyDictionary<int, StoryProximity> Proximities { get; init; } = new Dictionary<int, StoryProximity>();
    /// <summary>The map the reader picks an area on: every state, with each local outlet's area.</summary>
    public required IReadOnlyList<MapState> MapStates { get; init; }
    /// <summary>How many stories each category tab would show, for the current view and owner.</summary>
    public IReadOnlyDictionary<Category, int> CategoryCounts { get; init; } = new Dictionary<Category, int>();
    public int AllCount { get; init; }
    public bool Exclusive { get; init; }
    public int TotalArticles { get; init; }
    public DateTime? BuiltUtc { get; init; }
}

public sealed class SourcesViewModel
{
    /// <summary>Latest daily ownership check, per source.</summary>
    public required OwnershipStore.Snapshot Ownership { get; init; }
    public required IReadOnlyList<OwnerSummary> Owners { get; init; }
    public required int TotalArticles { get; init; }
    public required int WindowHours { get; init; }
}

public sealed record OwnerSummary(OwnerGroup Owner, int ArticleCount, int StoryCount, IReadOnlyList<SourceSummary> Sources);

public sealed record SourceSummary(SourceDefinition Source, FeedStatus? Status, int ArticleCount);

/// <summary>An owner's profile: who they are (in their own words where we have them) and every outlet they own.</summary>
public sealed class OwnerProfileViewModel
{
    public required OwnershipStore.Snapshot Ownership { get; init; }
    public required OwnerGroup Owner { get; init; }
    public required IReadOnlyList<SourceSummary> Sources { get; init; }
    public required int ArticleCount { get; init; }
    public required int TotalArticles { get; init; }
    public required int StoryCount { get; init; }
    /// <summary>Stories no other owner group covered.</summary>
    public required int ExclusiveCount { get; init; }
    public required IReadOnlyList<Story> RecentStories { get; init; }
    public required int WindowHours { get; init; }
}

/// <summary>The welcome (landing) page: what the site does, with live numbers and a real example story.</summary>
public sealed class WelcomeViewModel
{
    public required int OutletCount { get; init; }
    public required int ArticleCount { get; init; }
    /// <summary>Stories covered by two or more owners right now.</summary>
    public required int SharedStoryCount { get; init; }
    public required int AreaCount { get; init; }
    /// <summary>Each owner and how many of our outlets it owns, most first.</summary>
    public required IReadOnlyList<(OwnerGroup Owner, int Outlets)> Owners { get; init; }
    /// <summary>The most written-about story right now, shown as an example; null before the first poll.</summary>
    public Story? Example { get; init; }
    public DateTime? BuiltUtc { get; init; }
}
