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
        builder.ConfigureServices(s => s.Replace(ServiceDescriptor.Singleton<IPaymentGateway>(Stripe)));
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
    }

    public HttpClient Browser() => CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, HandleCookies = true });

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

    [Theory]
    [InlineData("/")]
    [InlineData("/sources")]
    [InlineData("/story/1")]
    [InlineData("/status")]
    public async Task Signed_out_visitors_are_sent_to_the_welcome_page(string url)
    {
        var res = await _app.Browser().GetAsync(url);
        Assert.Equal(HttpStatusCode.Redirect, res.StatusCode);
        Assert.StartsWith("/welcome", res.Headers.Location!.PathAndQuery);
    }

    [Theory]
    [InlineData("/welcome")]
    [InlineData("/about")]
    [InlineData("/pricing")]
    [InlineData("/account/register")]
    [InlineData("/account/signin")]
    [InlineData("/css/site.css")]
    public async Task Intro_pages_are_open_to_everyone(string url)
    {
        var res = await _app.Browser().GetAsync(url);
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
    }

    [Fact]
    public async Task A_new_account_without_a_subscription_is_sent_to_pricing()
    {
        var client = await RegisterAsync(_app, "nosub@reader.test");
        var res = await client.GetAsync("/");
        Assert.Equal(HttpStatusCode.Redirect, res.StatusCode);
        Assert.StartsWith("/pricing", res.Headers.Location!.PathAndQuery);
    }

    [Fact]
    public async Task Access_stops_as_soon_as_the_subscription_ends_even_while_signed_in()
    {
        const string email = "sub@reader.test";
        var client = await RegisterAsync(_app, email);
        await _app.UpdateUserAsync(email, u =>
        {
            u.SubscriptionStatus = SubscriptionStatus.Active;
            u.PaidUntilUtc = DateTime.UtcNow.AddDays(10);
        });
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/sources")).StatusCode);

        await _app.UpdateUserAsync(email, u =>
        {
            u.CancelAtPeriodEnd = true;
            u.PaidUntilUtc = DateTime.UtcNow.AddMinutes(-1);
        });
        var res = await client.GetAsync("/");
        Assert.Equal(HttpStatusCode.Redirect, res.StatusCode);
        Assert.StartsWith("/pricing", res.Headers.Location!.PathAndQuery);
    }

    [Fact]
    public async Task The_administrator_reads_everything_and_manages_accounts()
    {
        var admin = await SignInAsync(_app, PaywallApp.AdminEmail, PaywallApp.AdminPassword);
        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync("/")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync("/admin")).StatusCode);
    }

    [Fact]
    public async Task Readers_cant_open_the_admin_pages()
    {
        const string email = "reader-admin-check@reader.test";
        var client = await RegisterAsync(_app, email);
        await _app.UpdateUserAsync(email, u => u.CompUntilUtc = DateTime.UtcNow.AddDays(5));
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/admin")).StatusCode);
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
        Assert.Equal(HttpStatusCode.OK, (await reader.GetAsync("/")).StatusCode);
    }

    [Fact]
    public async Task Subscribing_sends_the_reader_to_stripe_checkout()
    {
        var client = await RegisterAsync(_app, "checkout@reader.test");
        var res = await PostFormAsync(client, "/pricing", "/subscribe/fortnight", []);
        Assert.Equal(HttpStatusCode.Redirect, res.StatusCode);
        Assert.Equal("https://checkout.stripe.test/fortnight", res.Headers.Location!.ToString());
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
