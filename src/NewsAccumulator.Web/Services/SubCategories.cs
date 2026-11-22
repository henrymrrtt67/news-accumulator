using NewsAccumulator.Web.ViewModels;

namespace NewsAccumulator.Web.Services;

/// <summary>One sub-tab: its URL slug, its tab name, and a shorter name for story labels.</summary>
public sealed record SubTab(string Slug, string Name, string ShortName);

/// <summary>
/// Sub-tabs inside a category (?sub=): Sport is split by code (<see cref="SportClassifier"/>) and Business by
/// sector (<see cref="BusinessClassifier"/>). Each has an "other" tab for stories that fit none of the others.
/// Adding sub-tabs to another category means adding a classifier and a case here.
/// </summary>
public static class SubCategories
{
    public const string OtherSlug = "other";

    private static readonly IReadOnlyList<SubTab> Sport = Enum.GetValues<SportType>()
        .Select(s => new SubTab(SportClassifier.Slug(s), SportClassifier.DisplayName(s), SportClassifier.DisplayName(s)))
        .ToList();

    private static readonly IReadOnlyList<SubTab> Business = Enum.GetValues<BusinessSector>()
        .Select(s => new SubTab(BusinessClassifier.Slug(s), BusinessClassifier.DisplayName(s), BusinessClassifier.ShortName(s)))
        .ToList();

    /// <summary>The sub-tabs of a category, in order; empty if it has none.</summary>
    public static IReadOnlyList<SubTab> For(Category category) => category switch
    {
        Category.Sport => Sport,
        Category.Business => Business,
        _ => [],
    };

    /// <summary>The story's sub-tab within its own category, or null if the category has none.</summary>
    public static SubTab? Of(Story story) => story.Category switch
    {
        Category.Sport => Sport[(int)story.Sport],
        Category.Business => Business[(int)story.Sector],
        _ => null,
    };

    /// <summary>
    /// Resolves a ?sub= slug. With a category, the slug must be one of its tabs. Without one, a slug that
    /// belongs to exactly one category picks that category ("other" alone is ambiguous, so it's ignored).
    /// "afl" still means Football, from when that tab was named AFL.
    /// </summary>
    public static (Category Category, string Slug)? Resolve(Category? category, string? slug)
    {
        if (string.IsNullOrWhiteSpace(slug)) return null;
        if (slug.Equals("afl", StringComparison.OrdinalIgnoreCase)) slug = SportClassifier.Slug(SportType.Football);

        var matches = Enum.GetValues<Category>()
            .Where(c => category is null || c == category)
            .SelectMany(c => For(c).Where(t => t.Slug.Equals(slug, StringComparison.OrdinalIgnoreCase)).Select(t => (c, t.Slug)))
            .ToList();
        return matches.Count == 1 ? matches[0] : null;
    }
}
