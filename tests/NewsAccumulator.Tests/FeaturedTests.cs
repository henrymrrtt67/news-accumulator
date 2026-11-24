using NewsAccumulator.Web.Models;
using NewsAccumulator.Web.Services;
using NewsAccumulator.Web.ViewModels;

namespace NewsAccumulator.Tests;

public class FeaturedTests
{
    private static readonly DateTime Now = new(2026, 11, 24, 6, 0, 0, DateTimeKind.Utc);
    private static readonly OwnerGroup[] Owners = Enumerable.Range(0, 8)
        .Select(i => new OwnerGroup { Key = $"o{i}", Name = $"Owner {i}" }).ToArray();
    private static readonly SourceDefinition Source = new() { Id = "s", Name = "Outlet", Location = "Nationwide" };

    /// <summary>A story covered by the first <paramref name="owners"/> owners, one article each (plus extras).</summary>
    private static Story Make(int id, int owners, double firstHoursAgo = 10, double latestHoursAgo = 1, int extraArticles = 0, string title = "A headline")
    {
        var covered = Owners.Take(owners).ToList();
        var articles = covered.Select((o, i) => new ArticleView(id * 100 + i, i == 0 ? title : "Other words",
                "https://x/" + id + "/" + i, "", Now.AddHours(i == 0 ? -firstHoursAgo : -latestHoursAgo), Source, o, Category.Local))
            .Concat(Enumerable.Range(0, extraArticles).Select(k => new ArticleView(id * 100 + 50 + k, "More", "https://x/" + id + "/e" + k, "",
                Now.AddHours(-latestHoursAgo), Source, covered[0], Category.Local)))
            .ToList();
        return new Story(id, articles[0], articles, covered, Owners.Except(covered).ToList(), Category.Local);
    }

    [Fact]
    public void Picks_the_five_stories_covered_by_the_most_owners()
    {
        var stories = new[] { Make(1, 2), Make(2, 7), Make(3, 4), Make(4, 6), Make(5, 3), Make(6, 5), Make(7, 1) };
        var set = Featured.Pick(stories, Now);
        Assert.Equal([2, 4, 6, 3, 5], set.MostCovered.Select(f => f.Story.Id));
    }

    [Fact]
    public void Ties_go_to_the_story_with_more_articles()
    {
        var set = Featured.Pick([Make(1, 4), Make(2, 4, extraArticles: 3)], Now);
        Assert.Equal([2, 1], set.MostCovered.Select(f => f.Story.Id));
    }

    [Fact]
    public void Stories_nobody_has_written_about_for_a_day_drop_out()
    {
        var set = Featured.Pick([Make(1, 8, firstHoursAgo: 40, latestHoursAgo: 30), Make(2, 3)], Now);
        Assert.Equal([2], set.MostCovered.Select(f => f.Story.Id));
    }

    [Fact]
    public void Single_owner_stories_are_never_featured() =>
        Assert.True(Featured.Pick([Make(1, 1, extraArticles: 20)], Now).IsEmpty);

    [Fact]
    public void A_new_story_taken_up_by_three_owners_is_breaking()
    {
        Assert.True(Featured.IsBreaking(Make(1, 3, firstHoursAgo: 1, latestHoursAgo: 0.5), Now));
        Assert.False(Featured.IsBreaking(Make(2, 3, firstHoursAgo: 5), Now));            // not new
        Assert.False(Featured.IsBreaking(Make(3, 2, firstHoursAgo: 1, latestHoursAgo: 0.5), Now)); // not spreading
    }

    [Theory]
    [InlineData("BREAKING: Parliament suspended", true)]
    [InlineData("Breaking news - storm hits Sydney", true)]
    [InlineData("Live updates: election count", true)]
    [InlineData("Record-breaking heat for Perth", false)]
    [InlineData("Breaking the cycle of poverty", false)]
    public void A_breaking_headline_counts_once_another_owner_follows(string title, bool expected) =>
        Assert.Equal(expected, Featured.IsBreaking(Make(1, 2, firstHoursAgo: 1, latestHoursAgo: 0.5, title: title), Now));

    [Fact]
    public void Breaking_stories_outside_the_top_five_are_shown_first_and_not_repeated()
    {
        var top = Enumerable.Range(1, 5).Select(i => Make(i, 8 - i % 2)).ToList();          // 7–8 owners each
        var breaking = Make(10, 3, firstHoursAgo: 1, latestHoursAgo: 0.2);                // new, 3 owners
        var set = Featured.Pick([.. top, breaking], Now);

        Assert.Equal([10], set.Breaking.Select(f => f.Story.Id));
        Assert.DoesNotContain(10, set.MostCovered.Select(f => f.Story.Id));
        Assert.Equal(6, set.StoryIds.Distinct().Count());
    }

    [Fact]
    public void A_breaking_story_in_the_top_five_is_flagged_there()
    {
        var set = Featured.Pick([Make(1, 6, firstHoursAgo: 1, latestHoursAgo: 0.2), Make(2, 3)], Now);
        Assert.Empty(set.Breaking);
        Assert.True(set.MostCovered[0].Breaking);
        Assert.False(set.MostCovered[1].Breaking);
    }
}
