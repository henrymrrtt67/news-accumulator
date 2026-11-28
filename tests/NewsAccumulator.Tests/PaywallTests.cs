using System.Net;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NewsAccumulator.Web.Models;
using NewsAccumulator.Web.Services;

namespace NewsAccumulator.Tests;

/// <summary>The whole app, with fresh databases in a temp folder, no feed polling, and Stripe faked.</summary>
public sealed class PaywallApp : WebApplicationFactory<Program>
{
    public const string AdminEmail = "owner@bullpen.test";
    public const string AdminPassword = "admin-password-123";
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "bullpen-tests-" + Guid.NewGuid().ToString("N"));
    public FakeGateway Stripe { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        Directory.CreateDirectory(_dir);
        builder.UseSetting("ConnectionStrings:News", $"Data Source={Path.Combine(_dir, "news.db")}");
        builder.UseSetting("ConnectionStrings:Accounts", $"Data Source={Path.Combine(_dir, "accounts.db")}");
        builder.UseSetting("Polling:Enabled", "false");
        builder.UseSetting("OwnershipCheck:Enabled", "false");
        builder.UseSetting("Admin:Email", AdminEmail);
        builder.UseSetting("Admin:InitialPassword", AdminPassword);
        builder.UseSetting("Subscriptions:StripeWebhookSecret", "whsec_test");
        builder.UseSetting("Subscriptions:Open", "true");    // ClosedSubscriptionTests covers false
        builder.ConfigureServices(s => s.Replace(ServiceDescriptor.Singleton<IPaymentGateway>(Stripe)));
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
    }

    /// <summary>A browser that has already seen the welcome page (so the front page doesn't redirect there).</summary>
    public HttpClient Browser(bool welcomed = true)
    {
        var client = CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, HandleCookies = true });
        if (welcomed) client.GetAsync("/welcome").GetAwaiter().GetResult();
        return client;
    }

    private readonly SemaphoreSlim _seedLock = new(1, 1);
    private bool _seeded;

    /// <summary>
    /// Five stories carried by Nine, Seven and SBS but not the ABC (five ABC coverage gaps), plus a four-day-old
    /// headline mentioning Zanzibar, past the story window but inside 14-day search.
    /// </summary>
    public async Task SeedNewsAsync()
    {
        await _seedLock.WaitAsync();
        try
        {
            if (_seeded) return;
            using var scope = Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<NewsAccumulator.Web.Data.NewsDbContext>();
            var now = DateTime.UtcNow;
            var n = 0;
            void Add(string source, string title, DateTime published) => db.Articles.Add(new Article
            {
                SourceId = source, Title = title, Url = $"https://example.test/{++n}", Summary = "",
                PublishedUtc = published, FirstSeenUtc = published, LastSeenUtc = published,
            });
            string[] headlines =
            [
                "Harbour ferry fleet grounded after engine faults found",
                "Treasurer unveils surprise housing deposit scheme overhaul",
                "Record wheat harvest strains regional grain freight network",
                "Cyclone Zelda forms off Kimberley coast as warnings issued",
                "Opal miners strike gem worth millions near Coober Pedy",
            ];
            foreach (var h in headlines)
                foreach (var source in new[] { "afr", "7news", "sbs-news" })
                    Add(source, h, now.AddHours(-2));
            Add("abc-top", "Zanzibar spice trade revival draws Australian buyers", now.AddDays(-4));
            await db.SaveChangesAsync();
            Services.GetRequiredService<StoryService>().Invalidate();
            _seeded = true;
        }
        finally { _seedLock.Release(); }
    }

    /// <summary>Changes an account directly, as a webhook or the admin would.</summary>
    public async Task UpdateUserAsync(string email, Action<AppUser> change)
    {
        using var scope = Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        var user = await users.FindByEmailAsync(email) ?? throw new InvalidOperationException("no user " + email);
        change(user);
        await users.UpdateAsync(user);
    }
}

public class PaywallTests : IClassFixture<PaywallApp>
{
    private readonly PaywallApp _app;
    public PaywallTests(PaywallApp app) => _app = app;

    private static async Task<string> TokenAsync(HttpClient client, string url)
    {
        var html = await client.GetStringAsync(url);
        return Regex.Match(html, "name=\"__RequestVerificationToken\" type=\"hidden\" value=\"([^\"]+)\"").Groups[1].Value;
    }

    private static async Task<HttpResponseMessage> PostFormAsync(HttpClient client, string formPage, string action, Dictionary<string, string> fields)
    {
        fields["__RequestVerificationToken"] = await TokenAsync(client, formPage);
        return await client.PostAsync(action, new FormUrlEncodedContent(fields));
    }

    private static async Task<HttpClient> RegisterAsync(PaywallApp app, string email)
    {
        var client = app.Browser();
        var res = await PostFormAsync(client, "/account/register", "/account/register",
            new() { ["Email"] = email, ["Password"] = "a-long-password" });
        Assert.Equal(HttpStatusCode.Redirect, res.StatusCode);
        return client;
    }

    private static async Task<HttpClient> SignInAsync(PaywallApp app, string email, string password)
    {
        var client = app.Browser();
        var res = await PostFormAsync(client, "/account/signin", "/account/signin", new() { ["Email"] = email, ["Password"] = password });
        Assert.Equal(HttpStatusCode.Redirect, res.StatusCode);
        return client;
    }

    private async Task<HttpClient> SubscriberAsync(string email)
    {
        var client = await RegisterAsync(_app, email);
        await _app.UpdateUserAsync(email, u =>
        {
            u.SubscriptionStatus = SubscriptionStatus.Active;
            u.PaidUntilUtc = DateTime.UtcNow.AddDays(10);
        });
        return client;
    }

    private const string OwnerFilterLocked = "Filtering by owner is for subscribers";

    [Fact]
    public async Task First_time_visitors_see_the_welcome_page_once()
    {
        var client = _app.Browser(welcomed: false);
        var first = await client.GetAsync("/");
        Assert.Equal(HttpStatusCode.Redirect, first.StatusCode);
        Assert.Equal("/welcome", first.Headers.Location!.OriginalString);
        await client.GetAsync("/welcome");
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/")).StatusCode);
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/?view=latest&category=sport")]
    [InlineData("/sources")]
    [InlineData("/owners/nine")]
    [InlineData("/gaps")]
    [InlineData("/gaps/abc")]
    [InlineData("/welcome")]
    [InlineData("/about")]
    [InlineData("/pricing")]
    [InlineData("/account/register")]
    [InlineData("/account/signin")]
    [InlineData("/css/site.css")]
    public async Task The_news_is_free_without_an_account(string url)
    {
        var res = await _app.Browser().GetAsync(url);
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
    }

    [Fact]
    public async Task Without_a_subscription_the_owner_filter_isnt_applied()
    {
        var html = await _app.Browser().GetStringAsync("/?owner=nine");
        Assert.Contains(OwnerFilterLocked, html);

        var member = await RegisterAsync(_app, "nofilter@reader.test");
        Assert.Contains(OwnerFilterLocked, await member.GetStringAsync("/?owner=nine"));
    }

    [Fact]
    public async Task Subscribers_can_filter_by_owner()
    {
        var client = await SubscriberAsync("filter@reader.test");
        var html = await client.GetStringAsync("/?owner=nine");
        Assert.DoesNotContain(OwnerFilterLocked, html);
    }

    [Fact]
    public async Task Coverage_gaps_show_a_preview_free_and_everything_to_subscribers()
    {
        await _app.SeedNewsAsync();
        static int Cards(string html) => Regex.Matches(html, "class=\"story-title\"").Count;

        var free = await _app.Browser().GetStringAsync("/gaps/abc");
        Assert.Equal(GapsPreview, Cards(free));
        Assert.Contains("2 more gaps for subscribers", free);

        var subscriber = await SubscriberAsync("gaps@reader.test");
        var full = await subscriber.GetStringAsync("/gaps/abc");
        Assert.Equal(5, Cards(full));
        Assert.DoesNotContain("more gaps for subscribers", full);
    }

    private const int GapsPreview = NewsAccumulator.Web.Controllers.GapsController.FreePreview;

    [Fact]
    public async Task Search_shows_older_headlines_to_subscribers_and_counts_them_for_everyone_else()
    {
        await _app.SeedNewsAsync();
        var free = await _app.Browser().GetStringAsync("/?q=zanzibar");
        Assert.Contains("1 more from the last 14 days", free);
        Assert.DoesNotContain("spice trade", free);

        var subscriber = await SubscriberAsync("search@reader.test");
        var full = await subscriber.GetStringAsync("/?q=zanzibar");
        Assert.Contains("<mark>Zanzibar</mark> spice trade revival", full);
    }

    [Fact]
    public async Task Subscriber_features_stop_as_soon_as_the_subscription_ends()
    {
        const string email = "ends@reader.test";
        var client = await SubscriberAsync(email);
        Assert.DoesNotContain(OwnerFilterLocked, await client.GetStringAsync("/?owner=nine"));

        await _app.UpdateUserAsync(email, u =>
        {
            u.CancelAtPeriodEnd = true;
            u.PaidUntilUtc = DateTime.UtcNow.AddMinutes(-1);
        });
        Assert.Contains(OwnerFilterLocked, await client.GetStringAsync("/?owner=nine"));
    }

    [Fact]
    public async Task The_administrator_gets_subscriber_features_and_the_admin_pages()
    {
        var admin = await SignInAsync(_app, PaywallApp.AdminEmail, PaywallApp.AdminPassword);
        Assert.DoesNotContain(OwnerFilterLocked, await admin.GetStringAsync("/?owner=nine"));
        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync("/admin")).StatusCode);
    }

    [Fact]
    public async Task Readers_cant_open_the_admin_pages()
    {
        var client = await SubscriberAsync("reader-admin-check@reader.test");
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/admin")).StatusCode);
        var anonymous = await _app.Browser().GetAsync("/admin");
        Assert.Equal(HttpStatusCode.Redirect, anonymous.StatusCode);
        Assert.StartsWith("/account/signin", anonymous.Headers.Location!.PathAndQuery);
    }

    [Fact]
    public async Task Admin_can_give_free_access()
    {
        const string email = "gift@reader.test";
        var reader = await RegisterAsync(_app, email);
        string id = "";
        await _app.UpdateUserAsync(email, u => id = u.Id);

        var admin = await SignInAsync(_app, PaywallApp.AdminEmail, PaywallApp.AdminPassword);
        var res = await PostFormAsync(admin, "/admin", $"/admin/users/{id}/free", new() { ["days"] = "7" });
        Assert.Equal(HttpStatusCode.Redirect, res.StatusCode);
        Assert.DoesNotContain(OwnerFilterLocked, await reader.GetStringAsync("/?owner=nine"));
    }

    [Fact]
    public async Task Subscribing_sends_the_reader_to_stripe_checkout()
    {
        var client = await RegisterAsync(_app, "checkout@reader.test");
        var res = await PostFormAsync(client, "/pricing", "/subscribe/fortnight", []);
        Assert.Equal(HttpStatusCode.Redirect, res.StatusCode);
        Assert.Equal("https://checkout.stripe.test/fortnight", res.Headers.Location!.ToString());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Behind_the_https_proxy_sign_in_cookies_are_secure(bool forwardedHttps)
    {
        // Caddy terminates TLS and forwards plain HTTP with X-Forwarded-Proto: https (deploy/docker-compose.yml).
        // The app must then treat the request as https: secure cookies, and https links sent to Stripe.
        using var proxied = _app.WithWebHostBuilder(b => b.UseSetting("ForwardedHeaders:Enabled", "true"));
        var client = proxied.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, HandleCookies = true });
        if (forwardedHttps) client.DefaultRequestHeaders.Add("X-Forwarded-Proto", "https");
        var res = await PostFormAsync(client, "/account/register", "/account/register",
            new() { ["Email"] = $"proxied-{forwardedHttps}@reader.test", ["Password"] = "a-long-password" });

        var authCookie = res.Headers.GetValues("Set-Cookie").Single(c => c.StartsWith("bullpen.auth="));
        Assert.Equal(forwardedHttps, authCookie.Contains("secure", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Forms_without_the_anti_forgery_token_are_refused()
    {
        var res = await _app.Browser().PostAsync("/account/signin",
            new FormUrlEncodedContent(new Dictionary<string, string> { ["Email"] = PaywallApp.AdminEmail, ["Password"] = PaywallApp.AdminPassword }));
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
    }

    [Fact]
    public async Task Webhooks_without_a_valid_stripe_signature_are_refused()
    {
        var req = new HttpRequestMessage(HttpMethod.Post, "/stripe/webhook") { Content = new StringContent("{\"id\":\"evt_1\"}") };
        req.Headers.Add("Stripe-Signature", "t=1,v1=bogus");
        Assert.Equal(HttpStatusCode.BadRequest, (await _app.Browser().SendAsync(req)).StatusCode);
    }
}