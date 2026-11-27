using System.Net;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using NewsAccumulator.Web.Data;
using NewsAccumulator.Web.Models;
using NewsAccumulator.Web.Services;

// The packaged Windows build can be started from anywhere (a shortcut, another folder). If the working
// folder doesn't hold the app's files but the program's own folder does, run from the program's folder,
// so sources.json, wwwroot and the db folder are found next to the .exe.
var contentRoot = !File.Exists(Path.Combine(Directory.GetCurrentDirectory(), "sources.json"))
                  && File.Exists(Path.Combine(AppContext.BaseDirectory, "sources.json"))
    ? AppContext.BaseDirectory
    : null;
var builder = WebApplication.CreateBuilder(new WebApplicationOptions { Args = args, ContentRootPath = contentRoot });

// The feed list lives in its own file so it's easy to edit.
builder.Configuration.AddJsonFile("sources.json", optional: false, reloadOnChange: false);

builder.Services.Configure<SourceCatalog>(builder.Configuration.GetSection("SourceCatalog"));
builder.Services.Configure<PollingOptions>(builder.Configuration.GetSection("Polling"));
builder.Services.Configure<StoryOptions>(builder.Configuration.GetSection("Stories"));

// SQLite file, resolved relative to the content root so `dotnet run` and Docker agree.
var csb = new SqliteConnectionStringBuilder(
    builder.Configuration.GetConnectionString("News") ?? "Data Source=db/news.db");
if (!Path.IsPathRooted(csb.DataSource))
    csb.DataSource = Path.Combine(builder.Environment.ContentRootPath, csb.DataSource);
Directory.CreateDirectory(Path.GetDirectoryName(csb.DataSource)!);
builder.Services.AddDbContext<NewsDbContext>(o => o.UseSqlite(csb.ConnectionString));

// Accounts and subscriptions: a separate database file next to the news one (same Docker volume).
var accountsCsb = new SqliteConnectionStringBuilder(
    builder.Configuration.GetConnectionString("Accounts") ?? "Data Source=db/accounts.db");
if (!Path.IsPathRooted(accountsCsb.DataSource))
    accountsCsb.DataSource = Path.Combine(builder.Environment.ContentRootPath, accountsCsb.DataSource);
Directory.CreateDirectory(Path.GetDirectoryName(accountsCsb.DataSource)!);
builder.Services.AddDbContext<AccountsDbContext>(o => o.UseSqlite(accountsCsb.ConnectionString));

builder.Services.AddIdentity<AppUser, IdentityRole>(o =>
    {
        o.User.RequireUniqueEmail = true;
        // Length over character rules (NIST guidance): at least 10 characters, anything goes.
        o.Password.RequiredLength = 10;
        o.Password.RequireDigit = false;
        o.Password.RequireLowercase = false;
        o.Password.RequireUppercase = false;
        o.Password.RequireNonAlphanumeric = false;
        o.Lockout.MaxFailedAccessAttempts = 5;
        o.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
    })
    .AddEntityFrameworkStores<AccountsDbContext>()
    .AddDefaultTokenProviders();
builder.Services.ConfigureApplicationCookie(o =>
{
    o.Cookie.Name = "bullpen.auth";
    o.Cookie.HttpOnly = true;
    o.Cookie.SameSite = SameSiteMode.Lax;
    o.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest; // https when deployed behind TLS
    o.ExpireTimeSpan = TimeSpan.FromDays(30);
    o.SlidingExpiration = true;
    o.LoginPath = "/account/signin";  // pages that need an account
    o.AccessDeniedPath = "/pricing";  // subscriber-only pages, signed in without an active subscription
    o.Events.OnRedirectToAccessDenied = ctx =>
    {
        // Admin pages: a plain 403, not the pricing page.
        if (ctx.Request.Path.StartsWithSegments("/admin")) ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
        else ctx.Response.Redirect(ctx.RedirectUri);
        return Task.CompletedTask;
    };
});
// Keep the keys that sign login cookies in the database volume, so sign-ins survive restarts and rebuilds.
builder.Services.AddDataProtection()
    .PersistKeysToFileSystem(new DirectoryInfo(Path.Combine(Path.GetDirectoryName(accountsCsb.DataSource)!, "keys")))
    .SetApplicationName("Bullpen");
builder.Services.AddAuthorization(o =>
{
    o.AddPolicy(SubscriptionAccess.SubscriberPolicy, p => p.RequireAuthenticatedUser().AddRequirements(new SubscriberRequirement()));
    o.AddPolicy(SubscriptionAccess.AdminPolicy, p => p.RequireAuthenticatedUser().AddRequirements(new AdminRequirement()));
});
builder.Services.AddScoped<IAuthorizationHandler, SubscriberHandler>();
builder.Services.AddScoped<IAuthorizationHandler, AdminHandler>();

builder.Services.Configure<SubscriptionOptions>(builder.Configuration.GetSection("Subscriptions"));
builder.Services.Configure<AdminOptions>(builder.Configuration.GetSection("Admin"));
builder.Services.AddSingleton<IPaymentGateway, StripeGateway>();
builder.Services.AddScoped<SubscriptionUpdater>();
builder.Services.AddScoped<PremiumAccess>();
builder.Services.AddHostedService<SubscriptionExpiryService>();

builder.Services.AddHttpClient<FeedFetcher>(http =>
    {
        // Identify ourselves honestly as a feed reader.
        http.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (compatible; NewsAccumulator/0.1; RSS reader)");
        http.DefaultRequestHeaders.Accept.ParseAdd("application/rss+xml, application/atom+xml, application/xml;q=0.9, text/xml;q=0.8, */*;q=0.1");
        http.Timeout = TimeSpan.FromSeconds(20);
        // Prefer HTTP/2, falling back to 1.1. Some CDNs (the Guardian's, for one) answer 403 to .NET's HTTP/1.1
        // requests that carry a browser-style user agent, but serve the same request over HTTP/2.
        http.DefaultRequestVersion = HttpVersion.Version20;
        http.DefaultVersionPolicy = HttpVersionPolicy.RequestVersionOrLower;
    })
    .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
    {
        AutomaticDecompression = DecompressionMethods.All,
        PooledConnectionLifetime = TimeSpan.FromMinutes(10),
    });

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<StoryService>();
builder.Services.AddHostedService<FeedPollingService>();

// Daily ownership check (early morning, Australian time): confirms each outlet's site still belongs to its
// recorded owner. Results go in a small file next to the database, so they live in the same Docker volume.
builder.Services.Configure<OwnershipCheckOptions>(builder.Configuration.GetSection("OwnershipCheck"));
builder.Services.AddSingleton(new OwnershipStore(Path.Combine(Path.GetDirectoryName(csb.DataSource)!, "ownership-checks.json")));
builder.Services.AddHttpClient<OwnershipChecker>(http =>
    {
        http.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (compatible; NewsAccumulator/0.1; ownership check)");
        http.DefaultRequestHeaders.Accept.ParseAdd("text/html,application/xhtml+xml;q=0.9,*/*;q=0.5");
        http.Timeout = TimeSpan.FromSeconds(25);
        http.DefaultRequestVersion = HttpVersion.Version20; // as for feeds above
        http.DefaultVersionPolicy = HttpVersionPolicy.RequestVersionOrLower;
    })
    .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
    {
        AutomaticDecompression = DecompressionMethods.All,
        PooledConnectionLifetime = TimeSpan.FromMinutes(10),
    });
builder.Services.AddSingleton<OwnershipCheckService>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<OwnershipCheckService>());
// Every form POST must carry the anti-forgery token (the Stripe webhook opts out; Stripe signs it instead).
builder.Services.AddControllersWithViews(o => o.Filters.Add(new AutoValidateAntiforgeryTokenAttribute()));

var app = builder.Build();

// Location check: refuse to start with a source that doesn't say where it's relevant (or has other catalogue errors).
var catalogErrors = app.Services.GetRequiredService<IOptions<SourceCatalog>>().Value
    .Validate(retentionHours: app.Services.GetRequiredService<IOptions<PollingOptions>>().Value.RetentionDays * 24);
if (catalogErrors.Count > 0)
    throw new InvalidOperationException("sources.json has problems:\n  " + string.Join("\n  ", catalogErrors));

// Proof of concept: create the schema on startup. Switch to EF migrations once the schema settles.
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<NewsDbContext>();
    db.Database.EnsureCreated();
    // EnsureCreated doesn't alter existing databases, so add columns introduced since the first release.
    if (!db.Database.SqlQueryRaw<int>("SELECT COUNT(*) AS Value FROM pragma_table_info('Articles') WHERE name = 'FeedTags'").AsEnumerable().Single().Equals(1))
        db.Database.ExecuteSqlRaw("ALTER TABLE Articles ADD COLUMN FeedTags TEXT NOT NULL DEFAULT ''");

    scope.ServiceProvider.GetRequiredService<AccountsDbContext>().Database.EnsureCreated();
    await AdminSetup.RunAsync(scope.ServiceProvider, app.Services.GetRequiredService<IOptions<AdminOptions>>().Value, app.Logger);
}

var subscriptionErrors = app.Services.GetRequiredService<IOptions<SubscriptionOptions>>().Value.Validate();
if (subscriptionErrors.Count > 0)
    throw new InvalidOperationException("Subscription settings have problems:\n  " + string.Join("\n  ", subscriptionErrors));
if (!app.Services.GetRequiredService<IOptions<SubscriptionOptions>>().Value.PaymentsConfigured)
    app.Logger.LogWarning("Payments aren't set up (Subscriptions__StripeSecretKey is empty): readers can register but not subscribe.");

// Behind a reverse proxy (Caddy in deploy/docker-compose.yml) the app sees plain HTTP from the proxy. With
// ForwardedHeaders:Enabled, it takes the visitor's scheme and address from the proxy's X-Forwarded-* headers, so
// Stripe return links are https and sign-in cookies are marked secure. Only turn it on when the app's port is
// reachable through the proxy alone (in the compose file it isn't published), since any client could send them.
if (app.Configuration.GetValue<bool>("ForwardedHeaders:Enabled"))
{
    var forwarded = new ForwardedHeadersOptions { ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto };
    forwarded.KnownIPNetworks.Clear();
    forwarded.KnownProxies.Clear();
    app.UseForwardedHeaders(forwarded);
}

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/error");
    app.UseHsts();
}

app.UseStatusCodePagesWithReExecute("/error", "?code={0}");
app.UseRouting();
app.UseAuthentication();
app.UseAuthorization();
app.MapStaticAssets();
app.MapControllers().WithStaticAssets();

// Packaged builds for testers (scripts/package-windows.ps1) set Launch:OpenBrowser, so double-clicking the
// program opens the site. Development, Docker and `dotnet run` leave it off.
if (app.Configuration.GetValue<bool>("Launch:OpenBrowser"))
{
    app.Lifetime.ApplicationStarted.Register(() =>
    {
        var url = app.Urls.FirstOrDefault()?.Replace("0.0.0.0", "localhost").Replace("[::]", "localhost") ?? "http://localhost:5000";
        Console.WriteLine();
        Console.WriteLine($"  Bullpen is running at {url}");
        Console.WriteLine("  Keep this window open while you use it. Close it to stop the app.");
        Console.WriteLine("  The first load takes about 20 seconds while the news feeds are fetched.");
        Console.WriteLine();
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            app.Logger.LogWarning(ex, "Couldn't open the browser; open {Url} yourself", url);
        }
    });
}

app.Run();

// Exposed for integration tests (WebApplicationFactory<Program>).
public partial class Program;
