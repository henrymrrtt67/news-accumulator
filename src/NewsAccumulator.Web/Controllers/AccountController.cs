using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using NewsAccumulator.Web.Models;
using NewsAccumulator.Web.Services;

namespace NewsAccumulator.Web.Controllers;

/// <summary>Registering, signing in and out, and the reader's account page (subscription, billing, password).</summary>
[Authorize]
[Route("account")]
public class AccountController(
    UserManager<AppUser> users,
    SignInManager<AppUser> signIn,
    IPaymentGateway payments,
    IOptions<SubscriptionOptions> options,
    TimeProvider clock,
    ILogger<AccountController> log) : Controller
{
    public sealed class RegisterForm
    {
        [Required, EmailAddress, StringLength(254)] public string Email { get; set; } = "";
        [Required, StringLength(200, MinimumLength = 10, ErrorMessage = "Use at least 10 characters.")]
        [DataType(DataType.Password)] public string Password { get; set; } = "";
        public string? ReturnUrl { get; set; }
    }

    public sealed class SignInForm
    {
        [Required, EmailAddress] public string Email { get; set; } = "";
        [Required, DataType(DataType.Password)] public string Password { get; set; } = "";
        public string? ReturnUrl { get; set; }
    }

    public sealed class ChangePasswordForm
    {
        [Required, DataType(DataType.Password)] public string CurrentPassword { get; set; } = "";
        [Required, StringLength(200, MinimumLength = 10, ErrorMessage = "Use at least 10 characters.")]
        [DataType(DataType.Password)] public string NewPassword { get; set; } = "";
    }

    public sealed record AccountPage(AppUser User, bool IsAdmin, bool HasAccess, SubscriptionPlan? Plan, bool PaymentsConfigured);

    [AllowAnonymous, HttpGet("register")]
    public IActionResult Register(string? returnUrl) => View(new RegisterForm { ReturnUrl = Local(returnUrl) });

    [AllowAnonymous, HttpPost("register")]
    public async Task<IActionResult> Register(RegisterForm form)
    {
        if (!ModelState.IsValid) return View(form);
        var user = new AppUser { UserName = form.Email, Email = form.Email, CreatedUtc = clock.GetUtcNow().UtcDateTime };
        var result = await users.CreateAsync(user, form.Password);
        if (!result.Succeeded)
        {
            foreach (var e in result.Errors)
                ModelState.AddModelError(e.Code is "DuplicateUserName" or "DuplicateEmail" ? nameof(form.Email) : "",
                    e.Code is "DuplicateUserName" or "DuplicateEmail" ? "There's already an account with this email. Sign in instead." : e.Description);
            return View(form);
        }
        log.LogInformation("New account {User}", user.Id);
        await signIn.SignInAsync(user, isPersistent: true);
        // New readers choose a plan next, then go where they were headed. Until subscriptions open, straight there.
        if (!options.Value.Open) return LocalRedirect(Local(form.ReturnUrl) ?? "/");
        return RedirectToAction(nameof(SubscribeController.Pricing), "Subscribe", new { returnUrl = form.ReturnUrl });
    }

    [AllowAnonymous, HttpGet("signin")]
    public IActionResult SignIn(string? returnUrl) => View(new SignInForm { ReturnUrl = Local(returnUrl) });

    [AllowAnonymous, HttpPost("signin")]
    public async Task<IActionResult> SignIn(SignInForm form)
    {
        if (!ModelState.IsValid) return View(form);
        var result = await signIn.PasswordSignInAsync(form.Email, form.Password, isPersistent: true, lockoutOnFailure: true);
        if (result.IsLockedOut)
        {
            ModelState.AddModelError("", "Too many attempts. Try again in 15 minutes.");
            return View(form);
        }
        if (!result.Succeeded)
        {
            ModelState.AddModelError("", "That email and password don't match an account.");
            return View(form);
        }
        return LocalRedirect(Local(form.ReturnUrl) ?? "/");
    }

    [HttpPost("signout")]
    public async Task<IActionResult> SignOutPost()
    {
        await signIn.SignOutAsync();
        return RedirectToAction(nameof(HomeController.Welcome), "Home");
    }

    [HttpGet("")]
    public async Task<IActionResult> Index()
    {
        var user = await users.GetUserAsync(User);
        if (user is null) return Challenge();
        var isAdmin = await users.IsInRoleAsync(user, SubscriptionAccess.AdminRole);
        return View(new AccountPage(user, isAdmin,
            SubscriptionAccess.HasAccess(user, isAdmin, clock.GetUtcNow().UtcDateTime, options.Value),
            options.Value.FindPlan(user.Plan), payments.Configured));
    }

    /// <summary>Opens Stripe's customer portal: cancel, switch plan, change card, see invoices.</summary>
    [HttpPost("billing")]
    public async Task<IActionResult> Billing(CancellationToken ct)
    {
        var user = await users.GetUserAsync(User);
        if (user?.StripeCustomerId is not { } customer || !payments.Configured) return RedirectToAction(nameof(Index));
        var url = await payments.CreatePortalAsync(customer, Url.Action(nameof(Index), "Account", null, Request.Scheme)!, ct);
        return Redirect(url);
    }

    [HttpPost("password")]
    public async Task<IActionResult> ChangePassword(ChangePasswordForm form)
    {
        var user = await users.GetUserAsync(User);
        if (user is null) return Challenge();
        if (!ModelState.IsValid)
        {
            TempData["PasswordError"] = string.Join(" ", ModelState.Values.SelectMany(v => v.Errors).Select(e => e.ErrorMessage));
            return RedirectToAction(nameof(Index));
        }
        var result = await users.ChangePasswordAsync(user, form.CurrentPassword, form.NewPassword);
        if (result.Succeeded)
        {
            await signIn.RefreshSignInAsync(user);
            TempData["Message"] = "Password changed.";
        }
        else
        {
            TempData["PasswordError"] = result.Errors.Any(e => e.Code == "PasswordMismatch")
                ? "Your current password isn't right."
                : string.Join(" ", result.Errors.Select(e => e.Description));
        }
        return RedirectToAction(nameof(Index));
    }

    private string? Local(string? url) => Url.IsLocalUrl(url) ? url : null;
}
