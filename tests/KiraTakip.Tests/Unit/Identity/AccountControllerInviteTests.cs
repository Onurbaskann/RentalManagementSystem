using KiraTakip.Infrastructure.Exceptions;
using KiraTakip.Models.Dtos.Invitation;
using KiraTakip.Models.Entities;
using KiraTakip.Services.Interfaces.Identity;
using KiraTakip.Web.Controllers;
using KiraTakip.Web.Models.ViewModels;
using Microsoft.AspNetCore.Mvc;

namespace KiraTakip.Tests;

public class AccountControllerInviteTests
{
    [Fact]
    public async Task InviteGet_MissingToken_ReturnsBadRequest()
    {
        var service = new ScriptedInvitationService
        {
            Check = InvitationTokenCheckResult.Rejected(InvitationTokenFailure.MissingToken, "Davet linki geçersiz.")
        };

        var result = await Controller(service).Invite(" ");

        Assert.IsType<BadRequestResult>(result);
        Assert.Equal(" ", service.ValidateInput?.Token);
    }

    [Fact]
    public async Task InviteGet_RejectedToken_ReturnsInviteErrorWithServiceMessage()
    {
        var service = new ScriptedInvitationService
        {
            Check = InvitationTokenCheckResult.Rejected(InvitationTokenFailure.Expired, "Davet linkinin süresi dolmuş.")
        };
        var controller = Controller(service);

        var result = Assert.IsType<ViewResult>(await controller.Invite("eski"));

        Assert.Equal("InviteError", result.ViewName);
        Assert.Equal("Davet linkinin süresi dolmuş.", controller.ViewBag.ErrorMessage);
    }

    [Fact]
    public async Task InviteGet_ValidToken_FillsPreview()
    {
        var service = new ScriptedInvitationService
        {
            Check = InvitationTokenCheckResult.Valid(new InvitationPreview("davet@test.local", "Davet Edilen"))
        };

        var result = Assert.IsType<ViewResult>(await Controller(service).Invite("gecerli"));

        var model = Assert.IsType<InviteAcceptViewModel>(result.Model);
        Assert.Equal("gecerli", model.Token);
        Assert.Equal("davet@test.local", model.Email);
        Assert.Equal("Davet Edilen", model.FullName);
    }

    [Fact]
    public async Task InvitePost_ForwardsSingleCommandWithConfirm()
    {
        var service = new ScriptedInvitationService
        {
            Accept = AcceptInvitationResult.Rejected(InvitationTokenFailure.AlreadyAccepted, "Bu davet daha önce kullanılmış.")
        };
        var controller = Controller(service);

        var result = Assert.IsType<ViewResult>(await controller.Invite(Model()));

        Assert.Equal("InviteError", result.ViewName);
        Assert.Equal("Bu davet daha önce kullanılmış.", controller.ViewBag.ErrorMessage);
        Assert.Equal(new AcceptInput("tkn", "Ad Soyad", "Abc123!x", "Abc123!y"), service.AcceptInput);
        Assert.Null(service.ValidateInput);
    }

    [Fact]
    public async Task InvitePost_ServicePasswordConfirmError_MapsToSameField()
    {
        var service = new ScriptedInvitationService
        {
            AcceptException = new BusinessValidationException("PasswordConfirm", "Şifreler eşleşmiyor.")
        };
        var controller = Controller(service);
        var model = Model();

        var result = Assert.IsType<ViewResult>(await controller.Invite(model));

        Assert.Same(model, result.Model);
        Assert.Equal("Şifreler eşleşmiyor.",
            Assert.Single(controller.ModelState[nameof(InviteAcceptViewModel.PasswordConfirm)]!.Errors).ErrorMessage);
    }

    [Fact]
    public async Task InvitePost_InvalidModelState_DoesNotCallService()
    {
        var service = new ScriptedInvitationService();
        var controller = Controller(service);
        controller.ModelState.AddModelError(nameof(InviteAcceptViewModel.PasswordConfirm), "Şifreler eşleşmiyor.");

        var result = Assert.IsType<ViewResult>(await controller.Invite(Model()));

        Assert.Null(result.ViewName);
        Assert.Null(service.AcceptInput);
    }

    private static InviteAcceptViewModel Model() => new()
    {
        Token = "tkn",
        Email = "davet@test.local",
        FullName = "Ad Soyad",
        Password = "Abc123!x",
        PasswordConfirm = "Abc123!y"
    };

    private static AccountController Controller(IInvitationService service)
        => new(null!, null!, null!, service, null!, null!);

    private sealed class ScriptedInvitationService : IInvitationService
    {
        public InvitationTokenCheckResult? Check { get; init; }
        public AcceptInvitationResult? Accept { get; init; }
        public Exception? AcceptException { get; init; }
        public ValidateInvitationInput? ValidateInput { get; private set; }
        public AcceptInput? AcceptInput { get; private set; }

        public Task<InvitationTokenCheckResult> ValidateAsync(ValidateInvitationInput input, CancellationToken ct = default)
        {
            ValidateInput = input;
            return Task.FromResult(Check ?? throw new InvalidOperationException("Beklenmeyen doğrulama çağrısı."));
        }

        public Task<AcceptInvitationResult> AcceptAsync(AcceptInput input, CancellationToken ct = default)
        {
            AcceptInput = input;
            if (AcceptException != null)
                throw AcceptException;
            return Task.FromResult(Accept ?? throw new InvalidOperationException("Beklenmeyen kabul çağrısı."));
        }

        public Task<Invitation> SendAsync(SendInvitationInput input, CancellationToken ct = default) => throw new NotSupportedException();
        public Task CancelAsync(CancelInvitationInput input, CancellationToken ct = default) => throw new NotSupportedException();
        public Task ResendAsync(ResendInvitationInput input, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<List<Invitation>> GetPendingAsync(CancellationToken ct = default) => throw new NotSupportedException();
    }
}
