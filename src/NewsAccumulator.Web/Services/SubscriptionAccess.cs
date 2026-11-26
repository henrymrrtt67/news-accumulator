using NewsAccumulator.Web.Models;

namespace NewsAccumulator.Web.Services;

/// <summary>The one rule for who can read the site.</summary>
public static class SubscriptionAccess
{
    public const string AdminRole = "Administrator";
    public const string SubscriberPolicy = "Subscriber";
    public const string AdminPolicy = "Admin";

    /// <summary>
    /// True when the reader may see the site: administrators always; otherwise free access granted by an admin, a
    /// paid-up subscription, or a short grace period while Stripe retries a failed renewal.
    /// </summary>
    public static bool HasAccess(AppUser user, bool isAdmin, DateTime nowUtc, SubscriptionOptions o) =>
        isAdmin || user.CompUntilUtc > nowUtc || SubscriptionCurrent(user, nowUtc, o);

    /// <summary>Whether the paid subscription itself still gives access (ignoring admin rights and free access).</summary>
    public static bool SubscriptionCurrent(AppUser user, DateTime nowUtc, SubscriptionOptions o)
    {
        return user.SubscriptionStatus switch
        {
            // A renewing subscription gets a little leeway past its period end while Stripe renews it.
            SubscriptionStatus.Active => user.PaidUntilUtc is { } until &&
                                         nowUtc < (user.CancelAtPeriodEnd ? until : until.AddHours(o.RenewalLeewayHours)),
            SubscriptionStatus.PastDue => user.PeriodStartUtc is { } start && nowUtc < start.AddDays(o.PastDueGraceDays),
            _ => false,
        };
    }
}
