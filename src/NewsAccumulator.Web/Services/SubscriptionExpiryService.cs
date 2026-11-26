using Microsoft.Extensions.Options;

namespace NewsAccumulator.Web.Services;

/// <summary>
/// The automated expiry check: every hour (Subscriptions:ExpiryCheckMinutes), marks readers whose paid period has
/// run out as Expired, after asking Stripe once more in case a renewal was missed.
/// Access itself never waits for this: the paywall compares dates on every request, so it stops on time even if
/// this service is down. The check keeps the stored status (shown to the reader and the admin) accurate.
/// </summary>
public sealed class SubscriptionExpiryService(
    IServiceScopeFactory scopes,
    IOptions<SubscriptionOptions> options,
    ILogger<SubscriptionExpiryService> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(Math.Max(1, options.Value.ExpiryCheckMinutes)));
        do
        {
            try
            {
                using var scope = scopes.CreateScope();
                var expired = await scope.ServiceProvider.GetRequiredService<SubscriptionUpdater>().ExpireLapsedAsync(stoppingToken);
                if (expired > 0) log.LogInformation("Expiry check: {Count} subscriptions expired", expired);
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                log.LogError(ex, "Expiry check failed");
            }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
