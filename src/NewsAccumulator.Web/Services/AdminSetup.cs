using Microsoft.AspNetCore.Identity;
using NewsAccumulator.Web.Models;

namespace NewsAccumulator.Web.Services;

/// <summary>The "Admin" configuration section: the site owner's administrator account.</summary>
public sealed class AdminOptions
{
    /// <summary>The administrator's email. Set by environment variable (Admin__Email), so it isn't in the repo.</summary>
    public string? Email { get; set; }

    /// <summary>
    /// Password for the administrator account when it's first created (Admin__InitialPassword). Change it from the
    /// account page after signing in; it's ignored once the account exists.
    /// </summary>
    public string? InitialPassword { get; set; }
}

/// <summary>
/// Creates the administrator role, and the administrator's account on first start.
///
/// The account is created here, before the site takes requests, rather than by registering: there's no email
/// verification, so anyone could register the owner's email first. For the same reason an existing account with
/// that email that isn't already an administrator is not promoted.
/// </summary>
public static class AdminSetup
{
    public static async Task RunAsync(IServiceProvider services, AdminOptions o, ILogger log)
    {
        var roles = services.GetRequiredService<RoleManager<IdentityRole>>();
        if (!await roles.RoleExistsAsync(SubscriptionAccess.AdminRole))
            await roles.CreateAsync(new IdentityRole(SubscriptionAccess.AdminRole));

        if (string.IsNullOrWhiteSpace(o.Email)) return;
        var users = services.GetRequiredService<UserManager<AppUser>>();
        var existing = await users.FindByEmailAsync(o.Email);
        if (existing is not null)
        {
            if (!await users.IsInRoleAsync(existing, SubscriptionAccess.AdminRole))
                log.LogWarning("An account for the administrator email already exists but isn't an administrator. " +
                               "It wasn't promoted, since the email isn't verified; delete it or promote it from another admin account.");
            return;
        }
        if (string.IsNullOrWhiteSpace(o.InitialPassword))
        {
            log.LogWarning("Admin:Email is set but Admin:InitialPassword isn't, so the administrator account wasn't created.");
            return;
        }

        var admin = new AppUser { UserName = o.Email, Email = o.Email, EmailConfirmed = true };
        var created = await users.CreateAsync(admin, o.InitialPassword);
        if (!created.Succeeded)
        {
            log.LogError("Couldn't create the administrator account: {Errors}", string.Join("; ", created.Errors.Select(e => e.Description)));
            return;
        }
        await users.AddToRoleAsync(admin, SubscriptionAccess.AdminRole);
        log.LogInformation("Created the administrator account. Sign in and change its password from the account page.");
    }
}
