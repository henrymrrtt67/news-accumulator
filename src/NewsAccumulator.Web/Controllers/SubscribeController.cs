using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using NewsAccumulator.Web.Models;
using NewsAccumulator.Web.Services;

namespace NewsAccumulator.Web.Controllers;

/// <summary>The pricing page and Stripe Checkout.</summary>
public class SubscribeController(
    UserManager<AppUser> users,
    IPaymentGateway payments,
    IOptions<SubscriptionOptions> options,
    TimeProvider clock,
    ILogger<SubscribeController> log) : Controller
{
    public sealed record PricingPage(IReadOnlyList<SubscriptionPlan> Plans, bool SignedIn, bool HasAccess, bool Lapsed,
        bool PaymentsConfigured, string? ReturnUrl);

    /// <summary>
    /// The plans. Signed-in readers without access are sent here (AccessDeniedPath), with a note if their
    /// subscription has lapsed.
    /// </summary>
    [AllowAnonymous, HttpGet("pricing")]
    public async Task<IActionResult> Pricing(string? returnUrl)
    {
        var user = User.Identity?.IsAuthenticated == true ? await users.GetUserAsync(User) : null;
        var isAdmin = user is not null && await users.IsInRoleAsync(user, SubscriptionAccess.AdminRole);
        var hasAccess = user is not null && SubscriptionAccess.HasAccess(user, isAdmin, clock.GetUtcNow().UtcDateTime, options.Value);
        var lapsed = user is not null && !hasAccess && user.SubscriptionStatus is SubscriptionStatus.Expired
            or SubscriptionStatus.Cancelled or SubscriptionStatus.PastDue;
        return View(new PricingPage(options.Value.Plans, user is not null, hasAccess, lapsed,
            options.Value.Open && payments.Configured,
            Url.IsLocalUrl(returnUrl) ? returnUrl : null));
    }

    /// <summary>Starts Stripe Checkout for the plan. The account is updated when Stripe's webhook confirms payment.</summary>
    [Authorize, HttpPost("subscribe/{plan}")]
    public async Task<IActionResult> Checkout(string plan, CancellationToken ct)
    {
        var chosen = options.Value.FindPlan(plan);
        var user = await users.GetUserAsync(User);
        if (chosen is null || user is null) return RedirectToAction(nameof(Pricing));

        // Already subscribed: changing plan or cancelling happens in Stripe's portal, so there's never two at once.
        if (SubscriptionAccess.SubscriptionCurrent(user, clock.GetUtcNow().UtcDateTime, options.Value))
            return RedirectToAction(nameof(AccountController.Index), "Account");

        if (!options.Value.Open || !payments.Configured)
        {
            TempData["Error"] = "Subscriptions aren't open yet. Please try again soon.";
            return RedirectToAction(nameof(Pricing));
        }
        try
        {
            var url = await payments.CreateCheckoutAsync(user, chosen,
                successUrl: Url.Action(nameof(AccountController.Index), "Account", new { subscribed = 1 }, Request.Scheme)!,
                cancelUrl: Url.Action(nameof(Pricing), "Subscribe", null, Request.Scheme)!, ct);
            return Redirect(url);
        }
        catch (Exception e) when (e is Stripe.StripeException or InvalidOperationException)
        {
            log.LogError(e, "Couldn't start checkout for plan {Plan}", chosen.Key);
            TempData["Error"] = "Payment couldn't be started. Please try again in a minute.";
            return RedirectToAction(nameof(Pricing));
        }
    }
}
