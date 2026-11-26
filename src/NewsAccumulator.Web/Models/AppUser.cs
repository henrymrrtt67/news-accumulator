using Microsoft.AspNetCore.Identity;

namespace NewsAccumulator.Web.Models;

/// <summary>Where a reader's subscription stands, as last reported by Stripe (or the expiry check).</summary>
public enum SubscriptionStatus
{
    /// <summary>Never subscribed, or checkout not finished.</summary>
    None,
    /// <summary>Paid up; renews automatically unless <see cref="AppUser.CancelAtPeriodEnd"/>.</summary>
    Active,
    /// <summary>A renewal payment failed and Stripe is retrying. Access continues for a short grace period.</summary>
    PastDue,
    /// <summary>The subscription has ended after the reader cancelled.</summary>
    Cancelled,
    /// <summary>The paid period ran out without a renewal (payment failed, or the expiry check found it lapsed).</summary>
    Expired,
}

/// <summary>A reader's account: sign-in details (from Identity) plus their subscription.</summary>
public class AppUser : IdentityUser
{
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;

    public string? StripeCustomerId { get; set; }
    public string? StripeSubscriptionId { get; set; }

    /// <summary>The plan's key from configuration ("fortnight", "month", "halfyear", "year").</summary>
    public string? Plan { get; set; }

    public SubscriptionStatus SubscriptionStatus { get; set; }

    /// <summary>Start of the current billing period: when a past-due grace period started counting.</summary>
    public DateTime? PeriodStartUtc { get; set; }

    /// <summary>End of the current paid period. Access stops after this unless the subscription renews.</summary>
    public DateTime? PaidUntilUtc { get; set; }

    /// <summary>The reader has cancelled: access continues to <see cref="PaidUntilUtc"/>, then stops.</summary>
    public bool CancelAtPeriodEnd { get; set; }

    /// <summary>Free access granted by an administrator, until this time.</summary>
    public DateTime? CompUntilUtc { get; set; }
}
