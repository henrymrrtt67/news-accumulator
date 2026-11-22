using System.Text.RegularExpressions;

namespace NewsAccumulator.Web.Services;

/// <summary>Sub-tabs of the Sport category. Order here is the order of the tabs.</summary>
public enum SportType { Football, Soccer, RugbyLeague, RugbyUnion, Nfl, PremierLeague, Cricket, Other }

/// <summary>
/// Sorts sport articles into codes, using the same signals as <see cref="Categoriser"/>: feed tags
/// ("Sport / NRL"), URL sections (/sport/rugby-union/), then team and competition names in the headline.
/// "Football" means Australian rules football at every level: the AFL and AFLW, and state and local
/// leagues (WAFL, SANFL, VFL, NTFA, Ovens and Murray…). Only names that belong to one code are used:
/// "Bulldogs", "Tigers", "Eagles", "Lions", "Storm", "Broncos" and "Hawks" are each shared by several
/// codes (or are ordinary words), so they're left out. "Footy" and "football" depend on where the outlet
/// is: Australian rules in VIC, SA, WA, TAS and NT, rugby league ("footy") in NSW and QLD.
/// Premier League is a soccer competition; an EPL story goes to Premier League rather than Soccer.
/// Anything without a signal (tennis, racing, motorsport, basketball…) is Other.
/// </summary>
public static class SportClassifier
{
    private const int TagWeight = 3, UrlWeight = 4, TitleWeight = 2, SummaryWeight = 1;

    public static string DisplayName(SportType s) => s switch
    {
        SportType.Football => "Football",
        SportType.Soccer => "Soccer",
        SportType.RugbyLeague => "Rugby League",
        SportType.RugbyUnion => "Rugby Union",
        SportType.Nfl => "NFL",
        SportType.PremierLeague => "Premier League",
        SportType.Cricket => "Cricket",
        _ => "Other",
    };

    public static string Slug(SportType s) => s switch
    {
        SportType.Football => "football",
        SportType.Soccer => "soccer",
        SportType.RugbyLeague => "rugby-league",
        SportType.RugbyUnion => "rugby-union",
        SportType.Nfl => "nfl",
        SportType.PremierLeague => "premier-league",
        SportType.Cricket => "cricket",
        _ => "other",
    };

    /// <summary>Parses a tab slug. "afl" (the tab's earlier name) still works for old links.</summary>
    public static SportType? FromSlug(string? slug) =>
        string.Equals(slug, "afl", StringComparison.OrdinalIgnoreCase)
            ? SportType.Football
            : Enum.GetValues<SportType>().Cast<SportType?>().FirstOrDefault(s => Slug(s!.Value).Equals(slug, StringComparison.OrdinalIgnoreCase));

    // States where "footy"/"football" means Australian rules, and where "footy" means rugby league.
    private static readonly HashSet<string> AussieRulesStates = ["VIC", "SA", "WA", "TAS", "NT"];
    private static readonly HashSet<string> RugbyLeagueStates = ["NSW", "QLD"];

    private static readonly string[] FootballWords =
    [
        "afl", "aflw", "afl women's", "afl women’s", "australian rules", "aussie rules", "brownlow", "coleman medal",
        "afl draft",
        // State and local leagues.
        "wafl", "wafl women's", "sanfl", "sanflw", "vfl", "vflw", "tsl", "tasmanian state league", "ntfl", "ntfa",
        "talent league", "coates talent league", "football netball league", "football-netball league", "fnl",
        "ovens and murray", "ovens & murray", "hampden league", "goulburn valley league", "riverina football",
        "hume league", "farrer league", "central highlands football", "bendigo football netball league", "bfnl",
        "ballarat football netball league", "gfnl", "afl canberra", "qafl", "best and fairest",
        "adelaide crows", "crows", "brisbane lions", "carlton", "collingwood", "magpies", "essendon", "bombers",
        "fremantle dockers", "dockers", "geelong cats", "gold coast suns", "gws giants",
        "hawthorn", "north melbourne", "port adelaide", "richmond", "st kilda", "sydney swans", "swans",
        "west coast eagles", "western bulldogs", "demons", "melbourne demons",
    ];

    private static readonly string[] RugbyLeagueWords =
    [
        "nrl", "nrlw", "rugby league", "state of origin", "maroons", "dally m", "peter mcdonald premiership", "pmp",
        "group 9", "group 10", "group 11", "group 21", "country rugby league",
        "canberra raiders", "raiders", "canterbury bulldogs", "canterbury-bankstown", "cronulla", "cronulla sharks",
        "gold coast titans", "titans", "manly", "sea eagles", "melbourne storm", "newcastle knights",
        "north queensland cowboys", "parramatta", "eels", "penrith", "penrith panthers", "rabbitohs", "souths",
        "sydney roosters", "roosters", "st george illawarra", "dragons", "wests tigers", "new zealand warriors",
    ];

    private static readonly string[] RugbyUnionWords =
    [
        "rugby union", "wallabies", "wallaroos", "super rugby", "all blacks", "springboks", "boks", "six nations",
        "bledisloe", "british and irish lions", "british & irish lions", "rugby world cup", "waratahs", "brumbies",
        "western force", "queensland reds", "rugby championship", "rugby sevens",
    ];

    private static readonly string[] NflWords =
    [
        "nfl", "super bowl", "quarterback", "touchdown", "49ers", "packers", "steelers", "patriots", "seahawks",
        "kansas city chiefs", "dallas cowboys", "philadelphia eagles", "miami dolphins", "minnesota vikings",
    ];

    private static readonly string[] PremierLeagueWords =
    [
        "english premier league", "the premier league", "epl", "arsenal", "chelsea", "liverpool fc", "liverpool", "manchester united", "man utd",
        "man united", "manchester city", "man city", "tottenham", "newcastle united", "aston villa", "everton",
        "west ham", "crystal palace", "fulham", "brentford", "nottingham forest", "bournemouth", "burnley",
        "sunderland", "leeds united", "wolverhampton",
    ];

    private static readonly string[] SoccerWords =
    [
        "soccer", "a-league", "a-leagues", "alm", "alw", "matildas", "socceroos", "fifa", "uefa",
        "champions league", "europa league", "nations league", "bundesliga", "la liga", "serie a", "ligue 1", "mls",
        "ballon d'or", "asian cup", "asian football", "bayern", "real madrid", "juventus", "psg", "messi", "ronaldo",
        "sydney fc", "melbourne victory", "melbourne city", "western sydney wanderers", "wanderers", "perth glory",
        "central coast mariners", "adelaide united", "brisbane roar", "western united", "macarthur fc",
        "wellington phoenix", "newcastle jets", "auckland fc", "football australia", "npl",
    ];

    private static readonly string[] CricketWords =
    [
        "cricket", "cricketer", "cricketers", "cricket australia", "test cricket", "the ashes", "ashes", "bbl", "wbbl",
        "big bash", "sheffield shield", "marsh cup", "t20", "t20i", "twenty20", "odi", "one-day international",
        "wicket", "wickets", "wicketkeeper", "innings", "batter", "batters", "leg-spinner", "spinner", "fast bowler",
        "sandpaper", "sandpapergate", "ball-tampering", "evca", "premier cricket",
        "cummins", "khawaja", "hazlewood", "starc", "labuschagne", "bancroft", "lehmann", "boland", "steve smith",
    ];

    private static Regex WordList(IEnumerable<string> words) => new(
        @"(?<![\p{L}\p{N}])(?:" + string.Join('|', words.OrderByDescending(w => w.Length).Select(Regex.Escape)) + @")(?![\p{L}\p{N}])",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly (SportType Sport, Regex Words)[] Lexicon =
    [
        (SportType.Football, WordList(FootballWords)),
        (SportType.RugbyLeague, WordList(RugbyLeagueWords)),
        (SportType.RugbyUnion, WordList(RugbyUnionWords)),
        (SportType.Nfl, WordList(NflWords)),
        (SportType.PremierLeague, WordList(PremierLeagueWords)),
        (SportType.Soccer, WordList(SoccerWords)),
        (SportType.Cricket, WordList(CricketWords)),
    ];

    // URL sections → code. Exact section names, as publishers use them.
    private static readonly Dictionary<string, SportType> Sections = new(StringComparer.OrdinalIgnoreCase)
    {
        ["afl"] = SportType.Football, ["aflw"] = SportType.Football, ["afl-state-of-origin"] = SportType.Football,
        ["fremantle-dockers"] = SportType.Football, ["west-coast-eagles"] = SportType.Football, ["wafl"] = SportType.Football,
        ["sanfl"] = SportType.Football, ["afl-football"] = SportType.Football, ["australian-rules"] = SportType.Football,
        ["nrl"] = SportType.RugbyLeague, ["rugby-league"] = SportType.RugbyLeague, ["nrlw"] = SportType.RugbyLeague,
        ["rugby-union"] = SportType.RugbyUnion, ["rugby"] = SportType.RugbyUnion,
        ["nfl"] = SportType.Nfl,
        ["premier-league"] = SportType.PremierLeague, ["english-premier-league"] = SportType.PremierLeague,
        ["soccer"] = SportType.Soccer, ["football"] = SportType.Soccer, ["a-league"] = SportType.Soccer,
        ["a-leagues"] = SportType.Soccer, ["matildas"] = SportType.Soccer, ["socceroos"] = SportType.Soccer,
        // Sections for sports without their own tab: strong evidence for Other, so a place name in the text
        // ("Fremantle", "Geelong") can't pull an athletics or basketball story into Football.
        ["cricket"] = SportType.Cricket, ["australian-cricket-team"] = SportType.Cricket, ["bbl"] = SportType.Cricket,
        ["wbbl"] = SportType.Cricket, ["the-ashes"] = SportType.Cricket,
        ["basketball"] = SportType.Other,
        ["nbl"] = SportType.Other, ["wnbl"] = SportType.Other, ["perth-wildcats"] = SportType.Other,
        ["athletics"] = SportType.Other, ["tennis"] = SportType.Other, ["golf"] = SportType.Other,
        ["motorsport"] = SportType.Other, ["moto-gp"] = SportType.Other, ["racing"] = SportType.Other,
        ["horse-racing"] = SportType.Other, ["olympics"] = SportType.Other, ["netball"] = SportType.Other,
        ["cycling"] = SportType.Other, ["swimming"] = SportType.Other, ["boxing"] = SportType.Other,
    };

    private static readonly Regex Footy = WordList(["footy"]);
    private static readonly Regex FootballWord = WordList(["football", "footballer", "footballers"]);

    // When codes tie, the more specific signal wins; Football goes last because "footy"/"football" are weak hints.
    private static readonly SportType[] TieOrder =
        [SportType.PremierLeague, SportType.Soccer, SportType.RugbyLeague, SportType.RugbyUnion, SportType.Nfl, SportType.Cricket, SportType.Football];

    /// <param name="states">The outlet's states (from sources.json), used to read "footy" and "football".</param>
    public static Dictionary<SportType, int> Score(string? url, IEnumerable<string>? tags, string? title, string? summary,
        IEnumerable<string>? states = null)
    {
        var scores = Enum.GetValues<SportType>().ToDictionary(s => s, _ => 0);

        // "Footy" and "football" mean different codes in different places.
        var stateSet = states?.ToHashSet() ?? [];
        var rulesState = stateSet.Overlaps(AussieRulesStates);
        var leagueState = !rulesState && stateSet.Overlaps(RugbyLeagueStates);
        if (rulesState)
            scores[SportType.Football] += TitleWeight * (Distinct(Footy, title) + Distinct(FootballWord, title))
                                        + SummaryWeight * (Distinct(Footy, summary) + Distinct(FootballWord, summary));
        else if (leagueState)
            scores[SportType.RugbyLeague] += TitleWeight * Distinct(Footy, title) + SummaryWeight * Distinct(Footy, summary);

        foreach (var tag in tags ?? [])
            foreach (var (sport, words) in Lexicon)
                if (words.IsMatch(tag)) scores[sport] += TagWeight;

        if (Uri.TryCreate(url, UriKind.Absolute, out var uri))
        {
            // Sections after "sport", e.g. /sport/rugby-union/... or /sport/afl/...; the last segment is the slug.
            var segments = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries).SkipLast(1).Take(3);
            foreach (var segment in segments)
                if (Sections.TryGetValue(segment, out var sport)) scores[sport] += UrlWeight;
        }

        foreach (var (sport, words) in Lexicon)
            scores[sport] += TitleWeight * Distinct(words, title) + SummaryWeight * Distinct(words, summary);

        return scores;
    }

    public static SportType Classify(string? url, IEnumerable<string>? tags, string? title, string? summary,
        IEnumerable<string>? states = null)
    {
        var scores = Score(url, tags, title, summary, states);
        var best = TieOrder.MaxBy(s => scores[s]); // first of equal maxima, in TieOrder
        if (scores[best] == 0) return SportType.Other;
        // Another sport's section outweighs keyword hits that are no stronger than it.
        if (scores[SportType.Other] >= scores[best]) return SportType.Other;
        // Premier League is a soccer competition: a soccer story that names an EPL club is a Premier League story.
        if (best == SportType.Soccer && scores[SportType.PremierLeague] > 0) return SportType.PremierLeague;
        return best;
    }

    /// <summary>A story's code is its articles' most common code (ignoring Other); the lead breaks ties.</summary>
    public static SportType ForStory(IEnumerable<SportType> articleSports, SportType lead)
    {
        var counts = articleSports.Where(s => s != SportType.Other).GroupBy(s => s).ToDictionary(g => g.Key, g => g.Count());
        if (counts.Count == 0) return SportType.Other;
        var max = counts.Values.Max();
        return counts.GetValueOrDefault(lead) == max ? lead : counts.First(kv => kv.Value == max).Key;
    }

    private static int Distinct(Regex words, string? text) =>
        string.IsNullOrEmpty(text) ? 0 : words.Matches(text).Select(m => m.Value.ToLowerInvariant()).Distinct().Count();
}
