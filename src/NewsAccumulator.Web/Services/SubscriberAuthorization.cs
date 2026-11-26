using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;
using NewsAccumulator.Web.Models;

namespace NewsAccumulator.Web.Services;

/// <summary>The "Subscriber" policy's requirement: the signed-in reader currently has access.</summary>
public sealed class SubscriberRequirement : IAuthorizationRequirement;

/// <summary>
/// Checks the reader's account on every request (not their sign-in cookie), so access stops the moment a
/// subscription runs out, is cancelled or is revoked, even for someone already signed in.
/// </summary>
public sealed class SubscriberHandler(UserManager<AppUser> users, IOptions<SubscriptionOptions> options, TimeProvider clock)
    : AuthorizationHandler<SubscriberRequirement>
{
    protected override async Task HandleRequirementAsync(AuthorizationHandlerContext context, SubscriberRequirement requirement)
    {
        if (await users.GetUserAsync(context.User) is not { } user) return;
        var isAdmin = await users.IsInRoleAsync(user, SubscriptionAccess.AdminRole);
        if (SubscriptionAccess.HasAccess(user, isAdmin, clock.GetUtcNow().UtcDateTime, options.Value))
            context.Succeed(requirement);
    }
}

/// <summary>The "Admin" policy's requirement, also checked against the account rather than the cookie.</summary>
public sealed class AdminRequirement : IAuthorizationRequirement;

public sealed class AdminHandler(UserManager<AppUser> users) : AuthorizationHandler<AdminRequirement>
{
    protected override async Task HandleRequirementAsync(AuthorizationHandlerContext context, AdminRequirement requirement)
    {
        if (await users.GetUserAsync(context.User) is { } user && await users.IsInRoleAsync(user, SubscriptionAccess.AdminRole))
            context.Succeed(requirement);
    }
}
