using NewsAccumulator.Web.Services;

namespace NewsAccumulator.Tests;

public class HeadlineSearchTests
{
    private static bool Match(string query, string headline) => HeadlineSearch.Parse(query)!.Matches(headline);

    [Theory]
    [InlineData("rba", "RBA holds rates steady")]
    [InlineData("rate", "RBA holds rates steady")]                  // word prefix
    [InlineData("holds rba", "RBA holds rates steady")]             // any order
    [InlineData("albanese", "Albanese’s trip to Beijing")]          // curly apostrophe
    [InlineData("albanese's", "Albanese’s trip to Beijing")]
    [InlineData("cafe", "Café owner fined")]                        // accents
    [InlineData("\"state of origin\"", "State of Origin: Blues name squad")]
    [InlineData("\"state   of origin\"", "State of Origin decider")] // phrase whitespace is flexible
    [InlineData("afl,", "AFL draft night")]                         // trailing punctuation ignored
    [InlineData("$500m", "David Jones owes $500m")]
    public void Matches(string query, string headline) => Assert.True(Match(query, headline));

    [Theory]
    [InlineData("ate", "RBA holds rates steady")]                   // not a word start
    [InlineData("rba cuts", "RBA holds rates steady")]              // every term must match
    [InlineData("\"origin state\"", "State of Origin: Blues name squad")]
    [InlineData("pirate", "Private school fees")]
    public void Does_not_match(string query, string headline) => Assert.False(Match(query, headline));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("\" \" , !")]
    public void Empty_queries_are_null(string? query) => Assert.Null(HeadlineSearch.Parse(query));

    [Fact]
    public void Regex_characters_are_literal()
    {
        var s = HeadlineSearch.Parse("c++ (.*)")!;
        Assert.False(s.Matches("Anything at all"));
        Assert.True(HeadlineSearch.Parse("c++")!.Matches("Learning C++ in 2026"));
    }

    [Fact]
    public void Long_queries_are_truncated()
    {
        var s = HeadlineSearch.Parse(new string('a', 500))!;
        Assert.Equal(HeadlineSearch.MaxQueryLength, s.Query.Length);
    }

    [Fact]
    public void Highlight_marks_matches_and_encodes_html()
    {
        var s = HeadlineSearch.Parse("rate <b>")!;
        Assert.Equal("RBA <mark>rate</mark>s &amp; <mark>&lt;b&gt;</mark> x", s.Highlight("RBA rates & <b> x"));
        // Accent folding keeps positions, so the original accented text is what gets marked.
        Assert.StartsWith("<mark>Caf", HeadlineSearch.Parse("cafe")!.Highlight("Café owner"));
        Assert.EndsWith("</mark> owner", HeadlineSearch.Parse("cafe")!.Highlight("Café owner"));
    }
}
