using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using NewsAccumulator.Web.Services;
using Stripe;
using Stripe.Checkout;

namespace NewsAccumulator.Web.Controllers;

/// <summary>
/// Stripe tells us here when a reader pays, renews, cancels or a payment fails. Each event is checked against
/// Stripe's signature, then the subscription's latest state is fetched and saved to the account.
/// </summary>
[AllowAnonymous]
[IgnoreAntiforgeryToken]
public class StripeWebhookController(SubscriptionUpdater updater, IOptions<SubscriptionOptions> options, ILogger<StripeWebhookController> log) : Controller
{
    [HttpPost("stripe/webhook")]
    public async Task<IActionResult> Receive(CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(options.Value.StripeWebhookSecret)) return NotFound();

        var json = await new StreamReader(Request.Body).ReadToEndAsync(ct);
        Event stripeEvent;
        try
        {
            stripeEvent = EventUtility.ConstructEvent(json, Request.Headers["Stripe-Signature"], options.Value.StripeWebhookSecret,
                throwOnApiVersionMismatch: false);
        }
        catch (StripeException e)
        {
            log.LogWarning("Rejected a Stripe webhook: {Reason}", e.Message);
            return BadRequest();
        }

        // The subscription the event is about, and any account hints it carries.
        var (subscriptionId, userId, customerId) = stripeEvent.Data.Object switch
        {
            Session { Mode: "subscription" } s => (s.SubscriptionId, s.ClientReferenceId, s.CustomerId),
            Subscription sub => (sub.Id, sub.Metadata.GetValueOrDefault(StripeGateway.MetadataUserId), sub.CustomerId),
            Invoice inv => (inv.Parent?.SubscriptionDetails?.SubscriptionId, null, inv.CustomerId),
            _ => ((string?)null, (string?)null, (string?)null),
        };
        if (subscriptionId is null) return Ok(); // not about a subscription: nothing to do

        log.LogInformation("Stripe {Type} for subscription {Subscription}", stripeEvent.Type, subscriptionId);
        await updater.RefreshAsync(subscriptionId, userId, customerId, ct);
        return Ok();
    }
}
