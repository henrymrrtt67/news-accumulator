using NewsAccumulator.Web.Models;

namespace NewsAccumulator.Web.Services;

/// <summary>A Stripe subscription reduced to what we store. Built from Stripe's data, so the rules below test without Stripe.</summary>
public sealed record SubscriptionSnapshot(
    string Id,
    string? CustomerId,
    string Status,
    string? PriceLookupKey,
    DateTime? PeriodStartUtc,
    DateTime? PeriodEndUtc,
    bool CancelAtPeriodEnd,
    string? UserId);

/// <summary>Copies a Stripe subscription's state onto an account.</summary>
public static class SubscriptionSync
{
    /// <summary>Stripe's subscription status as ours.</summary>
    public static SubscriptionStatus MapStatus(string stripeStatus) => stripeStatus switch
    {
        "active" or "trialing" => SubscriptionStatus.Active,
        "past_due" => SubscriptionStatus.PastDue,
        "canceled" => SubscriptionStatus.Cancelled,
        "unpaid" or "incomplete_expired" => SubscriptionStatus.Expired,
        _ => SubscriptionStatus.None, // incomplete (checkout not paid yet), paused
    };

    /// <summary>
    /// Applies the subscription to the account. Applying the same state twice changes nothing, so repeated or
    /// re-sent webhooks are harmless. Returns whether anything changed.
    /// </summary>
    public static bool Apply(AppUser user, SubscriptionSnapshot s, SubscriptionOptions options)
    {
        var status = MapStatus(s.Status);

        // A reader who resubscribed has a new subscription; late news about their old, finished one mustn't
        // overwrite it.
        var current = user.StripeSubscriptionId;
        if (current is not null && current != s.Id
            && user.SubscriptionStatus is SubscriptionStatus.Active or SubscriptionStatus.PastDue
            && status is not (SubscriptionStatus.Active or SubscriptionStatus.PastDue))
            return false;

        var before = (user.StripeSubscriptionId, user.StripeCustomerId, user.SubscriptionStatus, user.Plan,
                      user.PeriodStartUtc, user.PaidUntilUtc, user.CancelAtPeriodEnd);

        user.StripeSubscriptionId = s.Id;
        if (s.CustomerId is not null) user.StripeCustomerId = s.CustomerId;
        user.SubscriptionStatus = status;
        if (options.PlanForLookupKey(s.PriceLookupKey) is { } plan) user.Plan = plan.Key;
        if (s.PeriodStartUtc is not null) user.PeriodStartUtc = s.PeriodStartUtc;
        if (s.PeriodEndUtc is not null) user.PaidUntilUtc = s.PeriodEndUtc;
        user.CancelAtPeriodEnd = s.CancelAtPeriodEnd;

        return before != (user.StripeSubscriptionId, user.StripeCustomerId, user.SubscriptionStatus, user.Plan,
                          user.PeriodStartUtc, user.PaidUntilUtc, user.CancelAtPeriodEnd);
    }
}
