using Microsoft.EntityFrameworkCore;
using NewsAccumulator.Web.Models;

namespace NewsAccumulator.Web.Data;

public class NewsDbContext(DbContextOptions<NewsDbContext> options) : DbContext(options)
{
    public DbSet<Article> Articles => Set<Article>();
    public DbSet<FeedStatus> FeedStatuses => Set<FeedStatus>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<Article>(e =>
        {
            e.HasIndex(a => a.Url).IsUnique();
            e.HasIndex(a => a.PublishedUtc);
            e.HasIndex(a => a.SourceId);
            e.Property(a => a.Title).HasMaxLength(500);
            e.Property(a => a.Url).HasMaxLength(2000);
            e.Property(a => a.Summary).HasMaxLength(1000);
            e.Property(a => a.FeedTags).HasMaxLength(500).HasDefaultValue("");
        });

        b.Entity<FeedStatus>(e => e.HasKey(s => s.SourceId));
    }
}
