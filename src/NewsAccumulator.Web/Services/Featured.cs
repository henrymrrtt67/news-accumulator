using System.Text.RegularExpressions;
using NewsAccumulator.Web.ViewModels;

namespace NewsAccumulator.Web.Services;

/// <summary>A story in the front page's featured space.</summary>
public sealed record FeaturedStory(Story Story, bool Breaking);

/// <summary>The featured space: breaking stories first, then the most written-about stories across owners.</summary>
public sealed record FeaturedSet(IReadOnlyList<FeaturedStory> Breaking, IReadOnlyList<FeaturedStory> MostCovered)
{
    public static readonly FeaturedSet Empty = new([], []);
    public bool IsEmpty => Breaking.Count == 0 && MostCovered.Count == 0;
    public IEnumerable<int> StoryIds => Breaking.Concat(MostCovered).Select(f => f.Story.Id);
}

/// <summary>
/// Picks the featured stories.
/// <list type="bullet">
/// <item><b>Most written about:</b> the <see cref="MostCoveredCount"/> stories covered by the most ownership groups, then
/// the most articles, then the most recent. Only stories still being written about (an article in the last
/// <see cref="CurrentHours"/> hours) and carried by at least <see cref="MinOwners"/> owners.</item>
/// <item><b>Breaking:</b> first reported within <see cref="BreakingHours"/> hours, and either already picked up by
/// <see cref="BreakingMinOwners"/> owners or headlined "Breaking"/"Live" by an outlet with at least one other owner
/// following. Breaking stories that aren't among the most written about are shown first (up to
/// <see cref="MaxBreaking"/>).</item>
/// </list>
/// </summary>
public static partial class Featured
{
    public const int MostCoveredCount = 5;
    public const int MinOwners = 2;
    public const int CurrentHours = 24;
    public const int BreakingHours = 3;
    public const int BreakingMinOwners = 3;
    public const int MaxBreaking = 2;

    public static FeaturedSet Pick(IEnumerable<Story> stories, DateTime nowUtc)
    {
        var all = stories.ToList();

        var mostCovered = all
            .Where(s => s.CoveredBy.Count >= MinOwners && s.LatestUtc >= nowUtc.AddHours(-CurrentHours))
            .OrderByDescending(s => s.CoveredBy.Count)
            .ThenByDescending(s => s.Articles.Count)
            .ThenByDescending(s => s.LatestUtc)
            .Take(MostCoveredCount)
            .Select(s => new FeaturedStory(s, IsBreaking(s, nowUtc)))
            .ToList();

        var shown = mostCovered.Select(f => f.Story.Id).ToHashSet();
        var breaking = all
            .Where(s => !shown.Contains(s.Id) && IsBreaking(s, nowUtc))
            .OrderByDescending(s => s.CoveredBy.Count)
            .ThenByDescending(s => s.Articles.Count)
            .ThenByDescending(s => s.First.PublishedUtc)
            .Take(MaxBreaking)
            .Select(s => new FeaturedStory(s, Breaking: true))
            .ToList();

        return new FeaturedSet(breaking, mostCovered);
    }

    /// <summary>New and spreading: first reported recently, and taken up quickly by several owners.</summary>
    public static bool IsBreaking(Story story, DateTime nowUtc)
    {
        if (story.First.PublishedUtc < nowUtc.AddHours(-BreakingHours)) return false;
        if (story.CoveredBy.Count >= BreakingMinOwners) return true;
        return story.CoveredBy.Count >= 2 && story.Articles.Any(a => BreakingHeadline().IsMatch(a.Title));
    }

    /// <summary>"BREAKING: …", "Breaking news - …", "LIVE: …", "Live updates: …" (but not "record-breaking").</summary>
    [GeneratedRegex(@"^\s*(breaking( news)?|live( updates| blog)?)\s*[:\-–—|]", RegexOptions.IgnoreCase)]
    private static partial Regex BreakingHeadline();
}
