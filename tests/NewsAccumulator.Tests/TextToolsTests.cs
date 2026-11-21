using NewsAccumulator.Web.Services;

namespace NewsAccumulator.Tests;

public class TextToolsTests
{
    [Fact]
    public void Tokenise_drops_stop_words_and_folds_plurals_and_possessives()
    {
        var tokens = TextTools.Tokenise("Albanese’s government says councils will get new funding").ToList();
        Assert.Equal(["albanese", "government", "council", "funding"], tokens);
    }

    [Theory]
    [InlineData("http://Example.com/a?utm_medium=rss&id=5#x", "https://example.com/a?id=5")]
    [InlineData("https://example.com/a", "https://example.com/a")]
    [InlineData("javascript:alert(1)", null)]
    [InlineData("/relative/path", null)]
    public void NormaliseUrl_strips_tracking_and_rejects_non_http(string input, string? expected) =>
        Assert.Equal(expected, TextTools.NormaliseUrl(input));

    [Fact]
    public void Truncate_cuts_at_word_boundary()
    {
        var result = TextTools.Truncate("The quick brown fox jumps over the lazy dog", 20);
        Assert.Equal("The quick brown fox…", result);
    }
}
