using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Options;

namespace NewsAccumulator.Web.Services;

/// <summary>
/// Freemium: the news is free; subscribers (and administrators) also get Bullpen's own analysis: coverage-gap
/// reports, the owner filter and search back 14 days. This answers "is this reader a subscriber?" for pages that
/// show a free version to everyone else. While subscriptions aren't open (<see cref="SubscriptionOptions.Open"/>),
/// everyone gets those features, so the pages show no subscription prompts.
/// </summary>
public sealed class PremiumAccess(IAuthorizationService authorization, IOptions<SubscriptionOptions> options)
{
    public async Task<bool> IsSubscriberAsync(ClaimsPrincipal user) =>
        !options.Value.Open
        || (user.Identity?.IsAuthenticated == true
            && (await authorization.AuthorizeAsync(user, SubscriptionAccess.SubscriberPolicy)).Succeeded);
}
