using System.Net;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using NewsAccumulator.Web.Data;
using NewsAccumulator.Web.Models;
using NewsAccumulator.Web.Services;

var builder = WebApplication.CreateBuilder(args);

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
    })
    .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
    {
        AutomaticDecompression = DecompressionMethods.All,
        PooledConnectionLifetime = TimeSpan.FromMinutes(10),
    });

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<StoryService>();
builder.Services.AddHostedService<FeedPollingService>();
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

app.Run();

// Exposed for integration tests (WebApplicationFactory<Program>).
public partial class Program;
