using KiraTakip.Infrastructure;
using KiraTakip.Infrastructure.Exceptions;
using KiraTakip.Web.Feedback;
using KiraTakip.Web.Filters;
using KiraTakip.Models;
using KiraTakip.Models.Dtos;
using KiraTakip.Models.Dtos.Invitation;
using KiraTakip.Models.Dtos.PasswordReset;
using KiraTakip.Models.Dtos.Tenant;
using KiraTakip.Models.Enums;
using KiraTakip.Auditing;
using KiraTakip.Web.Models.ViewModels;
using KiraTakip.Services.Interfaces.Auditing;
using KiraTakip.Services.Interfaces.Identity;
using KiraTakip.Services.Interfaces.Tenants;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;

namespace KiraTakip.Web.Controllers;

public class AccountController(
    SignInManager<ApplicationUser> signInManager,
    UserManager<ApplicationUser> userManager,
    IAuditService auditService,
    IInvitationService invitationService,
    IPasswordResetService passwordResetService,
    ITenantService tenantService) : Controller
{
    [HttpGet]
    [AllowAnonymous]
    public IActionResult Login(string? returnUrl = null)
    {
        if (User.Identity?.IsAuthenticated == true)
            return RedirectToAction(nameof(HomeController.Index), "Home");

        ViewBag.ReturnUrl = returnUrl;
        return View(new LoginViewModel());
    }

    [HttpPost]
    [AllowAnonymous]
    [ValidateAntiForgeryToken]
    [SuppressAutomaticSuccessFeedback]
    public async Task<IActionResult> Login(LoginViewModel model, string? returnUrl = null)
    {
        ViewBag.ReturnUrl = returnUrl;

        if (!ModelState.IsValid)
            return View(model);

        var user = await userManager.FindByEmailAsync(model.Email);
        if (user != null && !user.IsActive)
        {
            ModelState.AddModelError(string.Empty, "Hesabınız pasif durumdadır. Lütfen yöneticinizle iletişime geçin.");
            await auditService.LogAsync(AuditEventTypes.UserLoginFailed, AuditEntityTypes.ApplicationUser, user.Id,
                AuditDetails.Serialize(new { reason = "Pasif hesap" }));
            return View(model);
        }

        // Kiracı kullanıcısı → bağlı kiracının aktif olup olmadığını kontrol et
        if (user != null && user.UserType == UserType.Tenant && user.TenantId.HasValue)
        {
            var tenantInactive = await tenantService.IsInactiveAsync(
                new CheckTenantInactiveInput(user.TenantId.Value));
            if (tenantInactive)
            {
                ModelState.AddModelError(string.Empty, "Firmanızın hesabı pasif durumdadır. Lütfen yöneticinizle iletişime geçin.");
                await auditService.LogAsync(AuditEventTypes.UserLoginFailed, AuditEntityTypes.ApplicationUser, user.Id,
                    AuditDetails.Serialize(new { reason = "Pasif kiracı" }));
                return View(model);
            }
        }

        var result = await signInManager.PasswordSignInAsync(
            model.Email, model.Password, model.RememberMe, lockoutOnFailure: true);

        if (result.Succeeded)
        {
            await auditService.LogAsync(AuditEventTypes.UserLoginSuccess, AuditEntityTypes.ApplicationUser, user?.Id);
            if (!string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl))
                return Redirect(returnUrl);
            // Kiracı kullanıcıları kendi paneline yönlendirilir
            if (user?.UserType == UserType.Tenant)
                return RedirectToAction(nameof(TenantPanelController.Index), "TenantPanel");
            return RedirectToAction(nameof(HomeController.Index), "Home");
        }

        if (result.IsLockedOut)
        {
            if (user != null)
                await auditService.LogAsync(AuditEventTypes.UserLockedOut, AuditEntityTypes.ApplicationUser, user.Id);
            ModelState.AddModelError(string.Empty, "Hesabınız çok fazla başarısız giriş denemesi nedeniyle geçici olarak kilitlendi. Lütfen birkaç dakika sonra tekrar deneyin.");
            return View(model);
        }

        await auditService.LogAsync(AuditEventTypes.UserLoginFailed, AuditEntityTypes.ApplicationUser, user?.Id);
        ModelState.AddModelError(string.Empty, "Geçersiz e-posta veya şifre.");
        return View(model);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [SuppressAutomaticSuccessFeedback]
    public async Task<IActionResult> Logout()
    {
        var userId = userManager.GetUserId(User);
        await signInManager.SignOutAsync();
        await auditService.LogAsync(AuditEventTypes.UserLogout, AuditEntityTypes.ApplicationUser, userId);
        return RedirectToAction(nameof(Login));
    }

    [HttpGet]
    [Authorize]
    public IActionResult ChangePassword() => View(new ChangePasswordViewModel());

    [HttpPost]
    [Authorize]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ChangePassword(ChangePasswordViewModel model)
    {
        if (!ModelState.IsValid) return View(model);

        var user = await userManager.GetUserAsync(User);
        if (user == null) return RedirectToAction(nameof(Login));

        var result = await userManager.ChangePasswordAsync(user, model.CurrentPassword, model.NewPassword);
        if (!result.Succeeded)
        {
            foreach (var e in result.Errors)
                ModelState.AddModelError(string.Empty, e.Description);
            return View(model);
        }

        await signInManager.RefreshSignInAsync(user);
        await auditService.LogAsync(AuditEventTypes.UserPasswordChanged, AuditEntityTypes.ApplicationUser, user.Id);
        return RedirectToAction(nameof(ChangePassword));
    }

    [AllowAnonymous]
    public IActionResult AccessDenied()
    {
        return View();
    }

    [HttpGet]
    [AllowAnonymous]
    public async Task<IActionResult> Invite(string token)
    {
        var check = await invitationService.ValidateAsync(new ValidateInvitationInput(token));
        if (check.Failure == InvitationTokenFailure.MissingToken)
            return BadRequest();

        if (!check.Success || check.Preview == null)
            return InviteError(check.Error);

        var model = new InviteAcceptViewModel
        {
            Token = token,
            Email = check.Preview.Email,
            FullName = check.Preview.FullName ?? string.Empty
        };
        return View(model);
    }

    [HttpPost]
    [AllowAnonymous]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Invite(InviteAcceptViewModel model)
    {
        if (!ModelState.IsValid)
            return View(model);

        AcceptInvitationResult result;
        try
        {
            result = await invitationService.AcceptAsync(
                new AcceptInput(model.Token, model.FullName, model.Password, model.PasswordConfirm));
        }
        catch (BusinessValidationException ex) when (ex.Field is nameof(InviteAcceptViewModel.FullName)
            or nameof(InviteAcceptViewModel.PasswordConfirm))
        {
            ModelState.AddModelError(ex.Field, ex.Message);
            return View(model);
        }
        catch (BusinessException ex)
        {
            ModelState.AddModelError(string.Empty, ex.Message);
            return View(model);
        }

        if (!result.Success || result.UserId == null)
            return InviteError(result.Error);

        var user = await userManager.FindByIdAsync(result.UserId);
        if (user == null)
            return InviteError("Hesabınız oluşturuldu ancak oturum açılamadı. Lütfen giriş yapın.");

        await signInManager.SignInAsync(user, isPersistent: false);
        if (result.UserType == UserType.Tenant)
            return RedirectToAction(nameof(TenantPanelController.Index), "TenantPanel");
        return RedirectToAction(nameof(HomeController.Index), "Home");
    }

    private ViewResult InviteError(string? error)
    {
        ViewBag.ErrorMessage = error ?? "Geçersiz veya süresi dolmuş davet bağlantısı.";
        return View("InviteError");
    }

    [HttpGet]
    [AllowAnonymous]
    public IActionResult ForgotPassword()
    {
        return View(new ForgotPasswordViewModel());
    }

    [HttpPost]
    [AllowAnonymous]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ForgotPassword(ForgotPasswordViewModel model)
    {
        if (!ModelState.IsValid)
            return View(model);

        var ip = HttpContext.Connection.RemoteIpAddress?.ToString();
        await passwordResetService.RequestAsync(new RequestInput(model.Email, ip));

        ViewBag.IsSent = true;
        return View(model);
    }

    [HttpGet]
    [AllowAnonymous]
    public async Task<IActionResult> ResetPassword(string token)
    {
        var check = await passwordResetService.ValidateAsync(new ValidatePasswordResetInput(token));
        if (check.Failure == PasswordResetTokenFailure.MissingToken)
            return BadRequest();

        if (!check.Success)
            return ResetPasswordError(check.Error);

        return View(new ResetPasswordViewModel { Token = token });
    }

    [HttpPost]
    [AllowAnonymous]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ResetPassword(ResetPasswordViewModel model)
    {
        if (!ModelState.IsValid)
            return View(model);

        ResetPasswordResult result;
        try
        {
            result = await passwordResetService.ResetPasswordAsync(
                new ResetPasswordInput(model.Token, model.Password, model.PasswordConfirm));
        }
        catch (BusinessValidationException ex) when (ex.Field == nameof(ResetPasswordViewModel.PasswordConfirm))
        {
            ModelState.AddModelError(ex.Field, ex.Message);
            return View(model);
        }

        if (result.Outcome == ResetPasswordOutcome.TokenRejected)
            return ResetPasswordError(result.Error);

        if (!result.Success)
        {
            ModelState.AddModelError(string.Empty, result.Error ?? "Şifre değiştirilemedi. Lütfen tekrar deneyin.");
            return View(model);
        }

        ViewBag.IsSuccess = true;
        return View(model);
    }

    private ViewResult ResetPasswordError(string? error)
    {
        ViewBag.ErrorMessage = error ?? "Geçersiz veya süresi dolmuş bağlantı.";
        return View("ResetPasswordError");
    }
}
