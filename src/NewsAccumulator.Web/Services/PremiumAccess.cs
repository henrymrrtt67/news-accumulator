using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;

namespace NewsAccumulator.Web.Services;

/// <summary>
/// Freemium: the news is free; subscribers (and administrators) also get Bullpen's own analysis: coverage-gap
/// reports, the owner filter and search back 14 days. This answers "is this reader a subscriber?" for pages that
/// show a free version to everyone else.
/// </summary>
public sealed class PremiumAccess(IAuthorizationService authorization)
{
    public async Task<bool> IsSubscriberAsync(ClaimsPrincipal user) =>
        user.Identity?.IsAuthenticated == true
        && (await authorization.AuthorizeAsync(user, SubscriptionAccess.SubscriberPolicy)).Succeeded;
}
