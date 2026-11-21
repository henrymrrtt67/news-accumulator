using Microsoft.Extensions.Configuration;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using NewsAccumulator.Web.Data;
using NewsAccumulator.Web.Models;
using NewsAccumulator.Web.Services;

namespace NewsAccumulator.Tests;

public class WindowTests
{
    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private static readonly DateTime Now = new(2026, 11, 22, 0, 0, 0, DateTimeKind.Utc);

    [Fact]
    public async Task Slow_outlets_stay_on_the_site_longer()
    {
        var catalog = new SourceCatalog
        {
            Owners = [new OwnerGroup { Key = "o", Name = "Owner" }],
            Sources =
            [
                new SourceDefinition { Id = "daily", Name = "Daily", Owner = "o", Location = "Nationwide" },
                new SourceDefinition { Id = "weekly", Name = "Weekly", Owner = "o", Location = "Nationwide", WindowHours = 168 },
            ],
        };

        // One shared in-memory SQLite database for the test.
        using var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();
        var services = new ServiceCollection()
            .AddDbContext<NewsDbContext>(o => o.UseSqlite(connection))
            .BuildServiceProvider();
        using (var scope = services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<NewsDbContext>();
            db.Database.EnsureCreated();
            Article A(string source, string title, double hoursAgo) => new()
            {
                SourceId = source, Title = title, Url = $"https://example.com/{source}/{title.Replace(' ', '-')}",
                PublishedUtc = Now.AddHours(-hoursAgo), FirstSeenUtc = Now, LastSeenUtc = Now,
            };
            db.Articles.AddRange(
                A("daily", "Fresh harbour bridge closure", 2),
                A("daily", "Old council budget row", 100),      // past the 48-hour default
                A("weekly", "Long read on union history", 100),  // inside its 7-day window
                A("weekly", "Ancient essay on tram routes", 200)); // past even 7 days
            await db.SaveChangesAsync();
        }

        var stories = new StoryService(
            services.GetRequiredService<IServiceScopeFactory>(),
            Options.Create(catalog),
            Options.Create(new StoryOptions { WindowHours = 48 }),
            new FixedClock(Now));

        var titles = (await stories.GetAsync()).Stories.SelectMany(s => s.Articles).Select(a => a.Title).Order().ToArray();

        Assert.Equal(["Fresh harbour bridge closure", "Long read on union history"], titles);
        Assert.Equal(168, stories.WindowFor(catalog.Sources[1]));
        Assert.Equal(48, stories.WindowFor(catalog.Sources[0]));
    }

    [Fact]
    public void Location_check_rejects_bad_windows()
    {
        var catalog = new SourceCatalog
        {
            Owners = [new OwnerGroup { Key = "o", Name = "Owner" }],
            Sources =
            [
                new SourceDefinition { Id = "zero", Owner = "o", Location = "Nationwide", WindowHours = 0 },
                new SourceDefinition { Id = "long", Owner = "o", Location = "Nationwide", WindowHours = 1000 },
            ],
        };
        var errors = catalog.Validate(retentionHours: 14 * 24);
        Assert.Contains(errors, e => e.StartsWith("zero:") && e.Contains("must be positive"));
        Assert.Contains(errors, e => e.StartsWith("long:") && e.Contains("longer than articles are kept"));
    }

    [Theory]
    [InlineData("red-flag")]
    [InlineData("crikey")]
    [InlineData("the-mandarin")]
    public void Real_slow_outlets_get_a_week(string id)
    {
        var path = FindSources();
        var catalog = new ConfigurationBuilder().AddJsonFile(path).Build()
            .GetSection("SourceCatalog").Get<SourceCatalog>()!;
        Assert.Equal(168, catalog.FindSource(id)!.WindowHours);
        Assert.Null(catalog.FindSource("abc-top")!.WindowHours);
        Assert.Empty(catalog.Validate(retentionHours: 14 * 24));
    }

    private static string FindSources([System.Runtime.CompilerServices.CallerFilePath] string thisFile = "")
    {
        var dir = new DirectoryInfo(Path.GetDirectoryName(thisFile)!);
        while (!File.Exists(Path.Combine(dir!.FullName, "NewsAccumulator.slnx"))) dir = dir.Parent;
        return Path.Combine(dir.FullName, "src", "NewsAccumulator.Web", "sources.json");
    }
}
