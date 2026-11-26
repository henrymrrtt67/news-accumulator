using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using NewsAccumulator.Web.Models;

namespace NewsAccumulator.Web.Data;

/// <summary>
/// Readers' accounts and subscriptions. Kept in its own database file (db/accounts.db), apart from the news cache,
/// so personal data stays separate and the news database can still be deleted safely.
/// </summary>
public class AccountsDbContext(DbContextOptions<AccountsDbContext> options) : IdentityDbContext<AppUser>(options)
{
    protected override void OnModelCreating(ModelBuilder b)
    {
        base.OnModelCreating(b);
        b.Entity<AppUser>(e =>
        {
            e.HasIndex(u => u.StripeCustomerId);
            e.HasIndex(u => u.StripeSubscriptionId);
            e.Property(u => u.SubscriptionStatus).HasConversion<string>().HasMaxLength(20);
            e.Property(u => u.Plan).HasMaxLength(40);
            e.Property(u => u.StripeCustomerId).HasMaxLength(100);
            e.Property(u => u.StripeSubscriptionId).HasMaxLength(100);
        });
    }
}
