using NewsAccumulator.Web.Services;

namespace NewsAccumulator.Tests;

public class StoryClustererTests
{
    private static readonly DateTime T0 = new(2026, 11, 21, 0, 0, 0, DateTimeKind.Utc);

    private static ClusterItem Item(int id, string title, double hours = 0, string summary = "") =>
        new(id, title, summary, T0.AddHours(hours));

    // Unrelated filler so IDF has a realistic background to work against.
    private static IEnumerable<ClusterItem> Filler() =>
    [
        Item(100, "Interest rates held steady by Reserve Bank board"),
        Item(101, "Matildas name squad for Olympic qualifiers"),
        Item(102, "Heatwave warning issued for western Sydney suburbs"),
        Item(103, "Victorian government announces new housing targets"),
        Item(104, "Police investigate suspicious fire at Geelong warehouse"),
        Item(105, "Queensland floods force evacuations in Townsville"),
    ];

    [Fact]
    public void Groups_differently_worded_headlines_about_the_same_event()
    {
        var items = Filler().Concat(
        [
            Item(1, "Qantas fined $100 million over ghost flights scandal"),
            Item(2, "Federal Court hits Qantas with $100m penalty for ghost flights", 2),
            Item(3, "Ghost flights: Qantas ordered to pay record fine", 5),
        ]).ToList();

        var clusters = StoryClusterer.Cluster(items);

        var qantas = Assert.Single(clusters, c => c.Contains(1));
        Assert.Equal([1, 2, 3], qantas.Order());
    }

    [Fact]
    public void Keeps_unrelated_stories_apart()
    {
        var clusters = StoryClusterer.Cluster(Filler().ToList());
        Assert.All(clusters, c => Assert.Single(c));
    }

    // Reported 24 Nov 2026: three injury stories grouped as one because they share "suffers" and "injury".
    private static List<ClusterItem> InjuryStories() => Filler().Concat(
    [
        Item(1, "Woman suffers serious eye injury in assault"),
        Item(2, "New Socceroos star Eli Adams suffers ACL injury at training as 12-month recovery begins", 3),
        Item(3, "Mahli Beardman suffers another injury setback after stunning ODI debut for Australia", 6),
    ]).ToList();

    [Fact]
    public void Two_shared_everyday_words_without_a_name_are_not_the_same_story()
    {
        var clusters = StoryClusterer.Cluster(InjuryStories());
        Assert.All(clusters, c => Assert.Single(c));
    }

    [Fact]
    public void Without_the_name_rule_those_injury_stories_would_be_grouped()
    {
        // Shows the test above exercises the rule: allowing two-word matches without a name groups them.
        var clusters = StoryClusterer.Cluster(InjuryStories(), new ClusterOptions { MinTermsWithoutName = 2 });
        Assert.Contains(clusters, c => c.Count > 1);
    }

    [Fact]
    public void Two_shared_terms_are_enough_when_one_is_a_name()
    {
        var items = Filler().Concat(
        [
            Item(1, "Beardman injury setback after ODI debut"),
            Item(2, "Fresh setback for Beardman as fast bowler sidelined", 4),
        ]).ToList();
        var clusters = StoryClusterer.Cluster(items);
        Assert.Contains(clusters, c => c.Order().SequenceEqual([1, 2]));
    }

    [Theory]
    [InlineData("socceroo", true)]   // always capitalised mid-headline
    [InlineData("beardman", true)]
    [InlineData("injury", false)]    // lower case in sentence-case headlines
    [InlineData("suffer", false)]
    [InlineData("mahli", true)]      // only ever seen first: given the benefit of the doubt
    public void Tells_names_from_everyday_words_by_how_headlines_write_them(string token, bool expected)
    {
        var nameLike = StoryClusterer.NameLikeWords(InjuryStories().Select(i => i.Title));
        Assert.Equal(expected, nameLike(token));
    }

    [Fact]
    public void Title_case_headlines_dont_make_everyday_words_look_like_names()
    {
        var nameLike = StoryClusterer.NameLikeWords(
        [
            "Socceroos Star Suffers ACL Injury At Training",       // Title Case: ignored
            "Woman suffers serious eye injury in assault",
        ]);
        Assert.False(nameLike("injury"));
    }

    [Fact]
    public void Does_not_merge_matching_headlines_far_apart_in_time()
    {
        var items = Filler().Concat(
        [
            Item(1, "Qantas fined over ghost flights scandal"),
            Item(2, "Qantas fined over ghost flights scandal", hours: 24 * 5),
        ]).ToList();

        var clusters = StoryClusterer.Cluster(items);

        Assert.DoesNotContain(clusters, c => c.Contains(1) && c.Contains(2));
    }

    [Fact]
    public void Dates_alone_do_not_link_recurring_pieces()
    {
        var items = Filler().Concat(
        [
            Item(1, "Photos of the week, November 21, 2026"),
            Item(2, "Your horoscope for the weekend of November 21-22, 2026"),
            Item(3, "Market update for Friday 20th of November 2026"),
        ]).ToList();

        var clusters = StoryClusterer.Cluster(items);

        Assert.All(clusters.Where(c => c.Any(id => id < 100)), c => Assert.Single(c));
    }

    [Fact]
    public void A_recurring_phrase_alone_does_not_make_the_same_story()
    {
        var items = Filler().Concat(
        [
            Item(1, "Global Ticketmaster outage hits AFLW preliminary final crowds"),
            Item(2, "Ticketmaster outage leaves AFLW preliminary final fans stuck outside", 1),
            Item(3, "Sydney riding belief ahead of AFLW preliminary final against North", 2),
            Item(4, "Tayla Harris welcomes physicality before AFLW preliminary final", 3),
            Item(5, "Roos star returns for AFLW preliminary final duel with Swans", 4),
        ]).ToList();

        var clusters = StoryClusterer.Cluster(items);

        var outage = Assert.Single(clusters, c => c.Contains(1));
        Assert.Equal([1, 2], outage.Order());
    }

    [Fact]
    public void Chains_do_not_join_unrelated_ends()
    {
        // 1~2 share "reef bleaching", 2~3 share "reef tourism"; 1 and 3 share only "reef".
        var items = Filler().Concat(
        [
            Item(1, "Great Barrier Reef bleaching event declared by scientists"),
            Item(2, "Reef bleaching threatens Cairns tourism operators"),
            Item(3, "Cairns tourism operators back new Reef visitor levy"),
        ]).ToList();

        var clusters = StoryClusterer.Cluster(items);

        Assert.DoesNotContain(clusters, c => c.Contains(1) && c.Contains(3));
    }

    [Fact]
    public void One_shared_word_is_not_enough()
    {
        var items = Filler().Concat(
        [
            Item(1, "Bondi lifeguards rescue swimmers in rough surf"),
            Item(2, "Bondi Junction cafe wins national coffee award"),
        ]).ToList();

        var clusters = StoryClusterer.Cluster(items);

        Assert.DoesNotContain(clusters, c => c.Contains(1) && c.Contains(2));
    }

    [Fact]
    public void Syndicated_copies_are_one_story()
    {
        // The same ACM network story in 20 regional papers, plus Nine's version with different wording.
        var copies = Enumerable.Range(1, 20)
            .Select(i => Item(i, "Ditch crowded city spots for Australia's most offbeat New Year's Eve getaways", i * 0.1));
        var items = Filler().Concat(copies).Append(Item(50, "Offbeat New Year's Eve getaways away from crowded city spots", 3)).ToList();

        var clusters = StoryClusterer.Cluster(items);

        var story = Assert.Single(clusters, c => c.Contains(1));
        Assert.Equal(21, story.Count);       // all 20 copies and the differently worded version
        Assert.Contains(50, story);
        Assert.Equal(Filler().Count() + 1, clusters.Count); // the filler stories stay apart
    }

    [Fact]
    public void Heavy_syndication_does_not_stop_other_outlets_matching()
    {
        // Nine's four metros run the same Qantas headline; the ABC words it differently.
        var nine = Enumerable.Range(1, 4).Select(i => Item(i, "Qantas fined $100 million over ghost flights scandal", i));
        var items = Filler().Concat(nine).Append(Item(9, "Federal Court hits Qantas with $100m penalty for ghost flights", 5)).ToList();

        var story = Assert.Single(StoryClusterer.Cluster(items), c => c.Contains(1));
        Assert.Equal([1, 2, 3, 4, 9], story.Order().ToArray());
    }

    [Fact]
    public void Short_identical_labels_are_not_copies()
    {
        var items = Filler().Concat([Item(1, "Live updates"), Item(2, "Live updates", 1)]).ToList();
        Assert.DoesNotContain(StoryClusterer.Cluster(items), c => c.Contains(1) && c.Contains(2));
    }

    [Fact]
    public void Copies_days_apart_are_separate_stories()
    {
        var items = Filler().Concat(
        [
            Item(1, "Council approves new library for the town centre"),
            Item(2, "Council approves new library for the town centre", 72),
        ]).ToList();
        Assert.DoesNotContain(StoryClusterer.Cluster(items), c => c.Contains(1) && c.Contains(2));
    }
}
