using System.Security.Cryptography;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using NewsAccumulator.Web.Models;
using NewsAccumulator.Web.Services;

namespace NewsAccumulator.Web.Controllers;

/// <summary>Administrators only: every account, its subscription, and free access, passwords and admin rights.</summary>
[Authorize(Policy = SubscriptionAccess.AdminPolicy)]
[Route("admin")]
public class AdminController(
    UserManager<AppUser> users,
    IOptions<SubscriptionOptions> options,
    TimeProvider clock,
    ILogger<AdminController> log) : Controller
{
    public sealed record UserRow(AppUser User, bool IsAdmin, bool HasAccess);
    public sealed record AdminPage(IReadOnlyList<UserRow> Users, string? Status, IReadOnlyDictionary<string, int> ActiveByPlan,
        IReadOnlyList<SubscriptionPlan> Plans, string? CurrentUserId);

    [HttpGet("")]
    public async Task<IActionResult> Index(string? status)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var admins = (await users.GetUsersInRoleAsync(SubscriptionAccess.AdminRole)).Select(u => u.Id).ToHashSet();
        var all = await users.Users.OrderByDescending(u => u.CreatedUtc).ToListAsync();
        var rows = all.Select(u => new UserRow(u, admins.Contains(u.Id), SubscriptionAccess.HasAccess(u, admins.Contains(u.Id), now, options.Value))).ToList();

        var shown = status switch
        {
            "access" => rows.Where(r => r.HasAccess),
            "noaccess" => rows.Where(r => !r.HasAccess),
            "free" => rows.Where(r => r.User.CompUntilUtc > now),
            "admin" => rows.Where(r => r.IsAdmin),
            _ when Enum.TryParse<SubscriptionStatus>(status, true, out var s) => rows.Where(r => r.User.SubscriptionStatus == s),
            _ => rows,
        };
        var activeByPlan = rows.Where(r => SubscriptionAccess.SubscriptionCurrent(r.User, now, options.Value) && r.User.Plan is not null)
            .GroupBy(r => r.User.Plan!).ToDictionary(g => g.Key, g => g.Count());
        return View(new AdminPage(shown.ToList(), status, activeByPlan, options.Value.Plans, users.GetUserId(User)));
    }

    /// <summary>Free access for a number of days from now (or from the end of existing free access).</summary>
    [HttpPost("users/{id}/free")]
    public async Task<IActionResult> GrantFree(string id, int days)
    {
        if (await users.FindByIdAsync(id) is not { } user || days is < 1 or > 3660) return RedirectToAction(nameof(Index));
        var now = clock.GetUtcNow().UtcDateTime;
        user.CompUntilUtc = (user.CompUntilUtc > now ? user.CompUntilUtc.Value : now).AddDays(days);
        await users.UpdateAsync(user);
        log.LogInformation("Admin {Admin} gave {User} free access until {Until:u}", users.GetUserId(User), user.Id, user.CompUntilUtc);
        TempData["Message"] = $"{user.Email} has free access until {user.CompUntilUtc:d MMM yyyy}.";
        return RedirectToAction(nameof(Index));
    }

    [HttpPost("users/{id}/free/revoke")]
    public async Task<IActionResult> RevokeFree(string id)
    {
        if (await users.FindByIdAsync(id) is not { } user) return RedirectToAction(nameof(Index));
        user.CompUntilUtc = null;
        await users.UpdateAsync(user);
        log.LogInformation("Admin {Admin} removed {User}'s free access", users.GetUserId(User), user.Id);
        TempData["Message"] = $"Removed {user.Email}'s free access.";
        return RedirectToAction(nameof(Index));
    }

    /// <summary>Sets a random temporary password, shown once to the admin to pass on. The reader changes it from their account page.</summary>
    [HttpPost("users/{id}/password")]
    public async Task<IActionResult> ResetPassword(string id)
    {
        if (await users.FindByIdAsync(id) is not { } user) return RedirectToAction(nameof(Index));
        var temporary = TemporaryPassword();
        var token = await users.GeneratePasswordResetTokenAsync(user);
        var result = await users.ResetPasswordAsync(user, token, temporary);
        if (result.Succeeded)
        {
            await users.SetLockoutEndDateAsync(user, null);
            log.LogInformation("Admin {Admin} reset {User}'s password", users.GetUserId(User), user.Id);
            TempData["Message"] = $"Temporary password for {user.Email}: {temporary}  (shown once; ask them to change it from their account page)";
        }
        else TempData["Error"] = string.Join(" ", result.Errors.Select(e => e.Description));
        return RedirectToAction(nameof(Index));
    }

    [HttpPost("users/{id}/admin")]
    public async Task<IActionResult> SetAdmin(string id, bool admin)
    {
        if (await users.FindByIdAsync(id) is not { } user) return RedirectToAction(nameof(Index));
        if (!admin && user.Id == users.GetUserId(User))
        {
            TempData["Error"] = "You can't remove your own administrator rights.";
            return RedirectToAction(nameof(Index));
        }
        var isAdmin = await users.IsInRoleAsync(user, SubscriptionAccess.AdminRole);
        if (admin && !isAdmin) await users.AddToRoleAsync(user, SubscriptionAccess.AdminRole);
        if (!admin && isAdmin) await users.RemoveFromRoleAsync(user, SubscriptionAccess.AdminRole);
        log.LogInformation("Admin {Admin} set {User} administrator = {Value}", users.GetUserId(User), user.Id, admin);
        TempData["Message"] = admin ? $"{user.Email} is now an administrator." : $"{user.Email} is no longer an administrator.";
        return RedirectToAction(nameof(Index));
    }

    private static string TemporaryPassword()
    {
        const string alphabet = "abcdefghjkmnpqrstuvwxyzABCDEFGHJKMNPQRSTUVWXYZ23456789"; // no look-alikes (l, 1, O, 0)
        return string.Concat(Enumerable.Range(0, 14).Select(_ => alphabet[RandomNumberGenerator.GetInt32(alphabet.Length)]));
    }
}
