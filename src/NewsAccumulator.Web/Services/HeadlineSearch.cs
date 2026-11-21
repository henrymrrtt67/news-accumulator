using System.Globalization;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace NewsAccumulator.Web.Services;

/// <summary>
/// Headline search. A query is split into terms; "quoted phrases" stay together.
/// A headline matches when every term starts a word in it, ignoring case,
/// accents and curly quotes: "rate" finds "rates" and "Rate", not "pirate".
/// </summary>
public sealed partial class HeadlineSearch
{
    public const int MaxQueryLength = 100;
    private const int MaxTerms = 8;

    private readonly Regex[] _terms;

    private HeadlineSearch(Regex[] terms) => _terms = terms;

    /// <summary>The cleaned-up query, as shown back to the user.</summary>
    public string Query { get; private init; } = "";

    [GeneratedRegex("\"([^\"]+)\"|(\\S+)")] private static partial Regex TermPattern();
    [GeneratedRegex(@"\s+")] private static partial Regex Whitespace();

    /// <summary>Null when the query has no searchable terms.</summary>
    public static HeadlineSearch? Parse(string? query)
    {
        if (string.IsNullOrWhiteSpace(query)) return null;
        var original = query.Trim();
        if (original.Length > MaxQueryLength) original = original[..MaxQueryLength];
        var q = Fold(original);

        var terms = TermPattern().Matches(q)
            .Select(m => (m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value).Trim())
            // Punctuation at the edges ("budget," or "(AFL)") isn't part of the word.
            .Select(t => Whitespace().Replace(t, " ").Trim('.', ',', ';', ':', '!', '?', '(', ')', '[', ']', '\'', '"'))
            .Where(t => t.Any(char.IsLetterOrDigit))
            .Distinct()
            .Take(MaxTerms)
            .ToList();
        if (terms.Count == 0) return null;

        // Word start = not preceded by a letter or digit. Whitespace inside a phrase matches any whitespace.
        var regexes = terms
            .Select(t => new Regex(@"(?<![\p{L}\p{N}])" + Regex.Escape(t).Replace(@"\ ", @"\s+"),
                RegexOptions.CultureInvariant)) // terms are escaped, so no backtracking risk
            .ToArray();
        return new HeadlineSearch(regexes) { Query = original };
    }

    public bool Matches(string? headline)
    {
        if (string.IsNullOrEmpty(headline)) return false;
        var text = Fold(headline);
        return _terms.All(t => t.IsMatch(text));
    }

    /// <summary>
    /// HTML-encodes the headline and wraps matched terms in &lt;mark&gt;.
    /// Folding keeps character positions (one char in, one char out), so match
    /// offsets in the folded text apply to the original.
    /// </summary>
    public string Highlight(string headline)
    {
        var folded = Fold(headline);
        var marked = new bool[headline.Length];
        foreach (var t in _terms)
            foreach (Match m in t.Matches(folded))
                for (var i = m.Index; i < m.Index + m.Length; i++) marked[i] = true;

        var sb = new StringBuilder();
        for (var i = 0; i < headline.Length;)
        {
            var on = marked[i];
            var j = i;
            while (j < headline.Length && marked[j] == on) j++;
            var part = WebUtility.HtmlEncode(headline[i..j]);
            sb.Append(on ? $"<mark>{part}</mark>" : part);
            i = j;
        }
        return sb.ToString();
    }

    /// <summary>Lower-case, strip accents, straighten quotes. Always returns a string of the same length.</summary>
    internal static string Fold(string text)
    {
        var chars = new char[text.Length];
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            chars[i] = c switch
            {
                '‘' or '’' or 'ʼ' => '\'',
                '“' or '”' => '"',
                '–' or '—' => '-',
                _ => char.ToLowerInvariant(StripAccent(c)),
            };
        }
        return new string(chars);
    }

    private static char StripAccent(char c)
    {
        if (c < 128) return c;
        var d = c.ToString().Normalize(NormalizationForm.FormD);
        return d.Length > 0 && CharUnicodeInfo.GetUnicodeCategory(d[0]) != UnicodeCategory.NonSpacingMark ? d[0] : c;
    }
}
