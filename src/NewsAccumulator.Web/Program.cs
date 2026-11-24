using System.Net;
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
builder.Services.AddControllersWithViews();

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
}

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/error");
    app.UseHsts();
}

app.UseStatusCodePagesWithReExecute("/error", "?code={0}");
app.UseRouting();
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
        Console.WriteLine($"  News Accumulator is running at {url}");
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
