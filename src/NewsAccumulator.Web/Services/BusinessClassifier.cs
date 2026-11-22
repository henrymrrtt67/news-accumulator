using System.Text.RegularExpressions;

namespace NewsAccumulator.Web.Services;

/// <summary>Sub-tabs of the Business category. Order here is the order of the tabs.</summary>
public enum BusinessSector { Finance, Tech, Energy, Industry, Health, Media, Retail, Economy, Other }

/// <summary>
/// Sorts business articles into sectors, using the same signals as <see cref="Categoriser"/>: feed tags
/// (ABC "Stock Market"), URL sections (afr.com/markets/…), then company, regulator and industry names in
/// the headline. Business news that fits none of the sectors (property, tourism,
/// hospitality…) is Other.
/// </summary>
public static class BusinessClassifier
{
    private const int TagWeight = 3, UrlWeight = 4, TitleWeight = 2, SummaryWeight = 1;

    public static string DisplayName(BusinessSector s) => s switch
    {
        BusinessSector.Finance => "Banking, Finance & Insurance",
        BusinessSector.Tech => "Tech",
        BusinessSector.Energy => "Energy, Environment & Agriculture",
        BusinessSector.Industry => "Manufacturing, Construction & Logistics",
        BusinessSector.Health => "Healthcare & Pharmaceuticals",
        BusinessSector.Media => "Media, Advertising & Marketing",
        BusinessSector.Retail => "Retail",
        BusinessSector.Economy => "Economy",
        _ => "Other",
    };

    /// <summary>A short name for story labels, where the full tab name is too long.</summary>
    public static string ShortName(BusinessSector s) => s switch
    {
        BusinessSector.Finance => "Finance",
        BusinessSector.Tech => "Tech",
        BusinessSector.Energy => "Energy & Agriculture",
        BusinessSector.Industry => "Industry",
        BusinessSector.Health => "Healthcare",
        BusinessSector.Media => "Media",
        BusinessSector.Retail => "Retail",
        BusinessSector.Economy => "Economy",
        _ => "Other",
    };

    public static string Slug(BusinessSector s) => s switch
    {
        BusinessSector.Finance => "finance",
        BusinessSector.Tech => "tech",
        BusinessSector.Energy => "energy",
        BusinessSector.Industry => "industry",
        BusinessSector.Health => "health",
        BusinessSector.Media => "media",
        BusinessSector.Retail => "retail",
        BusinessSector.Economy => "economy",
        _ => "other",
    };

    private static readonly string[] FinanceWords =
    [
        "bank", "banks", "banking", "banker", "bankers", "big four", "commonwealth bank", "cba", "westpac", "nab", "anz",
        "macquarie", "reserve bank", "rba", "interest rate", "interest rates", "rate cut", "rate cuts", "rate hike",
        "rate rise", "mortgage", "mortgages", "lender", "lenders", "lending", "home loan", "home loans", "credit",
        "insurance", "insurer", "insurers", "superannuation", "super fund", "super funds", "super performance test",
        "asx", "shares", "sharemarket", "share market", "stock market", "stocks", "wall street", "nasdaq", "dow jones",
        "s&p 500", "equity markets", "investor", "investors", "investing", "investment bank", "fund manager",
        "fund managers", "hedge fund", "private equity", "ipo", "float", "listing", "dividend", "dividends", "bitcoin",
        "crypto", "cryptocurrency", "bonds", "bond yields", "aussie dollar", "the dollar", "currency", "currencies",
        "apra", "asic", "fintech", "buy now pay later", "afterpay", "suncorp", "iag", "qbe", "allianz",
        "morgan stanley", "goldman sachs", "jpmorgan", "ubs", "rich list", "wealth", "selloff", "sell-off", "correction",
    ];

    private static readonly string[] TechWords =
    [
        "tech", "technology", "big tech", "ai", "artificial intelligence", "chatgpt", "openai", "anthropic", "nvidia",
        "google", "apple", "microsoft", "meta", "amazon", "data centre", "data centres", "datacentre", "datacentres",
        "cloud", "software", "startup", "startups", "start-up", "start-ups", "cyber", "cybersecurity", "cyberattack",
        "hack", "hacked", "hackers", "semiconductor", "semiconductors", "chip", "chips", "robot", "robots",
        "robotics", "smartphone", "iphone", "telstra", "optus", "tpg", "nbn", "5g", "silicon valley", "video game",
        "gaming", "self-driving", "quantum", "atlassian", "canva", "xero", "wisetech",
    ];

    private static readonly string[] EnergyWords =
    [
        // Energy and resources.
        "energy", "electricity", "power prices", "power bills", "power grid", "power station", "power towers", "grid",
        "renewable", "renewables", "solar", "wind farm", "wind farms", "battery", "batteries", "hydrogen", "gas", "lng",
        "coal", "coal mining", "oil", "fuel", "refinery", "petrol", "transmission", "blackout", "blackouts",
        "electranet", "aemo", "origin energy", "agl", "woodside", "santos", "mining", "miner", "miners", "iron ore",
        "lithium", "bhp", "rio tinto", "fortescue", "critical minerals",
        // Environment.
        "environment", "environmental", "climate", "net zero", "emissions", "carbon", "pollution", "recycling",
        "waste", "incinerator", "epa", "biodiversity", "national park",
        // Agriculture.
        "farm", "farms", "farmer", "farmers", "farming", "agriculture", "agricultural", "crop", "crops", "harvest",
        "grain", "wheat", "livestock", "cattle", "sheep", "wool", "beef", "dairy", "drought", "fishing", "forestry",
        "timber", "sandalwood", "pest control", "feral", "lamb", "beef exports", "meat", "pork", "poultry", "horticulture",
        "wine", "winery", "wineries", "vineyard", "grazier", "graziers", "abattoir", "agribusiness", "fertiliser",
    ];

    private static readonly string[] IndustryWords =
    [
        // Manufacturing.
        "manufacturing", "manufacturer", "manufacturers", "factory", "factories", "steel", "bluescope", "aluminium",
        "smelter", "car maker", "carmaker", "automaker", "byd", "mill", "pulp",
        // Construction.
        "construction", "builder", "builders", "building industry", "construction costs", "cfmeu", "infrastructure",
        "major project", "developer", "developers", "tradies",
        // Logistics.
        "logistics", "freight", "shipping", "port", "ports", "supply chain", "supply chains", "trucking", "truckies",
        "airline", "airlines", "qantas", "virgin australia", "aviation", "australia post", "courier", "couriers",
    ];

    private static readonly string[] HealthWords =
    [
        "healthcare", "health care", "hospital", "hospitals", "pharmaceutical", "pharmaceuticals", "pharma",
        "medicine", "medicines", "weight-loss", "weight loss", "ozempic", "wegovy", "mounjaro", "glp-1",
        "chemist warehouse", "pharmacy", "pharmacies", "pharmacist", "pharmacists", "csl", "cochlear",
        "ramsay health", "sonic healthcare", "biotech", "vaccine", "vaccines", "aged care", "ndis", "medical",
        "private health", "health insurer", "medibank", "bupa", "patients", "sa health", "nsw health", "queensland health",
    ];

    private static readonly string[] MediaWords =
    [
        "media", "news corp", "nine entertainment", "seven west media", "seven media group", "foxtel", "streaming",
        "netflix", "publisher", "publishers", "publishing", "newspaper", "newspapers", "journalism", "journalist",
        "journalists", "walkley", "walkleys", "advertising", "advertisers", "ad spend", "marketing", "marketer",
        "marketers", "brand", "brands", "social media", "tiktok", "youtube", "influencer", "influencers",
        "broadcaster", "broadcasters", "free-to-air", "ratings", "radio",
    ];

    private static readonly string[] RetailWords =
    [
        "retail", "retailer", "retailers", "retailing", "department store", "department stores", "shopper", "shoppers",
        "shopping", "shopping centre", "shopping centres", "store", "stores", "black friday", "boxing day sales",
        "christmas spending", "consumer spending", "household spending", "online shopping", "e-commerce",
        "david jones", "myer", "woolworths", "coles", "aldi", "bunnings", "kmart", "big w", "jb hi-fi",
        "harvey norman", "the good guys", "officeworks", "wesfarmers", "general pants", "temu", "shein", "accc",
        "supermarket", "supermarkets", "grocery", "groceries", "fashion", "apparel",
    ];

    private static readonly string[] EconomyWords =
    [
        "economy", "economic", "economics", "economist", "economists", "recession", "inflation", "cpi", "gdp",
        "unemployment", "jobless", "jobs data", "jobs figures", "job losses", "job cuts", "lay-offs", "layoffs",
        "jobs carnage", "wages", "wage growth", "cost of living", "cost-of-living", "productivity", "treasurer",
        "chalmers", "federal budget", "budget deficit", "budget surplus", "tax", "taxes", "tariff", "tariffs",
        "trade deal", "trade war", "consumer confidence", "business confidence", "abs", "bureau of statistics",
        "migration", "immigration", "housing affordability", "incomes",
    ];

    private static Regex WordList(IEnumerable<string> words) => new(
        @"(?<![\p{L}\p{N}])(?:" + string.Join('|', words.OrderByDescending(w => w.Length).Select(Regex.Escape)) + @")(?![\p{L}\p{N}])",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    // Ties go to the first in this order.
    private static readonly (BusinessSector Sector, Regex Words)[] Lexicon =
    [
        (BusinessSector.Finance, WordList(FinanceWords)),
        (BusinessSector.Tech, WordList(TechWords)),
        (BusinessSector.Energy, WordList(EnergyWords)),
        (BusinessSector.Health, WordList(HealthWords)),
        (BusinessSector.Industry, WordList(IndustryWords)),
        (BusinessSector.Media, WordList(MediaWords)),
        (BusinessSector.Retail, WordList(RetailWords)),
        (BusinessSector.Economy, WordList(EconomyWords)),
    ];

    // URL sections → sector (AFR's /markets/, /wealth/, /technology/, /companies/<industry>/ …).
    private static readonly Dictionary<string, BusinessSector> Sections = new(StringComparer.OrdinalIgnoreCase)
    {
        ["markets"] = BusinessSector.Finance, ["equity-markets"] = BusinessSector.Finance, ["wealth"] = BusinessSector.Finance,
        ["banking-and-finance"] = BusinessSector.Finance, ["financial-services"] = BusinessSector.Finance,
        ["insurance"] = BusinessSector.Finance, ["superannuation"] = BusinessSector.Finance, ["currencies"] = BusinessSector.Finance,
        ["investing"] = BusinessSector.Finance, ["personal-finance"] = BusinessSector.Finance, ["money"] = BusinessSector.Finance,
        ["technology"] = BusinessSector.Tech, ["tech"] = BusinessSector.Tech, ["telecommunications"] = BusinessSector.Tech,
        ["energy"] = BusinessSector.Energy, ["mining"] = BusinessSector.Energy, ["agriculture"] = BusinessSector.Energy,
        ["environment"] = BusinessSector.Energy, ["climate"] = BusinessSector.Energy, ["resources"] = BusinessSector.Energy,
        ["manufacturing"] = BusinessSector.Industry, ["infrastructure"] = BusinessSector.Industry,
        ["construction"] = BusinessSector.Industry, ["transport"] = BusinessSector.Industry, ["logistics"] = BusinessSector.Industry,
        ["aviation"] = BusinessSector.Industry,
        ["healthcare"] = BusinessSector.Health, ["health"] = BusinessSector.Health,
        ["pharmaceuticals"] = BusinessSector.Health,
        ["media-and-marketing"] = BusinessSector.Media, ["media"] = BusinessSector.Media, ["marketing"] = BusinessSector.Media,
        ["retail"] = BusinessSector.Retail, ["economy"] = BusinessSector.Economy, ["consumer"] = BusinessSector.Retail,
        // Business sections that aren't one of the sectors: evidence for Other.
        ["property"] = BusinessSector.Other, ["tourism"] = BusinessSector.Other,
    };

    public static Dictionary<BusinessSector, int> Score(string? url, IEnumerable<string>? tags, string? title, string? summary)
    {
        var scores = Enum.GetValues<BusinessSector>().ToDictionary(s => s, _ => 0);

        foreach (var tag in tags ?? [])
            foreach (var (sector, words) in Lexicon)
                if (words.IsMatch(tag)) scores[sector] += TagWeight;

        if (Uri.TryCreate(url, UriKind.Absolute, out var uri))
            foreach (var segment in uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries).SkipLast(1).Take(3))
                if (Sections.TryGetValue(segment, out var sector)) scores[sector] += UrlWeight;

        foreach (var (sector, words) in Lexicon)
            scores[sector] += TitleWeight * Distinct(words, title) + SummaryWeight * Distinct(words, summary);

        return scores;
    }

    public static BusinessSector Classify(string? url, IEnumerable<string>? tags, string? title, string? summary)
    {
        var scores = Score(url, tags, title, summary);
        var best = Lexicon.Select(l => l.Sector).MaxBy(s => scores[s]);
        // No signal, or a property/tourism section at least as strong as any sector signal → Other.
        return scores[best] == 0 || scores[BusinessSector.Other] >= scores[best] ? BusinessSector.Other : best;
    }

    /// <summary>A story's sector is its articles' most common sector (ignoring Other); the lead breaks ties.</summary>
    public static BusinessSector ForStory(IEnumerable<BusinessSector> articleSectors, BusinessSector lead)
    {
        var counts = articleSectors.Where(s => s != BusinessSector.Other).GroupBy(s => s).ToDictionary(g => g.Key, g => g.Count());
        if (counts.Count == 0) return BusinessSector.Other;
        var max = counts.Values.Max();
        return counts.GetValueOrDefault(lead) == max ? lead : counts.First(kv => kv.Value == max).Key;
    }

    private static int Distinct(Regex words, string? text) =>
        string.IsNullOrEmpty(text) ? 0 : words.Matches(text).Select(m => m.Value.ToLowerInvariant()).Distinct().Count();
}
