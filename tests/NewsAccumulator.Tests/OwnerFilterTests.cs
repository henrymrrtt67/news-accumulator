using NewsAccumulator.Web.Models;
using NewsAccumulator.Web.Services;
using NewsAccumulator.Web.ViewModels;

namespace NewsAccumulator.Tests;

public class OwnerFilterTests
{
    private static readonly OwnerGroup Abc = new() { Key = "abc", Name = "ABC" };
    private static readonly OwnerGroup Nine = new() { Key = "nine", Name = "Nine" };
    private static readonly OwnerGroup Acm = new() { Key = "acm", Name = "ACM" };
    private static readonly SourceDefinition Src = new() { Id = "s", Location = "Nationwide" };

    private static Story StoryFrom(int id, params OwnerGroup[] owners)
    {
        var articles = owners.Select((o, i) => new ArticleView(id * 10 + i, "t", "u", "", DateTime.UtcNow, Src, o, Category.Local)).ToList();
        return new Story(id, articles[0], articles, owners, [], Category.Local);
    }

    private static readonly Story[] Stories =
    [
        StoryFrom(1, Abc), StoryFrom(2, Nine), StoryFrom(3, Acm), StoryFrom(4, Abc, Nine), StoryFrom(5, Nine, Acm), StoryFrom(6, Abc, Nine, Acm),
    ];

    private static int[] Ids(string[] owners, bool exclusive = false) =>
        StoryService.Filter(Stories, new StoryFilter(StoryView.Latest, owners, exclusive)).Select(s => s.Id).ToArray();

    [Fact]
    public void Several_owners_match_stories_covered_by_any_of_them() =>
        Assert.Equal([2, 3, 4, 5, 6], Ids(["nine", "acm"]));

    [Fact]
    public void Only_these_owners_means_nobody_else_covered_it() =>
        Assert.Equal([2, 3, 5], Ids(["nine", "acm"], exclusive: true));

    [Fact]
    public void One_owner_still_works_as_before()
    {
        Assert.Equal([1, 4, 6], Ids(["abc"]));
        Assert.Equal([1], Ids(["abc"], exclusive: true));
    }

    [Fact]
    public void No_owners_means_all() => Assert.Equal([1, 2, 3, 4, 5, 6], Ids([]));

    [Fact]
    public void Legend_chips_toggle_owners_in_catalogue_order()
    {
        var model = new StoryListViewModel
        {
            Stories = [], View = StoryView.Latest, Owners = [Abc, Nine, Acm], Locations = [], NearOptions = [],
            OwnerFilters = [Nine],
        };
        Assert.Equal("nine", model.OwnerParam);
        Assert.Equal("abc,nine", model.OwnerParamToggling("abc"));  // added, in catalogue order
        Assert.Null(model.OwnerParamToggling("nine"));               // removing the last one clears the filter
    }
}
