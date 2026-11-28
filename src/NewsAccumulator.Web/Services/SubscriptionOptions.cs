namespace NewsAccumulator.Web.Services;

/// <summary>The "Subscriptions" configuration section: plans, Stripe keys and grace periods.</summary>
public sealed class SubscriptionOptions
{
    /// <summary>
    /// Whether subscriptions are on sale. While false (the default), the subscriber features are free for everyone,
    /// and every plan, price and "Subscribe" prompt is hidden and checkout is refused, even if Stripe keys are set.
    /// </summary>
    public bool Open { get; set; }

    /// <summary>Stripe secret key (sk_test_… or sk_live_…). Set by environment variable only, never in a file.</summary>
    public string? StripeSecretKey { get; set; }

    /// <summary>Signing secret of the Stripe webhook endpoint (whsec_…). Environment variable only.</summary>
    public string? StripeWebhookSecret { get; set; }

    /// <summary>How long a reader keeps access after a renewal payment fails, while Stripe retries it.</summary>
    public int PastDueGraceDays { get; set; } = 3;

    /// <summary>
    /// Extra time after a renewing subscription's period ends before access stops, covering the minutes Stripe takes
    /// to renew it and tell us. Not applied to cancelled subscriptions.
    /// </summary>
    public int RenewalLeewayHours { get; set; } = 2;

    /// <summary>How often the expiry check runs.</summary>
    public int ExpiryCheckMinutes { get; set; } = 60;

    public List<SubscriptionPlan> Plans { get; set; } = [];

    public bool PaymentsConfigured => !string.IsNullOrWhiteSpace(StripeSecretKey);

    public SubscriptionPlan? FindPlan(string? key) =>
        Plans.FirstOrDefault(p => p.Key.Equals(key, StringComparison.OrdinalIgnoreCase));

    /// <summary>The plan a Stripe price belongs to, matched by the price's lookup key.</summary>
    public SubscriptionPlan? PlanForLookupKey(string? lookupKey) =>
        lookupKey is null ? null : Plans.FirstOrDefault(p => p.StripeLookupKey.Equals(lookupKey, StringComparison.OrdinalIgnoreCase));

    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        if (Plans.Count == 0) errors.Add("Subscriptions:Plans is empty.");
        foreach (var p in Plans)
        {
            if (string.IsNullOrWhiteSpace(p.Key)) errors.Add("A subscription plan has no Key.");
            if (p.PriceAud <= 0) errors.Add($"Plan {p.Key}: PriceAud must be positive.");
            if (p.PeriodDays <= 0) errors.Add($"Plan {p.Key}: PeriodDays must be positive.");
        }
        foreach (var dup in Plans.GroupBy(p => p.Key, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1))
            errors.Add($"Subscription plan key '{dup.Key}' is used more than once.");
        if (PastDueGraceDays < 0) errors.Add("Subscriptions:PastDueGraceDays can't be negative.");
        return errors;
    }
}

public sealed class SubscriptionPlan
{
    /// <summary>Short id used in URLs and stored on the account, e.g. "month".</summary>
    public string Key { get; set; } = "";

    /// <summary>Shown to readers, e.g. "1 month".</summary>
    public string Name { get; set; } = "";

    /// <summary>Price shown on the pricing page. Must match the price set up in Stripe, which is what's charged.</summary>
    public decimal PriceAud { get; set; }

    /// <summary>Length of one billing period in days, for the per-week figure on the pricing page.</summary>
    public int PeriodDays { get; set; }

    /// <summary>The Stripe price's lookup key. Defaults to "bullpen_" + Key.</summary>
    public string? LookupKey { get; set; }

    public string StripeLookupKey => string.IsNullOrWhiteSpace(LookupKey) ? $"bullpen_{Key}" : LookupKey;

    public decimal PerWeek => Math.Round(PriceAud / PeriodDays * 7, 2);
}
