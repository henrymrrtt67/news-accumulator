using System.Globalization;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace NewsAccumulator.Web.Services;

/// <summary>Small, pure text helpers used by the feed parser and clusterer.</summary>
public static partial class TextTools
{
    [GeneratedRegex("<[^>]*>")] private static partial Regex Tags();
    [GeneratedRegex(@"\s+")] private static partial Regex Whitespace();

    /// <summary>Removes HTML tags, decodes entities and collapses whitespace.</summary>
    public static string ToPlainText(string? html)
    {
        if (string.IsNullOrWhiteSpace(html)) return "";
        // Decode first so escaped markup (&lt;p&gt;) is also stripped, then decode again
        // for entities that were inside the markup.
        var text = WebUtility.HtmlDecode(html);
        text = Tags().Replace(text, " ");
        text = WebUtility.HtmlDecode(text);
        return Whitespace().Replace(text, " ").Trim();
    }

    /// <summary>Truncates at a word boundary and adds an ellipsis.</summary>
    public static string Truncate(string text, int maxLength)
    {
        if (text.Length <= maxLength) return text;
        var cut = text.LastIndexOf(' ', maxLength - 1);
        if (cut < maxLength / 2) cut = maxLength - 1;
        return text[..cut].TrimEnd(',', ';', ':', '-', ' ') + "…";
    }

    private static readonly string[] TrackingPrefixes = ["utm_", "fbclid", "gclid", "cid", "ref", "rss", "sr_share"];

    /// <summary>
    /// Canonicalises an article URL so the same story from two feeds of the
    /// same outlet is stored once: drops the fragment and tracking parameters.
    /// Returns null if the URL is not absolute http(s).
    /// </summary>
    public static string? NormaliseUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return null;
        if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri)) return null;
        if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) return null;

        var kept = uri.Query.TrimStart('?')
            .Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Where(p => !TrackingPrefixes.Any(t => p.StartsWith(t, StringComparison.OrdinalIgnoreCase)))
            .ToArray();

        var builder = new UriBuilder(uri)
        {
            Scheme = Uri.UriSchemeHttps,
            Port = -1,
            Fragment = "",
            Query = string.Join('&', kept),
            Host = uri.Host.ToLowerInvariant(),
        };
        return builder.Uri.AbsoluteUri;
    }

    // Common English words plus words that appear in headlines regardless of topic.
    private static readonly HashSet<string> StopWords = new(StringComparer.Ordinal)
    {
        "a","an","the","and","or","but","if","of","to","in","on","at","for","from","by","with","as",
        "is","are","was","were","be","been","being","it","its","this","that","these","those","his",
        "her","their","they","them","he","she","we","you","our","your","i","my","me","us","not","no",
        "has","have","had","will","would","could","should","can","may","might","after","before",
        "over","under","into","out","up","down","about","than","then","so","just","more","most",
        "who","what","when","where","why","how","which","while","amid","against","new","says","said",
        "say","live","latest","update","updates","news","video","watch","photos","how","one","two",
        "first","last","year","years","day","days","week","weeks","time","get","gets","make","makes",
        "does","did","all","any","now","here","there","still","also","back","off","man","woman",
        // Dates appear in unrelated recurring pieces ("photos of the week, November 21").
        "january","february","march","april","june","july","august","september","october",
        "november","december","jan","feb","mar","apr","jun","jul","aug","sep","sept","oct","nov","dec",
        "monday","tuesday","wednesday","thursday","friday","saturday","sunday","today","tonight","yesterday",
        "tomorrow","weekend",
    };

    private static bool IsDateNumber(string t) =>
        t.All(char.IsDigit) && (t.Length <= 2 || (t.Length == 4 && t[0] is '1' or '2' && t[1] is '9' or '0'));

    /// <summary>
    /// Splits text into lower-case content words: no stop words, possessives and
    /// simple plurals folded ("councils" → "council", "Albanese's" → "albanese").
    /// </summary>
    public static IEnumerable<string> Tokenise(string? text) => TokeniseWithCase(text).Select(w => w.Token);

    /// <summary>A content word, and how it was written: capitalised or not, and whether it opened the text.</summary>
    public readonly record struct CasedToken(string Token, bool Capitalised, bool First);

    /// <summary>As <see cref="Tokenise"/>, also saying whether each word was capitalised and whether it came first.</summary>
    public static IEnumerable<CasedToken> TokeniseWithCase(string? text)
    {
        if (string.IsNullOrEmpty(text)) yield break;

        var sb = new StringBuilder();
        var capitalised = false;
        var first = true;
        foreach (var raw in (text + " ").Normalize(NormalizationForm.FormKC))
        {
            var ch = raw is '’' or '‘' ? '\'' : raw;
            if (char.IsLetterOrDigit(ch) || ch == '\'')
            {
                if (sb.Length == 0) capitalised = char.IsUpper(ch);
                sb.Append(char.ToLower(ch, CultureInfo.InvariantCulture));
                continue;
            }
            if (sb.Length == 0) continue;

            var token = sb.ToString().Trim('\'');
            sb.Clear();
            var wasFirst = first;
            first = false;
            if (token.EndsWith("'s", StringComparison.Ordinal)) token = token[..^2];
            token = token.Replace("'", "");
            if (token.Length < 3 || IsDateNumber(token)) continue;
            if (StopWords.Contains(token)) continue;
            yield return new CasedToken(Stem(token), capitalised, wasFirst);
        }
    }

    private static string Stem(string t)
    {
        if (t.Length > 4 && t.EndsWith("ies", StringComparison.Ordinal)) return t[..^3] + "y";
        if (t.Length > 4 && t.EndsWith('s') && !t.EndsWith("ss", StringComparison.Ordinal) && !t.EndsWith("us", StringComparison.Ordinal))
            return t[..^1];
        return t;
    }
}
