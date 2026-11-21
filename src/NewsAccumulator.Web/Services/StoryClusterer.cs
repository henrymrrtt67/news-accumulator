namespace NewsAccumulator.Web.Services;

public sealed record ClusterItem(int Id, string Title, string Summary, DateTime PublishedUtc);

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

    /// <summary>Articles further apart than this in time are never merged.</summary>
    public TimeSpan MaxTimeGap { get; init; } = TimeSpan.FromHours(36);
}

/// <summary>
/// Groups articles about the same event across outlets.
///
/// Headlines about the same event are usually paraphrased ("Qantas fined over
/// ghost flights" / "Court hits Qantas with record penalty for ghost flights"),
/// so whole-text similarity measures do poorly. Instead:
///
///  1. Two articles <em>match</em> when they share several distinctive
///     headline terms (names, places, specific nouns) that make up a
///     reasonable share of the shorter headline. Rarity is measured against
///     everything in the window (IDF), so "Qantas" counts for more than
///     "police". Frequent phrases count as one term, so "AFLW preliminary
///     final" alone doesn't make two match previews the same story.
///  2. Matches are merged strongest first, and two groups only merge when
///     most of their members match each other (average linkage).
/// </summary>
public static class StoryClusterer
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

        // Rarity in [0, 1]: idf normalised by the idf of a word seen only once.
        var df = new Dictionary<string, int>();
        foreach (var set in all)
            foreach (var t in set)
                df[t] = df.GetValueOrDefault(t) + 1;
        var maxIdf = Math.Log(1.0 + n);
        double Rarity(string t) => Math.Log(1.0 + (double)n / df[t]) / maxIdf;

        // Word pairs that recur across many headlines are labels, not events.
        var pairDf = new Dictionary<(string, string), int>();
        foreach (var pairs in titlePairs)
            foreach (var p in pairs)
                pairDf[p] = pairDf.GetValueOrDefault(p) + 1;
        var phrases = pairDf.Where(kv => kv.Value >= options.PhraseMinHeadlines).Select(kv => kv.Key).ToHashSet();

        // Candidate pairs share at least one headline word.
        var index = new Dictionary<string, List<int>>();
        for (var k = 0; k < n; k++)
            foreach (var t in title[k])
                (index.TryGetValue(t, out var list) ? list : index[t] = []).Add(k);

        var edges = new List<(int A, int B, double Score)>();
        var seen = new HashSet<(int, int)>();
        foreach (var bucket in index.Values)
        {
            for (var x = 0; x < bucket.Count; x++)
            for (var y = x + 1; y < bucket.Count; y++)
            {
                var (a, b) = (bucket[x], bucket[y]);
                if (!seen.Add((a, b))) continue;
                if ((items[a].PublishedUtc - items[b].PublishedUtc).Duration() > options.MaxTimeGap) continue;
                var score = MatchScore(title[a], title[b], titlePairs[a], titlePairs[b], all[a], all[b], phrases, Rarity, options);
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
        HashSet<(string, string)> phrases, Func<string, double> rarity, ClusterOptions o)
    {
        var shared = titleA.Where(titleB.Contains).ToList();
        if (shared.Count < o.MinSharedTerms) return 0;

        var shorter = Math.Max(1, Math.Min(titleA.Count, titleB.Count));
        if ((double)shared.Count / shorter < o.MinOverlap) return 0;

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

    private static HashSet<(string, string)> Pairs(List<string> seq)
    {
        var set = new HashSet<(string, string)>();
        for (var i = 0; i + 1 < seq.Count; i++)
            if (seq[i] != seq[i + 1]) set.Add(string.CompareOrdinal(seq[i], seq[i + 1]) < 0 ? (seq[i], seq[i + 1]) : (seq[i + 1], seq[i]));
        return set;
    }
}
