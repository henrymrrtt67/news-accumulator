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
}
