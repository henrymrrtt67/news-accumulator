using System.Text.RegularExpressions;

namespace NewsAccumulator.Web.Services;

public enum Category { Local, World, Business, Sport }

/// <summary>
/// Puts an article into one of four sections, using the signals publishers give us,
/// strongest first:
/// <list type="number">
/// <item>feed tags (SMH "Sport / Cricket", SBS "World", ABC "Stock Market"),</item>
/// <item>the section in the URL (7news.com.au/sport/..., perthnow.com.au/news/world/...),</item>
/// <item>the outlet itself (AFR and ABC Business lean Business),</item>
/// <item>keywords in the headline and summary.</item>
/// </list>
/// Anything without a signal is Local News: this is an Australian aggregator, so
/// Australian stories are the default.
/// </summary>
public static partial class Categoriser
{
    private const int TagWeight = 3, UrlWeight = 4, SourceWeight = 2, TitleWeight = 2, SummaryWeight = 1;

    // Checked in this order when scores tie: a specific section beats the Local default.
    private static readonly Category[] TieOrder = [Category.Sport, Category.Business, Category.World, Category.Local];

    public static string DisplayName(Category c) => c switch
    {
        Category.Local => "Local News",
        Category.World => "World News",
        Category.Business => "Business",
        Category.Sport => "Sport",
        _ => c.ToString(),
    };

    public static string Slug(Category c) => c.ToString().ToLowerInvariant();

    public static Category? FromSlug(string? slug) =>
        Enum.TryParse<Category>(slug, ignoreCase: true, out var c) && Enum.IsDefined(c) ? c : null;

    // ---- Keywords (matched as whole words, case-insensitive) ----

    private static readonly string[] SportWords =
    [
        "sport", "sports", "afl", "aflw", "nrl", "nrlw", "footy", "cricket", "ashes", "wicket", "innings", "bbl", "wbbl",
        // State and local competitions (so local footy and cricket reach the Sport tab).
        "wafl", "sanfl", "vfl", "vflw", "ntfa", "ntfl", "tsl", "talent league", "football netball league", "ovens and murray",
        "best and fairest", "peter mcdonald premiership", "cricketer", "cricketers", "t20", "twenty20",
        "big bash", "sheffield shield", "rugby", "rugby league", "rugby union", "wallabies", "wallaroos", "matildas",
        "socceroos", "a-league", "soccer", "football", "fifa", "world cup", "premier league", "tennis", "golf", "netball",
        "basketball", "nbl", "nba", "nfl", "olympic", "olympics", "olympian", "paralympic", "paralympics",
        "commonwealth games", "grand final", "premiership", "motorsport", "motogp", "supercars", "formula one", "f1",
        "grand prix", "horse racing", "melbourne cup", "racing", "cycling", "boxing", "ufc", "surfing", "athletics",
        "swimming", "coach", "captain", "striker", "fremantle dockers", "west coast eagles", "state of origin",
    ];

    private static readonly string[] BusinessWords =
    [
        "business", "economy", "economic", "economics", "economist", "markets", "asx", "shares", "stocks",
        "stock market", "equity markets", "investors", "investor", "investing", "wealth", "interest rate",
        "interest rates", "rate cut", "rate hike", "rba", "reserve bank", "inflation", "cpi", "gdp", "recession",
        "unemployment", "jobless", "companies", "corporate", "ceo", "profit", "profits", "earnings", "revenue",
        "dividend", "merger", "takeover", "acquisition", "ipo", "start-up", "startup", "superannuation", "super fund",
        "banking", "banks", "mortgage", "mortgages", "house prices", "property market", "tariff", "tariffs", "trade deal",
        "retailer", "retailers", "accc", "asic", "crypto", "bitcoin", "iron ore", "oil price", "commodities", "currencies",
        "aussie dollar", "finance", "financial", "fintech", "chanticleer", "wall street", "stock exchange", "layoffs", "lay-offs",
    ];

    private static readonly string[] WorldWords =
    [
        "world", "world politics", "international", "global", "overseas", "foreign", "war", "conflict", "trump",
        "white house", "washington", "us president", "united states", "america", "north america", "canada", "mexico",
        "china", "chinese", "beijing", "xi jinping", "taiwan", "hong kong", "japan", "korea", "north korea",
        "south korea", "india", "pakistan", "indonesia", "jakarta", "bali", "philippines", "vietnam", "thailand",
        "malaysia", "singapore", "myanmar", "asia", "pacific", "papua new guinea", "png", "fiji", "solomon islands",
        "new zealand", "europe", "european", "eu", "uk", "britain", "british", "london", "france", "paris", "germany",
        "italy", "spain", "ukraine", "russia", "russian", "putin", "kremlin", "nato", "united nations", "middle east",
        "israel", "gaza", "hamas", "hezbollah", "lebanon", "iran", "syria", "iraq", "yemen", "saudi", "egypt", "africa",
        "sudan", "venezuela", "brazil", "argentina", "peru", "chile", "colombia", "cuba", "haiti", "pope", "vatican",
        "turkey", "greece", "poland", "nigeria", "kenya", "ethiopia", "afghanistan", "bangladesh", "sri lanka", "nepal",
        "cambodia", "rohingya", "israeli", "iranian", "ukrainian", "palestinian", "idf", "kyiv", "moscow", "tokyo",
        "delhi", "fbi", "pentagon", "texas", "california", "florida", "new york", "los angeles", "chicago",
    ];

    // Only used for tags and URL sections: in a headline, a place name doesn't make a story local
    // (an AFL club or an overseas Australian), but a "National / Victoria" tag does.
    private static readonly string[] LocalWords =
    [
        "national", "australia", "australian", "australia news", "australian politics", "federal", "nsw",
        "new south wales", "victoria", "victorian", "queensland", "qld", "wa", "western australia",
        "south australia", "tasmania", "act", "canberra", "northern territory", "nt", "sydney", "melbourne",
        "brisbane", "perth", "adelaide", "hobart", "darwin", "regional", "kalgoorlie miner", "state politics",
        "local", "community news", "indigenous",
    ];

    private static Regex WordList(IEnumerable<string> words) => new(
        @"(?<![\p{L}\p{N}])(?:" + string.Join('|', words.OrderByDescending(w => w.Length).Select(Regex.Escape)) + @")(?![\p{L}\p{N}])",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly (Category Category, Regex Words, bool InText)[] Lexicon =
    [
        (Category.Sport, WordList(SportWords), true),
        (Category.Business, WordList(BusinessWords), true),
        (Category.World, WordList(WorldWords), true),
        (Category.Local, WordList(LocalWords), false),
    ];

    // Whole-outlet leanings, from sources.json ids.
    private static readonly Dictionary<string, Category> SourceLeaning = new(StringComparer.OrdinalIgnoreCase)
    {
        ["afr"] = Category.Business,
        ["abc-business"] = Category.Business,
    };

    [GeneratedRegex(@"[-_]")] private static partial Regex Separators();

    /// <summary>Scores every category for one article. Exposed for tests and debugging.</summary>
    public static Dictionary<Category, int> Score(string? sourceId, string? url, IEnumerable<string>? tags, string? title, string? summary)
    {
        var scores = Enum.GetValues<Category>().ToDictionary(c => c, _ => 0);

        // 1. Feed tags. Each tag votes at most once per category ("Sport / Cricket" is one Sport vote).
        foreach (var tag in tags ?? [])
            foreach (var (category, words, _) in Lexicon)
                if (words.IsMatch(tag)) scores[category] += TagWeight;

        // 2. URL sections: the first two path segments, e.g. /sport/afl/... or /news/world/...
        if (Uri.TryCreate(url, UriKind.Absolute, out var uri))
        {
            var sections = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries)
                .SkipLast(1) // the last segment is the article slug
                .Take(2)
                .Select(s => Separators().Replace(s, " "));
            foreach (var section in sections)
                foreach (var (category, words, _) in Lexicon)
                    if (words.Match(section) is { Success: true } m && m.Length == section.Length)
                        scores[category] += UrlWeight;
        }

        // 3. Outlet leaning.
        if (sourceId is not null && SourceLeaning.TryGetValue(sourceId, out var leaning))
            scores[leaning] += SourceWeight;

        // 4. Headline and summary keywords: one point per distinct keyword.
        foreach (var (category, words, inText) in Lexicon)
        {
            if (!inText) continue;
            scores[category] += TitleWeight * DistinctMatches(words, title) + SummaryWeight * DistinctMatches(words, summary);
        }

        return scores;
    }

    public static Category Classify(string? sourceId, string? url, IEnumerable<string>? tags, string? title, string? summary)
    {
        var scores = Score(sourceId, url, tags, title, summary);
        var best = TieOrder.MaxBy(c => scores[c]); // MaxBy keeps the first of equal maxima
        return scores[best] > 0 ? best : Category.Local;
    }

    /// <summary>A story's category is its articles' majority; the lead article breaks ties.</summary>
    public static Category ForStory(IEnumerable<Category> articleCategories, Category lead)
    {
        var counts = articleCategories.GroupBy(c => c).ToDictionary(g => g.Key, g => g.Count());
        var max = counts.Values.DefaultIfEmpty(0).Max();
        return counts.GetValueOrDefault(lead) == max ? lead : counts.First(kv => kv.Value == max).Key;
    }

    private static int DistinctMatches(Regex words, string? text) =>
        string.IsNullOrEmpty(text)
            ? 0
            : words.Matches(text).Select(m => m.Value.ToLowerInvariant()).Distinct().Count();

    // ---- Storage of feed tags on Article.FeedTags ----

    public const char TagSeparator = '|';
    public const int MaxStoredTagsLength = 500;

    public static string JoinTags(IEnumerable<string> tags)
    {
        var joined = string.Join(TagSeparator, tags
            .Select(t => t.Replace(TagSeparator, '/').Trim())
            .Where(t => t.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase));
        if (joined.Length <= MaxStoredTagsLength) return joined;
        var cut = joined.LastIndexOf(TagSeparator, MaxStoredTagsLength);
        return cut > 0 ? joined[..cut] : joined[..MaxStoredTagsLength];
    }

    public static string[] SplitTags(string? stored) =>
        string.IsNullOrEmpty(stored) ? [] : stored.Split(TagSeparator, StringSplitOptions.RemoveEmptyEntries);
}
