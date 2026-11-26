using Microsoft.Extensions.Options;
using NewsAccumulator.Web.Models;
using Stripe;
using Stripe.Checkout;

namespace NewsAccumulator.Web.Services;

/// <summary>What the app needs from the payment provider. Faked in tests.</summary>
public interface IPaymentGateway
{
    bool Configured { get; }

    /// <summary>The subscription's current state, or null if Stripe doesn't know it.</summary>
    Task<SubscriptionSnapshot?> GetSubscriptionAsync(string subscriptionId, CancellationToken ct);

    /// <summary>A Stripe Checkout page where the reader pays for the plan. Returns its URL.</summary>
    Task<string> CreateCheckoutAsync(AppUser user, SubscriptionPlan plan, string successUrl, string cancelUrl, CancellationToken ct);

    /// <summary>Stripe's customer portal, where the reader cancels, switches plan or changes card. Returns its URL.</summary>
    Task<string> CreatePortalAsync(string customerId, string returnUrl, CancellationToken ct);
}

/// <summary>Stripe, through its .NET library. Card details never reach this app: Stripe's hosted pages take them.</summary>
public sealed class StripeGateway(IOptions<SubscriptionOptions> options) : IPaymentGateway
{
    private StripeClient? _client;

    public bool Configured => options.Value.PaymentsConfigured;

    private StripeClient Client => _client ??= Configured
        ? new StripeClient(options.Value.StripeSecretKey)
        : throw new InvalidOperationException("Payments aren't set up: Subscriptions:StripeSecretKey is missing.");

    public async Task<SubscriptionSnapshot?> GetSubscriptionAsync(string subscriptionId, CancellationToken ct)
    {
        try
        {
            var sub = await new SubscriptionService(Client).GetAsync(subscriptionId,
                new SubscriptionGetOptions { Expand = ["items.data.price"] }, cancellationToken: ct);
            return ToSnapshot(sub);
        }
        catch (StripeException e) when (e.StripeError?.Code == "resource_missing")
        {
            return null;
        }
    }

    public static SubscriptionSnapshot ToSnapshot(Subscription sub)
    {
        // Since Stripe's 2025 API, billing periods are on the subscription's items.
        var item = sub.Items?.Data?.FirstOrDefault();
        sub.Metadata.TryGetValue(MetadataUserId, out var userId);
        return new SubscriptionSnapshot(
            sub.Id, sub.CustomerId, sub.Status, item?.Price?.LookupKey,
            item is null ? null : DateTime.SpecifyKind(item.CurrentPeriodStart, DateTimeKind.Utc),
            item is null ? null : DateTime.SpecifyKind(item.CurrentPeriodEnd, DateTimeKind.Utc),
            sub.CancelAtPeriodEnd, userId);
    }

    /// <summary>Metadata key on the Stripe subscription holding our user id, so its events find the account.</summary>
    public const string MetadataUserId = "user_id";

    public async Task<string> CreateCheckoutAsync(AppUser user, SubscriptionPlan plan, string successUrl, string cancelUrl, CancellationToken ct)
    {
        var prices = await new PriceService(Client).ListAsync(new PriceListOptions
        {
            LookupKeys = [plan.StripeLookupKey],
            Active = true,
        }, cancellationToken: ct);
        var price = prices.Data.FirstOrDefault()
                    ?? throw new InvalidOperationException($"No active Stripe price has the lookup key '{plan.StripeLookupKey}'.");

        var session = await new SessionService(Client).CreateAsync(new SessionCreateOptions
        {
            Mode = "subscription",
            LineItems = [new SessionLineItemOptions { Price = price.Id, Quantity = 1 }],
            ClientReferenceId = user.Id,
            // Reuse the reader's Stripe customer if they've paid before; otherwise Stripe creates one for this email.
            Customer = user.StripeCustomerId,
            CustomerEmail = user.StripeCustomerId is null ? user.Email : null,
            SubscriptionData = new SessionSubscriptionDataOptions
            {
                Metadata = new Dictionary<string, string> { [MetadataUserId] = user.Id },
            },
            SuccessUrl = successUrl,
            CancelUrl = cancelUrl,
        }, cancellationToken: ct);
        return session.Url;
    }

    public async Task<string> CreatePortalAsync(string customerId, string returnUrl, CancellationToken ct)
    {
        var session = await new Stripe.BillingPortal.SessionService(Client).CreateAsync(
            new Stripe.BillingPortal.SessionCreateOptions { Customer = customerId, ReturnUrl = returnUrl }, cancellationToken: ct);
        return session.Url;
    }
}
