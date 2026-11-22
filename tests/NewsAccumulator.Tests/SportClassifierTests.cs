using NewsAccumulator.Web.Services;

namespace NewsAccumulator.Tests;

public class SportClassifierTests
{
    private static SportType Title(string title) => SportClassifier.Classify("https://example.com/story/1/x/", [], title, "");

    [Theory]
    // Real headlines from the feeds.
    [InlineData("Roos, Demons storm into AFLW grand final after Ticketmaster outage wreaks havoc for fans", SportType.Football)]
    [InlineData("Western Bulldogs draftee Khaled El Souki’s wild draft party steals the show", SportType.Football)]
    [InlineData("AFL Draft: Fremantle Dockers pull draft shock by snaring 24-year-old Perth Demon Kane Johnston", SportType.Football)]
    [InlineData("Melbourne Storm boss admits Craig Bellamy’s future holding up multimillion-dollar deals", SportType.RugbyLeague)]
    [InlineData("Three cities, three nights: NRL’s global round concept revealed", SportType.RugbyLeague)]
    [InlineData("Sydney on brink of losing State of Origin clash at Accor Stadium for 2027 amid government feud", SportType.RugbyLeague)]
    [InlineData("A Wallabies captain was told he’d back from injury in 10 days. It took two years", SportType.RugbyUnion)]
    [InlineData("'No-one is going to break us': Boks rally round Rassie", SportType.RugbyUnion)]
    [InlineData("NFL First Down Under: Vikings vs 49ers has game-of-the-year potential", SportType.Nfl)]
    [InlineData("Man Utd boss not fazed after US World Cup job pressure", SportType.PremierLeague)]
    [InlineData("Matildas ace Caitlin Foord lands major honour in Asian football awards", SportType.Soccer)]
    [InlineData("Bruised Bayern suffer worrying setbacks against Cologne", SportType.Soccer)]
    [InlineData("Double trouble as Wanderers stun Reds for ALM victory", SportType.Soccer)]
    [InlineData("Socceroos prodigy Akol Akon stuns powerhouse Argentina in U17 World Cup heist", SportType.Soccer)]
    // Everything else.
    [InlineData("Cummins to remain as Australia's Test captain", SportType.Cricket)]
    [InlineData("Verstappen grabs pole in Vegas after champ relegated", SportType.Other)]
    [InlineData("Perth Wildcats fall to another NBL loss as Cairns Taipans run wild in final quarter burst", SportType.Other)]
    [InlineData("Top four seeds seal spots in ATP Finals semi-finals", SportType.Other)]
    public void Classifies_headlines(string title, SportType expected) => Assert.Equal(expected, Title(title));

    [Theory]
    [InlineData("https://7news.com.au/sport/afl/some-story-c-1", SportType.Football)]
    [InlineData("https://7news.com.au/sport/aflw/some-story-c-1", SportType.Football)]
    [InlineData("https://thewest.com.au/sport/west-coast-eagles/some-story-c-1", SportType.Football)]
    [InlineData("https://7news.com.au/sport/rugby-league/some-story-c-1", SportType.RugbyLeague)]
    [InlineData("https://thewest.com.au/sport/rugby-union/some-story-c-1", SportType.RugbyUnion)]
    [InlineData("https://7news.com.au/sport/soccer/some-story-c-1", SportType.Soccer)]
    [InlineData("https://www.theguardian.com/football/2026/nov/21/story", SportType.Soccer)]
    [InlineData("https://7news.com.au/sport/nfl/some-story-c-1", SportType.Nfl)]
    [InlineData("https://7news.com.au/sport/cricket/some-story-c-1", SportType.Cricket)]
    public void Uses_url_sections(string url, SportType expected) =>
        Assert.Equal(expected, SportClassifier.Classify(url, [], "Headline", ""));

    [Theory]
    [InlineData("Sport / NRL", SportType.RugbyLeague)]
    [InlineData("Sport / Rugby Union", SportType.RugbyUnion)]
    [InlineData("Sport / AFL", SportType.Football)]
    [InlineData("AFL Women’s", SportType.Football)]
    [InlineData("Sport / Cricket", SportType.Cricket)]
    public void Uses_feed_tags(string tag, SportType expected) =>
        Assert.Equal(expected, SportClassifier.Classify("https://example.com/a/b/c", [tag], "Headline", ""));

    [Theory]
    // Real misfires: a place name in the summary must not beat the article's own sport section.
    [InlineData("https://thewest.com.au/sport/athletics/alwyn-barnesby-c-1", "Alwyn Barnesby just keeps on running", "Barnesby broke the record at the Revo Fremantle Running Festival")]
    [InlineData("https://thewest.com.au/sport/basketball/dominant-han-c-1", "Dominant Han helps Venom end WNBL losing streak", "Geelong Venom defeated the Southside Melbourne Flyers in Geelong.")]
    public void Other_sports_stay_in_other(string url, string title, string summary) =>
        Assert.Equal(SportType.Other, SportClassifier.Classify(url, [], title, summary));

    [Fact]
    public void Premier_league_club_in_a_soccer_section_is_premier_league() =>
        Assert.Equal(SportType.PremierLeague,
            SportClassifier.Classify("https://7news.com.au/sport/soccer/x-c-1", [], "Arsenal go top after late winner", ""));

    [Fact]
    public void Story_takes_most_common_code_ignoring_other()
    {
        Assert.Equal(SportType.Football, SportClassifier.ForStory([SportType.Football, SportType.Football, SportType.Other], SportType.Other));
        Assert.Equal(SportType.Other, SportClassifier.ForStory([SportType.Other, SportType.Other], SportType.Other));
        Assert.Equal(SportType.RugbyUnion, SportClassifier.ForStory([SportType.RugbyUnion, SportType.RugbyLeague], SportType.RugbyUnion));
    }

    [Theory]
    [InlineData("afl", SportType.Football)] // old slug still works
    [InlineData("football", SportType.Football)]
    [InlineData("cricket", SportType.Cricket)]
    [InlineData("rugby-league", SportType.RugbyLeague)]
    [InlineData("Premier-League", SportType.PremierLeague)]
    [InlineData("other", SportType.Other)]
    [InlineData("tennis", null)]
    [InlineData(null, null)]
    public void Parses_slugs(string? slug, SportType? expected) => Assert.Equal(expected, SportClassifier.FromSlug(slug));
}

public class LocalSportTests
{
    private static SportType Local(string title, string summary, params string[] states) =>
        SportClassifier.Classify("https://www.example.com.au/story/1/slug/", [], title, summary, states);

    [Theory]
    // Real regional headlines: local Australian rules football is Football.
    [InlineData("How this club's unique, 'win-win situation' is attracting high-level talent", "Some big names are joining an NTFA Premier League club.", "TAS")]
    [InlineData("Premiership coach backs NTFL talks amid fears expansion could dilute talent", "An NTFA club's coach would 'love to be part of' a revived league.", "TAS")]
    [InlineData("Leading club signs Brisbane VFL player, who plays like 'Sam Cattapan'", "Northern Territory star praises Ovens and Murray recruit.", "NSW", "VIC")]
    [InlineData("'Cherry on top': Star forward makes shock call on his football future", "'I just thought if I don't have a go, I will never know.'", "NSW", "VIC")]
    [InlineData("A consistent Talent League performer is excited for his next football journey", "It comes after a breakout season at representative level.", "VIC")]
    [InlineData("Teen midfielder eyes state league shot after MCUE best and fairest", "He's keen to test his talents at a higher level next season.", "NSW")]
    public void Local_australian_rules_is_football(string title, string summary, params string[] states) =>
        Assert.Equal(SportType.Football, Local(title, summary, states));

    [Fact]
    public void Footy_means_rugby_league_in_nsw_and_qld()
    {
        Assert.Equal(SportType.RugbyLeague,
            Local("City keen to make Raiders' Wagga round 'a weekend celebration of footy'", "", "NSW"));
        Assert.Equal(SportType.RugbyLeague, Local("Footy finals fever grips the town", "", "QLD"));
        Assert.Equal(SportType.Football, Local("Footy finals fever grips the town", "", "VIC"));
        Assert.Equal(SportType.Other, Local("Footy finals fever grips the town", "")); // nationwide outlet: no hint
    }

    [Fact]
    public void Football_only_means_australian_rules_in_aussie_rules_states()
    {
        Assert.Equal(SportType.Football, Local("Club confirms football director", "", "SA"));
        Assert.Equal(SportType.Other, Local("Club confirms football director", "", "NSW"));
        // A soccer signal beats the regional "football" hint.
        Assert.Equal(SportType.Soccer, Local("Football Australia backs Matildas coach", "", "VIC"));
    }

    [Theory]
    [InlineData("Two hat-tricks on same night... who said Twenty20 was just a batters game?", "Two local footy teammates pulled off a rare cricket feat in EVCA.", "VIC")]
    [InlineData("Leather on willow: stunning shots from around Bendigo's cricket grounds", "Check out the cricket action caught by the Bendigo Advertiser.", "VIC")]
    [InlineData("'We bloody love him' - every club has an unsung cricketer who gives everything", "Matt's happy to do whatever he needs to for beloved club.", "NSW", "VIC")]
    public void Local_cricket_is_cricket(string title, string summary, params string[] states) =>
        Assert.Equal(SportType.Cricket, Local(title, summary, states));

    [Fact]
    public void Local_rugby_league_competition_is_rugby_league() =>
        Assert.Equal(SportType.RugbyLeague,
            Local("PMP signings tracker: Grand final hero departs as more familiar faces rejoin", "", "NSW"));
}
