using Microsoft.Extensions.Configuration;
using NewsAccumulator.Web.Models;

namespace NewsAccumulator.Tests;

public class OwnerProfileTests
{
    private static SourceCatalog Real([System.Runtime.CompilerServices.CallerFilePath] string thisFile = "")
    {
        var dir = new DirectoryInfo(Path.GetDirectoryName(thisFile)!);
        while (!File.Exists(Path.Combine(dir!.FullName, "NewsAccumulator.slnx"))) dir = dir.Parent;
        return new ConfigurationBuilder()
            .AddJsonFile(Path.Combine(dir.FullName, "src", "NewsAccumulator.Web", "sources.json"))
            .Build().GetSection("SourceCatalog").Get<SourceCatalog>()!;
    }

    [Fact]
    public void Every_owner_except_independent_has_a_profile()
    {
        var owners = Real().Owners;
        Assert.False(owners.Single(o => o.Key == "independent").Profile);
        Assert.All(owners.Where(o => o.Key != "independent"), o =>
        {
            Assert.True(o.Profile);
            Assert.False(string.IsNullOrWhiteSpace(o.Website));
        });
    }

    [Fact]
    public void Quoted_descriptions_always_cite_their_source()
    {
        var catalog = Real();
        Assert.All(catalog.Owners.Where(o => !string.IsNullOrWhiteSpace(o.About)),
            o => Assert.StartsWith("https://", o.AboutSource));
        Assert.Empty(catalog.Validate());
    }

    [Fact]
    public void Location_check_rejects_a_quote_without_a_source()
    {
        var catalog = new SourceCatalog
        {
            Owners = [new OwnerGroup { Key = "x", Name = "X", About = "We are great.", Website = "http://x.example" }],
        };
        var errors = catalog.Validate();
        Assert.Contains(errors, e => e.Contains("AboutSource must be"));
        Assert.Contains(errors, e => e.Contains("Website must be an https URL"));
    }
}
