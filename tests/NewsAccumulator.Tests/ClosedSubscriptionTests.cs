using System.Net;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace NewsAccumulator.Tests;

/// <summary>
/// Subscriptions:Open = false (the default until selling starts): the subscriber features are free for everyone,
/// nothing offers a plan or a price, and checkout is refused even though Stripe is configured.
/// </summary>
public class ClosedSubscriptionTests : IClassFixture<PaywallApp>, IDisposable
{
    private readonly PaywallApp _app;
    private readonly WebApplicationFactory<Program> _closed;

    public ClosedSubscriptionTests(PaywallApp app)
    {
        _app = app;
        _closed = app.WithWebHostBuilder(b => b.UseSetting("Subscriptions:Open", "false"));
    }

    public void Dispose() => _closed.Dispose();

    private HttpClient Browser()
    {
        var client = _closed.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, HandleCookies = true });
        client.GetAsync("/welcome").GetAwaiter().GetResult();
        return client;
    }

    private static async Task<HttpResponseMessage> PostFormAsync(HttpClient client, string formPage, string action, Dictionary<string, string> fields)
    {
        var html = await client.GetStringAsync(formPage);
        fields["__RequestVerificationToken"] =
            Regex.Match(html, "name=\"__RequestVerificationToken\" type=\"hidden\" value=\"([^\"]+)\"").Groups[1].Value;
        return await client.PostAsync(action, new FormUrlEncodedContent(fields));
    }

    [Fact]
    public async Task Subscriber_features_are_free_without_an_account()
    {
        await _app.SeedNewsAsync();
        var client = Browser();

        var front = await client.GetStringAsync("/?owner=nine");
        Assert.DoesNotContain("Filtering by owner is for subscribers", front);
        Assert.DoesNotContain("premium-tag", front);

        // All five ABC gaps, not the three-story preview.
        var gaps = await client.GetStringAsync("/gaps/abc");
        Assert.Equal(5, Regex.Matches(gaps, "class=\"story-title\"").Count);
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/welcome")]
    [InlineData("/gaps/abc")]
    [InlineData("/?q=zanzibar")]
    public async Task No_page_offers_a_plan_or_a_price(string url)
    {
        await _app.SeedNewsAsync();
        var html = await Browser().GetStringAsync(url);
        Assert.DoesNotContain("href=\"/pricing", html);
        Assert.DoesNotContain("$2", html);
    }

    [Fact]
    public async Task The_pricing_page_says_subscriptions_arent_open_and_lists_no_plans()
    {
        var html = await Browser().GetStringAsync("/pricing");
        Assert.Contains("Subscriptions aren't open yet", html);
        Assert.DoesNotContain("plan-price", html);
    }

    [Fact]
    public async Task New_accounts_go_where_they_were_headed_not_to_the_plans()
    {
        var client = Browser();
        var res = await PostFormAsync(client, "/account/register", "/account/register",
            new() { ["Email"] = "closed-register@reader.test", ["Password"] = "a-long-password" });
        Assert.Equal(HttpStatusCode.Redirect, res.StatusCode);
        Assert.Equal("/", res.Headers.Location!.OriginalString);

        var account = await client.GetStringAsync("/account");
        Assert.Contains("Every feature is free for now", account);
        Assert.DoesNotContain("Choose a plan", account);
    }

    [Fact]
    public async Task Checkout_is_refused_even_with_Stripe_configured()
    {
        var client = Browser();
        await PostFormAsync(client, "/account/register", "/account/register",
            new() { ["Email"] = "closed-checkout@reader.test", ["Password"] = "a-long-password" });

        var res = await PostFormAsync(client, "/account", "/subscribe/month", []);
        Assert.Equal(HttpStatusCode.Redirect, res.StatusCode);
        Assert.Equal("/pricing", res.Headers.Location!.OriginalString);
    }
}
