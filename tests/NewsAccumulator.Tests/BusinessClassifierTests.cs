using NewsAccumulator.Web.Services;

namespace NewsAccumulator.Tests;

public class BusinessClassifierTests
{
    private static BusinessSector Title(string title, string summary = "") =>
        BusinessClassifier.Classify("https://example.com/story/1/x/", [], title, summary);

    [Theory]
    // Real business headlines from the feeds.
    [InlineData("Australian investors miss out on Anthropic listing, ASX drops", BusinessSector.Finance)]
    [InlineData("This is how Wall Street’s bloodbath gets really scary", BusinessSector.Finance)]
    [InlineData("Chalmers’ super performance test reforms miss the mark", BusinessSector.Finance)]
    [InlineData("Morgan Stanley sees $A riding AI storm to outperform in 2027", BusinessSector.Finance)]
    [InlineData("Nvidia employees complained about Jensen Huang’s behaviour years ago", BusinessSector.Tech)]
    [InlineData("Big tech is already building datacentres in Australia", BusinessSector.Tech)]
    [InlineData("AI shopping agents have arrived and major brands are quietly panicking", BusinessSector.Tech)]
    [InlineData("Blackout prompts questions over ElectraNet's recent $300m network upgrade", BusinessSector.Energy)]
    [InlineData("Government ignores critics to save 400 coal mining jobs", BusinessSector.Energy)]
    [InlineData("Vikas Rambal says Australia could become fuel self-sufficient within seven years under $15b refinery plan", BusinessSector.Energy)]
    [InlineData("Feral fur is having a moment, but does it help pest control?", BusinessSector.Energy)]
    [InlineData("A cut above as Gundagai Lamb claims national export double", BusinessSector.Energy)]
    [InlineData("CFMEU accused of flexing its muscles to freeze project", BusinessSector.Industry)]
    [InlineData("Buyers turn to second-hand removal homes as construction costs rise", BusinessSector.Industry)]
    [InlineData("One year on from workplace death, grieving mum urges BlueScope inquest", BusinessSector.Industry)]
    [InlineData("Chemist Warehouse’s fortunes hinge on securing weight-loss pill dominance", BusinessSector.Health)]
    [InlineData("7NEWS and Sunrise recognised at Walkley Awards for Excellence in Journalism", BusinessSector.Media)]
    // Retail and the economy.
    [InlineData("A third of David Jones staff told employment ends days after Christmas", BusinessSector.Retail)]
    [InlineData("New recession warning for Australia as economic pressures intensify", BusinessSector.Economy)]
    [InlineData("Questions over future for Australian workers as mass lay-offs hit", BusinessSector.Economy)]
    [InlineData("David Koch challenges the federal government as inflation and unemployment rates continue to rise", BusinessSector.Economy)]
    [InlineData("Call for ACCC to take up 'strong case' for burn victim hurt by Temu product", BusinessSector.Retail)]
    // Business news outside every sector.
    [InlineData("Cruise ships sail away amid regulatory uncertainty", BusinessSector.Other)]
    [InlineData("Can Olivia Wirth make Myer matter to Gen Z shoppers?", BusinessSector.Retail)]
    public void Classifies_headlines(string title, BusinessSector expected) => Assert.Equal(expected, Title(title));

    [Theory]
    [InlineData("https://www.afr.com/markets/equity-markets/story-20261121-p5abc", BusinessSector.Finance)]
    [InlineData("https://www.afr.com/wealth/investing/story-20261121-p5abc", BusinessSector.Finance)]
    [InlineData("https://www.afr.com/technology/story-20261121-p5abc", BusinessSector.Tech)]
    [InlineData("https://www.afr.com/companies/energy/story-20261121-p5abc", BusinessSector.Energy)]
    [InlineData("https://www.afr.com/companies/healthcare/story-20261121-p5abc", BusinessSector.Health)]
    [InlineData("https://www.afr.com/companies/media-and-marketing/story-20261121-p5abc", BusinessSector.Media)]
    [InlineData("https://www.afr.com/companies/retail/story-20261121-p5abc", BusinessSector.Retail)]
    [InlineData("https://7news.com.au/business/economy/story-c-1", BusinessSector.Economy)]
    [InlineData("https://www.afr.com/property/residential/story-20261121-p5abc", BusinessSector.Other)]
    public void Uses_url_sections(string url, BusinessSector expected) =>
        Assert.Equal(expected, BusinessClassifier.Classify(url, [], "Headline", ""));

    [Theory]
    [InlineData("Stock Market", BusinessSector.Finance)]
    [InlineData("Electricity Production and Distribution", BusinessSector.Energy)]
    [InlineData("AI", BusinessSector.Tech)]
    [InlineData("Retail Industry", BusinessSector.Retail)]
    public void Uses_abc_topic_tags(string tag, BusinessSector expected) =>
        Assert.Equal(expected, BusinessClassifier.Classify("https://www.abc.net.au/news/2026-11-21/x/123", [tag], "Headline", ""));

    [Fact]
    public void Retail_section_outweighs_a_passing_mention() =>
        Assert.Equal(BusinessSector.Retail,
            BusinessClassifier.Classify("https://www.afr.com/companies/retail/x", [], "Retailer bets on AI checkouts", ""));
}

public class SubCategoryTests
{
    [Theory]
    [InlineData(null, "finance", NewsAccumulator.Web.Services.Category.Business, "finance")]
    [InlineData(null, "cricket", NewsAccumulator.Web.Services.Category.Sport, "cricket")]
    [InlineData(null, "afl", NewsAccumulator.Web.Services.Category.Sport, "football")] // old tab name
    [InlineData(NewsAccumulator.Web.Services.Category.Business, "other", NewsAccumulator.Web.Services.Category.Business, "other")]
    [InlineData(NewsAccumulator.Web.Services.Category.Sport, "Tech", null, null)] // not a Sport tab
    [InlineData(null, "other", null, null)] // ambiguous without a category
    [InlineData(NewsAccumulator.Web.Services.Category.World, "finance", null, null)] // World has no sub-tabs
    [InlineData(null, "nonsense", null, null)]
    public void Resolves_slugs(Category? category, string slug, Category? expectedCategory, string? expectedSlug)
    {
        var result = SubCategories.Resolve(category, slug);
        Assert.Equal(expectedCategory, result?.Category);
        Assert.Equal(expectedSlug, result?.Slug);
    }

    [Fact]
    public void Only_sport_and_business_have_sub_tabs()
    {
        Assert.Equal(8, SubCategories.For(Category.Sport).Count);
        Assert.Equal(9, SubCategories.For(Category.Business).Count);
        Assert.Empty(SubCategories.For(Category.Local));
        Assert.Empty(SubCategories.For(Category.World));
        Assert.All([.. SubCategories.For(Category.Sport), .. SubCategories.For(Category.Business)],
            t => Assert.False(string.IsNullOrWhiteSpace(t.Name)));
    }
}
