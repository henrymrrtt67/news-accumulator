using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NewsAccumulator.Web.Data;
using NewsAccumulator.Web.Models;
using NewsAccumulator.Web.Services;

namespace NewsAccumulator.Tests;

/// <summary>A clock stuck at a set time.</summary>
public sealed class FixedClock(DateTime utc) : TimeProvider
{
    public DateTime Now { get; set; } = utc;
    public override DateTimeOffset GetUtcNow() => new(Now, TimeSpan.Zero);
}

/// <summary>Stands in for Stripe: subscriptions are whatever the test puts here.</summary>
public sealed class FakeGateway : IPaymentGateway
{
    public Dictionary<string, SubscriptionSnapshot> Subscriptions { get; } = [];
    public int Fetches { get; private set; }
    public bool Configured { get; set; } = true;

    public Task<SubscriptionSnapshot?> GetSubscriptionAsync(string subscriptionId, CancellationToken ct)
    {
        Fetches++;
        return Task.FromResult(Subscriptions.GetValueOrDefault(subscriptionId));
    }

    /// <summary>Where the last checkout would have sent the reader back to after paying.</summary>
    public string? LastSuccessUrl { get; private set; }

    public Task<string> CreateCheckoutAsync(AppUser user, SubscriptionPlan plan, string successUrl, string cancelUrl, CancellationToken ct)
    {
        LastSuccessUrl = successUrl;
        return Task.FromResult($"https://checkout.stripe.test/{plan.Key}");
    }

    public Task<string> CreatePortalAsync(string customerId, string returnUrl, CancellationToken ct) =>
        Task.FromResult("https://billing.stripe.test/portal");
}

public class SubscriptionAccessTests
{
    private static readonly DateTime Now = new(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc);
    private static readonly SubscriptionOptions Options = new() { PastDueGraceDays = 3, RenewalLeewayHours = 2 };

    private static AppUser Active(DateTime paidUntil, bool cancelling = false) => new()
    {
        SubscriptionStatus = SubscriptionStatus.Active, PaidUntilUtc = paidUntil, CancelAtPeriodEnd = cancelling,
    };

    [Fact]
    public void A_cancelled_subscription_stops_exactly_at_the_end_of_the_paid_period()
    {
        var user = Active(Now, cancelling: true);
        Assert.True(SubscriptionAccess.HasAccess(user, false, Now.AddSeconds(-1), Options));
        Assert.False(SubscriptionAccess.HasAccess(user, false, Now, Options));
    }

    [Fact]
    public void A_renewing_subscription_gets_a_little_leeway_for_stripe_to_renew_it()
    {
        var user = Active(Now);
        Assert.True(SubscriptionAccess.HasAccess(user, false, Now.AddHours(1), Options));
        Assert.False(SubscriptionAccess.HasAccess(user, false, Now.AddHours(2), Options));
    }

    [Fact]
    public void A_failed_renewal_keeps_access_for_the_grace_period_only()
    {
        var user = new AppUser { SubscriptionStatus = SubscriptionStatus.PastDue, PeriodStartUtc = Now, PaidUntilUtc = Now.AddDays(30) };
        Assert.True(SubscriptionAccess.HasAccess(user, false, Now.AddDays(3).AddSeconds(-1), Options));
        Assert.False(SubscriptionAccess.HasAccess(user, false, Now.AddDays(3), Options));
    }

    [Theory]
    [InlineData(SubscriptionStatus.None)]
    [InlineData(SubscriptionStatus.Cancelled)]
    [InlineData(SubscriptionStatus.Expired)]
    public void Ended_or_missing_subscriptions_give_no_access_even_with_a_future_date(SubscriptionStatus status)
    {
        var user = new AppUser { SubscriptionStatus = status, PaidUntilUtc = Now.AddDays(10) };
        Assert.False(SubscriptionAccess.HasAccess(user, false, Now, Options));
    }

    [Fact]
    public void Administrators_always_have_access()
    {
        Assert.True(SubscriptionAccess.HasAccess(new AppUser(), isAdmin: true, Now, Options));
    }

    [Fact]
    public void Free_access_from_an_admin_lasts_until_its_date()
    {
        var user = new AppUser { CompUntilUtc = Now.AddDays(1) };
        Assert.True(SubscriptionAccess.HasAccess(user, false, Now, Options));
        Assert.False(SubscriptionAccess.HasAccess(user, false, Now.AddDays(1), Options));
    }
}

public class SubscriptionSyncTests
{
    private static readonly DateTime Start = new(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc);

    private static readonly SubscriptionOptions Options = new()
    {
        Plans =
        [
            new() { Key = "fortnight", Name = "2 weeks", PriceAud = 2, PeriodDays = 14 },
            new() { Key = "month", Name = "1 month", PriceAud = 3, PeriodDays = 30 },
        ],
    };

    private static SubscriptionSnapshot Sub(string status, string id = "sub_1", bool cancelling = false, string lookup = "bullpen_month") =>
        new(id, "cus_1", status, lookup, Start, Start.AddMonths(1), cancelling, "user-1");

    [Theory]
    [InlineData("active", SubscriptionStatus.Active)]
    [InlineData("trialing", SubscriptionStatus.Active)]
    [InlineData("past_due", SubscriptionStatus.PastDue)]
    [InlineData("canceled", SubscriptionStatus.Cancelled)]
    [InlineData("unpaid", SubscriptionStatus.Expired)]
    [InlineData("incomplete_expired", SubscriptionStatus.Expired)]
    [InlineData("incomplete", SubscriptionStatus.None)]
    public void Maps_stripe_statuses(string stripe, SubscriptionStatus expected) =>
        Assert.Equal(expected, SubscriptionSync.MapStatus(stripe));

    [Fact]
    public void Copies_the_subscription_onto_the_account()
    {
        var user = new AppUser();
        Assert.True(SubscriptionSync.Apply(user, Sub("active"), Options));
        Assert.Equal(("sub_1", "cus_1", SubscriptionStatus.Active, "month", Start.AddMonths(1)),
            (user.StripeSubscriptionId, user.StripeCustomerId, user.SubscriptionStatus, user.Plan, user.PaidUntilUtc));
    }

    [Fact]
    public void Applying_the_same_state_twice_changes_nothing()
    {
        var user = new AppUser();
        SubscriptionSync.Apply(user, Sub("active"), Options);
        Assert.False(SubscriptionSync.Apply(user, Sub("active"), Options));
    }

    [Fact]
    public void Records_a_cancellation_at_period_end()
    {
        var user = new AppUser();
        SubscriptionSync.Apply(user, Sub("active"), Options);
        SubscriptionSync.Apply(user, Sub("active", cancelling: true), Options);
        Assert.True(user.CancelAtPeriodEnd);
        Assert.Equal(SubscriptionStatus.Active, user.SubscriptionStatus);
    }

    [Fact]
    public void Late_news_of_an_old_subscription_doesnt_overwrite_a_new_one()
    {
        var user = new AppUser();
        SubscriptionSync.Apply(user, Sub("active", id: "sub_new"), Options);
        Assert.False(SubscriptionSync.Apply(user, Sub("canceled", id: "sub_old"), Options));
        Assert.Equal(("sub_new", SubscriptionStatus.Active), (user.StripeSubscriptionId, user.SubscriptionStatus));
    }

    [Fact]
    public void Plan_comes_from_the_stripe_price_lookup_key()
    {
        var user = new AppUser();
        SubscriptionSync.Apply(user, Sub("active", lookup: "bullpen_fortnight"), Options);
        Assert.Equal("fortnight", user.Plan);
    }
}

public sealed class ExpiryCheckTests : IDisposable
{
    private static readonly DateTime Now = new(2026, 12, 1, 12, 0, 0, DateTimeKind.Utc);
    private readonly SqliteConnection _connection = new("Data Source=:memory:");
    private readonly AccountsDbContext _db;
    private readonly FakeGateway _stripe = new();
    private readonly SubscriptionUpdater _updater;

    public ExpiryCheckTests()
    {
        _connection.Open();
        _db = new AccountsDbContext(new DbContextOptionsBuilder<AccountsDbContext>().UseSqlite(_connection).Options);
        _db.Database.EnsureCreated();
        var options = new SubscriptionOptions { RenewalLeewayHours = 2, PastDueGraceDays = 3 };
        _updater = new SubscriptionUpdater(_db, _stripe, Options.Create(options), new FixedClock(Now), NullLogger<SubscriptionUpdater>.Instance);
    }

    public void Dispose()
    {
        _db.Dispose();
        _connection.Dispose();
    }

    private AppUser Add(string email, SubscriptionStatus status, DateTime? paidUntil, string? subId = null)
    {
        var user = new AppUser { UserName = email, Email = email, SubscriptionStatus = status, PaidUntilUtc = paidUntil, StripeSubscriptionId = subId };
        _db.Users.Add(user);
        _db.SaveChanges();
        return user;
    }

    [Fact]
    public async Task Marks_only_subscriptions_whose_paid_period_has_run_out()
    {
        var lapsed = Add("lapsed@x.test", SubscriptionStatus.Active, Now.AddHours(-3));
        var current = Add("current@x.test", SubscriptionStatus.Active, Now.AddDays(5));
        var withinLeeway = Add("renewing@x.test", SubscriptionStatus.Active, Now.AddHours(-1));
        var never = Add("never@x.test", SubscriptionStatus.None, null);

        Assert.Equal(1, await _updater.ExpireLapsedAsync(CancellationToken.None));

        Assert.Equal(SubscriptionStatus.Expired, lapsed.SubscriptionStatus);
        Assert.Equal(SubscriptionStatus.Active, current.SubscriptionStatus);
        Assert.Equal(SubscriptionStatus.Active, withinLeeway.SubscriptionStatus);
        Assert.Equal(SubscriptionStatus.None, never.SubscriptionStatus);
    }

    [Fact]
    public async Task Keeps_a_subscription_that_stripe_says_has_renewed()
    {
        // The renewal webhook was missed: Stripe has the new period, the account still has the old one.
        var user = Add("renewed@x.test", SubscriptionStatus.Active, Now.AddDays(-1), subId: "sub_r");
        _stripe.Subscriptions["sub_r"] = new("sub_r", "cus_r", "active", null, Now.AddDays(-1), Now.AddDays(29), false, null);

        Assert.Equal(0, await _updater.ExpireLapsedAsync(CancellationToken.None));
        Assert.Equal(SubscriptionStatus.Active, user.SubscriptionStatus);
        Assert.Equal(Now.AddDays(29), user.PaidUntilUtc);
    }

    [Fact]
    public async Task Expires_when_stripe_confirms_it_wasnt_paid()
    {
        var user = Add("unpaid@x.test", SubscriptionStatus.PastDue, Now.AddDays(20), subId: "sub_u");
        user.PeriodStartUtc = Now.AddDays(-10);
        _db.SaveChanges();
        _stripe.Subscriptions["sub_u"] = new("sub_u", "cus_u", "past_due", null, Now.AddDays(-10), Now.AddDays(20), false, null);

        Assert.Equal(1, await _updater.ExpireLapsedAsync(CancellationToken.None));
        Assert.Equal(SubscriptionStatus.Expired, user.SubscriptionStatus);
    }

    [Fact]
    public async Task Running_twice_expires_once()
    {
        Add("lapsed@x.test", SubscriptionStatus.Active, Now.AddDays(-2));
        Assert.Equal(1, await _updater.ExpireLapsedAsync(CancellationToken.None));
        Assert.Equal(0, await _updater.ExpireLapsedAsync(CancellationToken.None));
    }

    [Fact]
    public async Task A_webhook_refresh_finds_the_account_and_is_safe_to_repeat()
    {
        var user = Add("new@x.test", SubscriptionStatus.None, null);
        _stripe.Subscriptions["sub_w"] = new("sub_w", "cus_w", "active", null, Now, Now.AddDays(14), false, user.Id);

        Assert.True(await _updater.RefreshAsync("sub_w", null, null, CancellationToken.None));
        Assert.False(await _updater.RefreshAsync("sub_w", null, null, CancellationToken.None));
        Assert.Equal((SubscriptionStatus.Active, Now.AddDays(14)), (user.SubscriptionStatus, user.PaidUntilUtc));
    }
}
