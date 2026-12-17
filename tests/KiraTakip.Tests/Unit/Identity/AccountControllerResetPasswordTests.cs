using KiraTakip.Infrastructure.Exceptions;
using KiraTakip.Models.Dtos.PasswordReset;
using KiraTakip.Services.Interfaces.Identity;
using KiraTakip.Web.Controllers;
using KiraTakip.Web.Models.ViewModels;
using Microsoft.AspNetCore.Mvc;

namespace KiraTakip.Tests;

public class AccountControllerResetPasswordTests
{
    [Fact]
    public async Task ResetGet_MissingToken_ReturnsBadRequest()
    {
        var service = new ScriptedPasswordResetService
        {
            Check = PasswordResetTokenCheckResult.Rejected(PasswordResetTokenFailure.MissingToken, "Şifre sıfırlama linki geçersiz.")
        };

        Assert.IsType<BadRequestResult>(await Controller(service).ResetPassword(""));
    }

    [Fact]
    public async Task ResetGet_RejectedToken_ReturnsErrorView()
    {
        var service = new ScriptedPasswordResetService
        {
            Check = PasswordResetTokenCheckResult.Rejected(PasswordResetTokenFailure.Used, "Bu link daha önce kullanılmış.")
        };
        var controller = Controller(service);

        var result = Assert.IsType<ViewResult>(await controller.ResetPassword("eski"));

        Assert.Equal("ResetPasswordError", result.ViewName);
        Assert.Equal("Bu link daha önce kullanılmış.", controller.ViewBag.ErrorMessage);
    }

    [Fact]
    public async Task ResetPost_ForwardsSingleCommandAndMarksSuccess()
    {
        var service = new ScriptedPasswordResetService { Reset = ResetPasswordResult.Succeeded() };
        var controller = Controller(service);

        var result = Assert.IsType<ViewResult>(await controller.ResetPassword(Model()));

        Assert.Null(result.ViewName);
        Assert.True((bool)controller.ViewBag.IsSuccess);
        Assert.Equal(new ResetPasswordInput("tkn", "Abc123!x", "Abc123!y"), service.ResetInput);
        Assert.Null(service.ValidateInput);
    }

    [Fact]
    public async Task ResetPost_TokenRejected_ReturnsErrorView()
    {
        var service = new ScriptedPasswordResetService
        {
            Reset = ResetPasswordResult.TokenRejected(PasswordResetTokenFailure.Expired, "Süresi dolmuş.")
        };
        var controller = Controller(service);

        var result = Assert.IsType<ViewResult>(await controller.ResetPassword(Model()));

        Assert.Equal("ResetPasswordError", result.ViewName);
        Assert.Equal("Süresi dolmuş.", controller.ViewBag.ErrorMessage);
    }

    [Fact]
    public async Task ResetPost_PasswordRejected_AddsModelError()
    {
        var service = new ScriptedPasswordResetService
        {
            Reset = ResetPasswordResult.PasswordRejected("Şifre değiştirilemedi. Lütfen tekrar deneyin.")
        };
        var controller = Controller(service);

        var result = Assert.IsType<ViewResult>(await controller.ResetPassword(Model()));

        Assert.Null(result.ViewName);
        Assert.Equal("Şifre değiştirilemedi. Lütfen tekrar deneyin.",
            Assert.Single(controller.ModelState[string.Empty]!.Errors).ErrorMessage);
    }

    [Fact]
    public async Task ResetPost_ServicePasswordConfirmError_MapsToSameField()
    {
        var service = new ScriptedPasswordResetService
        {
            ResetException = new BusinessValidationException("PasswordConfirm", "Şifreler eşleşmiyor.")
        };
        var controller = Controller(service);

        Assert.IsType<ViewResult>(await controller.ResetPassword(Model()));

        Assert.Equal("Şifreler eşleşmiyor.",
            Assert.Single(controller.ModelState[nameof(ResetPasswordViewModel.PasswordConfirm)]!.Errors).ErrorMessage);
    }

    private static ResetPasswordViewModel Model() => new()
    {
        Token = "tkn",
        Password = "Abc123!x",
        PasswordConfirm = "Abc123!y"
    };

    private static AccountController Controller(IPasswordResetService service)
        => new(null!, null!, null!, null!, service, null!);

    private sealed class ScriptedPasswordResetService : IPasswordResetService
    {
        public PasswordResetTokenCheckResult? Check { get; init; }
        public ResetPasswordResult? Reset { get; init; }
        public Exception? ResetException { get; init; }
        public ValidatePasswordResetInput? ValidateInput { get; private set; }
        public ResetPasswordInput? ResetInput { get; private set; }

        public Task<bool> RequestAsync(RequestInput input, CancellationToken ct = default) => throw new NotSupportedException();

        public Task<PasswordResetTokenCheckResult> ValidateAsync(ValidatePasswordResetInput input, CancellationToken ct = default)
        {
            ValidateInput = input;
            return Task.FromResult(Check ?? throw new InvalidOperationException("Beklenmeyen doğrulama çağrısı."));
        }

        public Task<ResetPasswordResult> ResetPasswordAsync(ResetPasswordInput input, CancellationToken ct = default)
        {
            ResetInput = input;
            if (ResetException != null)
                throw ResetException;
            return Task.FromResult(Reset ?? throw new InvalidOperationException("Beklenmeyen sıfırlama çağrısı."));
        }
    }
}
