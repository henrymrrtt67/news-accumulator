using System.Text.RegularExpressions;

namespace NewsAccumulator.Web.Services;

/// <param name="Place">The area the outlet serves (its Location), for local outlets. Its words are in most of the
/// outlet's headlines, so two outlets serving the same town sharing them says nothing about the event.</param>
public sealed record ClusterItem(int Id, string Title, string Summary, DateTime PublishedUtc, string? Place = null);

public sealed class ClusterOptions
{
    /// <summary>Articles must share at least this many distinct headline terms.</summary>
    public int MinSharedTerms { get; init; } = 2;

    /// <summary>
    /// Minimum combined rarity of the shared terms. Each term scores 0–1 by how
    /// rare it is in the current window (1 = appears in one article only), so
    /// 1.2 means roughly "two fairly distinctive terms", e.g. a name and a place.
    /// </summary>
    public double MinSharedRarity { get; init; } = 1.2;

    /// <summary>Shared headline words as a fraction of the shorter headline's words.</summary>
    public double MinOverlap { get; init; } = 0.34;

    /// <summary>How much shared snippet words add to the rarity score, relative to headline words.</summary>
    public double SummaryWeight { get; init; } = 0.35;

    /// <summary>
    /// A word pair appearing in at least this many headlines is a recurring
    /// label ("Black Friday", "AFLW preliminary final") and counts as one term.
    /// </summary>
    public int PhraseMinHeadlines { get; init; } = 4;

    /// <summary>
    /// Two groups only merge if at least this fraction of their cross pairs
    /// match directly. Stops A~B~C chains joining unrelated A and C.
    /// </summary>
    public double MinGroupLinkage { get; init; } = 0.5;

    /// <summary>
    /// Identical headlines with at least this many content words are syndicated copies of one story.
    /// Shorter ones ("Live updates", "Letters to the editor") can be unrelated pieces with the same label.
    /// </summary>
    public int MinWordsForCopies { get; init; } = 3;

    /// <summary>Articles further apart than this in time are never merged.</summary>
    public TimeSpan MaxTimeGap { get; init; } = TimeSpan.FromHours(36);

    /// <summary>
    /// Headlines sharing fewer terms than this must share at least one name (a person, place, team or organisation).
    /// Two uncommon everyday words aren't enough: "Woman suffers serious eye injury in assault" and "Socceroos star
    /// suffers ACL injury" share "suffers" and "injury" but nothing that says they're the same event.
    /// </summary>
    public int MinTermsWithoutName { get; init; } = 3;

    /// <summary>
    /// A thin match (fewer than <see cref="MinTermsWithoutName"/> shared terms) must also make up this share of the
    /// longer headline. "Adding China to a trip of a lifetime" and a 15-word headline about the Terracotta Warriors
    /// share "China" and "lifetime": half of the short one, but too little of the long one to be the same story.
    /// </summary>
    public double MinThinOverlapOfLonger { get; init; } = 0.25;
}

/// <summary>
/// Groups articles about the same event across outlets.
///
/// Headlines about the same event are usually paraphrased ("Qantas fined over
/// ghost flights" / "Court hits Qantas with record penalty for ghost flights"),
/// so whole-text similarity measures do poorly. Instead:
///
///  0. Syndicated copies (the same headline in several papers of one network, e.g. ACM's regional
///     mastheads or Nine's four metros) always belong together. Each distinct headline is counted once
///     when measuring rarity, so heavy syndication doesn't make a story's own words look common.
///  1. Two articles <em>match</em> when they share several distinctive
///     headline terms (names, places, specific nouns) that make up a
///     reasonable share of the shorter headline. Rarity is measured against
///     everything in the window (IDF), so "Qantas" counts for more than
///     "police". Frequent phrases count as one term, so "AFLW preliminary
///     final" alone doesn't make two match previews the same story.
///  2. Matches are merged strongest first, and two groups only merge when
///     most of their members match each other (average linkage).
/// </summary>
public static partial class StoryClusterer
{
    public static IReadOnlyList<IReadOnlyList<int>> Cluster(IReadOnlyList<ClusterItem> items, ClusterOptions? options = null)
    {
        options ??= new ClusterOptions();
        var n = items.Count;
        if (n == 0) return [];

        var titleSeq = items.Select(i => TextTools.Tokenise(i.Title).ToList()).ToArray();
        var title = titleSeq.Select(s => s.ToHashSet()).ToArray();
        var titlePairs = titleSeq.Select(Pairs).ToArray();
        var all = items.Select((i, k) =>
        {
            var set = TextTools.Tokenise(i.Summary).ToHashSet();
            set.UnionWith(title[k]);
            return set;
        }).ToArray();

        // Syndicated copies share an identical headline. Rarity and phrases are counted over distinct
        // headlines, so a story syndicated to 40 papers doesn't make its own words look common.
        var headlineKey = titleSeq.Select(s => string.Join(' ', s)).ToArray();
        var firstWithHeadline = new Dictionary<string, int>();
        for (var k = 0; k < n; k++) firstWithHeadline.TryAdd(headlineKey[k], k);
        var distinct = firstWithHeadline.Values.ToList();
        var m = distinct.Count;

        // Rarity in [0, 1]: idf normalised by the idf of a word seen only once.
        var df = new Dictionary<string, int>();
        foreach (var k in distinct)
            foreach (var t in all[k])
                df[t] = df.GetValueOrDefault(t) + 1;
        // Words only in duplicate copies' summaries (not the first copy's) still need an entry.
        foreach (var set in all)
            foreach (var t in set)
                df.TryAdd(t, 1);
        var maxIdf = Math.Log(1.0 + m);
        double Rarity(string t) => Math.Log(1.0 + (double)m / df[t]) / maxIdf;

        // Word pairs that recur across many headlines are labels, not events.
        var pairDf = new Dictionary<(string, string), int>();
        foreach (var k in distinct)
            foreach (var p in titlePairs[k])
                pairDf[p] = pairDf.GetValueOrDefault(p) + 1;
        var phrases = pairDf.Where(kv => kv.Value >= options.PhraseMinHeadlines).Select(kv => kv.Key).ToHashSet();
        var nameLike = NameLikeWords(distinct.Select(k => items[k].Title));
        var place = items.Select(i => TextTools.Tokenise(i.Place).ToHashSet()).ToArray();
        var dates = items.Select(i => HeadlineDates(i.Title)).ToArray();

        // Candidate pairs share at least one headline word.
        var index = new Dictionary<string, List<int>>();
        for (var k = 0; k < n; k++)
            foreach (var t in title[k])
                (index.TryGetValue(t, out var list) ? list : index[t] = []).Add(k);

        var edges = new List<(int A, int B, double Score)>();
        var seen = new HashSet<(int, int)>();

        // Syndicated copies: identical headlines of a few words or more, close in time, are one story.
        // They're linked first with a score above any ordinary match, so copies merge before anything else.
        const double CopyScore = 1000;
        foreach (var copies in Enumerable.Range(0, n)
                     .Where(k => titleSeq[k].Count >= options.MinWordsForCopies)
                     .GroupBy(k => headlineKey[k])
                     .Where(g => g.Count() > 1))
        {
            var list = copies.ToList();
            for (var x = 0; x < list.Count; x++)
            for (var y = x + 1; y < list.Count; y++)
            {
                var (a, b) = (Math.Min(list[x], list[y]), Math.Max(list[x], list[y]));
                if ((items[a].PublishedUtc - items[b].PublishedUtc).Duration() > options.MaxTimeGap) continue;
                seen.Add((a, b));
                edges.Add((a, b, CopyScore));
            }
        }

        foreach (var bucket in index.Values)
        {
            for (var x = 0; x < bucket.Count; x++)
            for (var y = x + 1; y < bucket.Count; y++)
            {
                var (a, b) = (bucket[x], bucket[y]);
                if (!seen.Add((a, b))) continue;
                if ((items[a].PublishedUtc - items[b].PublishedUtc).Duration() > options.MaxTimeGap) continue;
                // Dated editions of a regular piece ("Sudoku (25/11/2026)", "Sudoku (26/11/2026)") are different pieces.
                if (dates[a].Count > 0 && dates[b].Count > 0 && !dates[a].Overlaps(dates[b])) continue;
                // A town both outlets serve is in most of their headlines; a place named by an outlet elsewhere still counts.
                bool Weak(string t) => GenericWords.Contains(t) || (place[a].Contains(t) && place[b].Contains(t));
                var score = MatchScore(title[a], title[b], titlePairs[a], titlePairs[b], all[a], all[b], phrases, nameLike, Weak, Rarity, options);
                if (score > 0) edges.Add((a, b, score));
            }
        }

        return Merge(n, edges, options.MinGroupLinkage)
            .Select(g => (IReadOnlyList<int>)g.Select(k => items[k].Id).ToList())
            .ToList();
    }

    /// <summary>Rarity score if the two articles match, otherwise 0.</summary>
    private static double MatchScore(
        HashSet<string> titleA, HashSet<string> titleB,
        HashSet<(string, string)> pairsA, HashSet<(string, string)> pairsB,
        HashSet<string> allA, HashSet<string> allB,
        HashSet<(string, string)> phrases, Func<string, bool> nameLike, Func<string, bool> weak, Func<string, double> rarity, ClusterOptions o)
    {
        var shared = titleA.Where(titleB.Contains).ToList();
        // Only words that could single out an event count towards the minimums: not words for the kind of thing
        // that happened ("found guilty", "granted bail") or the outlet's own town. They still add to the score.
        var telling = shared.Where(t => !weak(t)).ToList();
        if (telling.Count < o.MinSharedTerms) return 0;
        // A thin match (two terms) needs a name in common, not just two uncommon everyday words.
        if (telling.Count < o.MinTermsWithoutName && !telling.Any(nameLike)) return 0;

        var shorter = Math.Max(1, Math.Min(titleA.Count, titleB.Count));
        if ((double)shared.Count / shorter < o.MinOverlap) return 0;
        var longer = Math.Max(1, Math.Max(titleA.Count, titleB.Count));
        if (telling.Count < o.MinTermsWithoutName && (double)telling.Count / longer < o.MinThinOverlapOfLonger) return 0;

        // Collapse shared words joined by a frequent phrase into one term,
        // scored by its rarest word.
        var term = shared.ToDictionary(t => t, t => t);
        string Root(string t) { while (term[t] != t) t = term[t]; return t; }
        foreach (var p in pairsA)
            if (pairsB.Contains(p) && phrases.Contains(p) && term.ContainsKey(p.Item1) && term.ContainsKey(p.Item2))
                term[Root(p.Item1)] = Root(p.Item2);
        var terms = shared.GroupBy(Root).Select(g => g.Max(rarity)).ToList();
        if (terms.Count < o.MinSharedTerms) return 0;

        var score = terms.Sum();
        score += allA.Where(t => allB.Contains(t) && !term.ContainsKey(t)).Sum(rarity) * o.SummaryWeight;
        return score >= o.MinSharedRarity ? score : 0;
    }

    /// <summary>Average-linkage merge: strongest matches first, groups join only if well connected.</summary>
    private static List<List<int>> Merge(int n, List<(int A, int B, double Score)> edges, double minLinkage)
    {
        var linked = edges.Select(e => (Math.Min(e.A, e.B), Math.Max(e.A, e.B))).ToHashSet();
        var group = Enumerable.Range(0, n).ToArray();
        var members = Enumerable.Range(0, n).Select(i => new List<int> { i }).ToArray();

        foreach (var (a, b, _) in edges.OrderByDescending(e => e.Score))
        {
            var (ga, gb) = (group[a], group[b]);
            if (ga == gb) continue;

            var links = 0;
            foreach (var x in members[ga])
                foreach (var y in members[gb])
                    if (linked.Contains((Math.Min(x, y), Math.Max(x, y)))) links++;
            if (links < minLinkage * members[ga].Count * members[gb].Count) continue;

            // Merge the smaller group into the larger.
            if (members[ga].Count < members[gb].Count) (ga, gb) = (gb, ga);
            foreach (var m in members[gb]) group[m] = ga;
            members[ga].AddRange(members[gb]);
            members[gb].Clear();
        }

        return members.Where(m => m.Count > 0).ToList();
    }

    /// <summary>
    /// Which words behave like names in this window's headlines. A word is name-like unless sentence-case headlines
    /// mostly write it in lower case mid-headline: "Socceroos" and "Canberra" are name-like, "injury" and "suffers"
    /// aren't. Headlines in Title Case or all lower case say nothing about capitals and are skipped, and a word only
    /// ever seen first in a headline (or only in skipped ones) gets the benefit of the doubt.
    /// </summary>
    public static Func<string, bool> NameLikeWords(IEnumerable<string> headlines)
    {
        var capitalised = new Dictionary<string, int>();
        var lower = new Dictionary<string, int>();
        foreach (var headline in headlines)
        {
            var words = TextTools.TokeniseWithCase(headline).ToList();
            var inner = words.Where(w => !w.First).ToList();
            if (inner.Count == 0 || !headline.Any(char.IsUpper)) continue;                 // all lower case
            if (inner.Count >= 3 && inner.Count(w => w.Capitalised) > 0.6 * inner.Count) continue; // Title Case
            foreach (var w in inner)
            {
                var counts = w.Capitalised ? capitalised : lower;
                counts[w.Token] = counts.GetValueOrDefault(w.Token) + 1;
            }
        }
        return t => lower.GetValueOrDefault(t) <= capitalised.GetValueOrDefault(t);
    }

    /// <summary>
    /// Words that say what kind of thing happened, or are common in local headlines, but not which event: two bail
    /// hearings, two school celebrations or two councils "hitting a major milestone" share them. Shared, they add to
    /// the score but don't count towards the terms a match needs. Written as in headlines; stored as the tokeniser
    /// produces them ("Christmas" → "christma", "businesses" → "businesse").
    /// </summary>
    public static readonly IReadOnlySet<string> GenericWords = TextTools.Tokenise(string.Join(' ',
        // Courts and crime
        "accused alleged allegedly arrest arrested bail court granted guilty murder police people men women",
        // Milestones, events, community notices
        "hits major big milestone celebrates celebration community local event annual program help joins welcome",
        "appeal business businesses things guide plan calls urges warns opens returns wins free christmas festive cheer spreads",
        // Places and institutions in general
        "high home away city regional state australia australian car",
        // Elections and sport
        "election vote voters ahead game potential",
        // Numbers and deals
        "three four five six ten deals sale currently")).ToHashSet(StringComparer.Ordinal);

    // Slashes only: "5.4 per cent" is a figure, not 5 April.
    [GeneratedRegex(@"\b(\d{1,2})/(\d{1,2})(?:/(\d{2,4}))?\b")] private static partial Regex DatePattern();

    /// <summary>Day/month dates written in a headline ("25/11/2026" → "25/11"), for telling dated editions apart.</summary>
    internal static HashSet<string> HeadlineDates(string headline) =>
        DatePattern().Matches(headline).Select(m => $"{int.Parse(m.Groups[1].Value)}/{int.Parse(m.Groups[2].Value)}").ToHashSet();

    private static HashSet<(string, string)> Pairs(List<string> seq)
    {
        var set = new HashSet<(string, string)>();
        for (var i = 0; i + 1 < seq.Count; i++)
            if (seq[i] != seq[i + 1]) set.Add(string.CompareOrdinal(seq[i], seq[i + 1]) < 0 ? (seq[i], seq[i + 1]) : (seq[i + 1], seq[i]));
        return set;
    }
}
