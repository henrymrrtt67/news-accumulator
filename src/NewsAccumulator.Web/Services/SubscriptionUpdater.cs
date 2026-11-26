using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using NewsAccumulator.Web.Data;
using NewsAccumulator.Web.Models;

namespace NewsAccumulator.Web.Services;

/// <summary>
/// Keeps accounts in step with Stripe: applies subscription changes reported by webhooks, and finds subscriptions
/// whose paid period has run out (the expiry check).
/// </summary>
public sealed class SubscriptionUpdater(
    AccountsDbContext db,
    IPaymentGateway gateway,
    IOptions<SubscriptionOptions> options,
    TimeProvider clock,
    ILogger<SubscriptionUpdater> log)
{
    /// <summary>
    /// Fetches the subscription's current state from Stripe and applies it to its account. Always reads the latest
    /// state rather than trusting the event, so events arriving late or out of order can't roll an account back.
    /// </summary>
    public async Task<bool> RefreshAsync(string subscriptionId, string? userIdHint, string? customerIdHint, CancellationToken ct)
    {
        var snapshot = await gateway.GetSubscriptionAsync(subscriptionId, ct);
        if (snapshot is null)
        {
            log.LogWarning("Stripe has no subscription {Subscription}", subscriptionId);
            return false;
        }
        var user = await FindUserAsync(snapshot.UserId ?? userIdHint, subscriptionId, snapshot.CustomerId ?? customerIdHint, ct);
        if (user is null)
        {
            log.LogWarning("No account for Stripe subscription {Subscription}", subscriptionId);
            return false;
        }
        if (!SubscriptionSync.Apply(user, snapshot, options.Value)) return false;
        await db.SaveChangesAsync(ct);
        log.LogInformation("Subscription {Subscription} for user {User}: {Status} until {Until:u}",
            subscriptionId, user.Id, user.SubscriptionStatus, user.PaidUntilUtc);
        return true;
    }

    private async Task<AppUser?> FindUserAsync(string? userId, string subscriptionId, string? customerId, CancellationToken ct) =>
        (userId is null ? null : await db.Users.FirstOrDefaultAsync(u => u.Id == userId, ct))
        ?? await db.Users.FirstOrDefaultAsync(u => u.StripeSubscriptionId == subscriptionId, ct)
        ?? (customerId is null ? null : await db.Users.FirstOrDefaultAsync(u => u.StripeCustomerId == customerId, ct));

    /// <summary>
    /// The expiry check. Finds readers still marked as subscribed whose access has run out, asks Stripe once more in
    /// case a renewal was missed, and marks the rest Expired. Returns how many were expired.
    /// </summary>
    public async Task<int> ExpireLapsedAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var o = options.Value;
        var candidates = await db.Users
            .Where(u => u.SubscriptionStatus == SubscriptionStatus.Active || u.SubscriptionStatus == SubscriptionStatus.PastDue)
            .ToListAsync(ct);
        var adminIds = (await db.UserRoles.Join(db.Roles.Where(r => r.Name == SubscriptionAccess.AdminRole), ur => ur.RoleId, r => r.Id, (ur, _) => ur.UserId)
            .ToListAsync(ct)).ToHashSet();

        var expired = 0;
        foreach (var user in candidates)
        {
            if (SubscriptionAccess.SubscriptionCurrent(user, now, o)) continue;

            if (gateway.Configured && user.StripeSubscriptionId is { } subId)
            {
                try
                {
                    if (await gateway.GetSubscriptionAsync(subId, ct) is { } latest && SubscriptionSync.Apply(user, latest, o)
                        && SubscriptionAccess.SubscriptionCurrent(user, now, o))
                    {
                        await db.SaveChangesAsync(ct);
                        log.LogInformation("Expiry check: {User}'s subscription had renewed (missed webhook); now until {Until:u}", user.Id, user.PaidUntilUtc);
                        continue;
                    }
                }
                catch (Exception e) when (e is not OperationCanceledException)
                {
                    // Stripe unreachable: still expire. Access already stops by date, and a later webhook restores it.
                    log.LogWarning(e, "Expiry check couldn't reach Stripe for {User}", user.Id);
                }
            }

            user.SubscriptionStatus = SubscriptionStatus.Expired;
            expired++;
            log.LogInformation("Expiry check: {User}'s subscription expired (paid until {Until:u}){Admin}",
                user.Id, user.PaidUntilUtc, adminIds.Contains(user.Id) ? " (administrator: still has access)" : "");
        }
        if (expired > 0) await db.SaveChangesAsync(ct);
        return expired;
    }
}
