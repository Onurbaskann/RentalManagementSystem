using KiraTakip.Authorization;
using KiraTakip.Infrastructure.Exceptions;
using KiraTakip.Models.Dtos;
using KiraTakip.Models.Enums;
using KiraTakip.Web.Models.ViewModels;
using KiraTakip.Services.Interfaces.Documents;
using KiraTakip.Services.Interfaces.Identity;
using KiraTakip.Services.Interfaces.Payments;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using KiraTakip.Services.Interfaces.Settings;
using KiraTakip.Models.Dtos.Payment;
using KiraTakip.Models.Dtos.Document;

namespace KiraTakip.Web.Controllers;

[Authorize]
public class PaymentController(
    IPaymentService paymentService,
    IDocumentService documentService,
    UserManager<ApplicationUser> userManager,
    IBusinessClock clock) : Controller
{
    [Authorize(Policy = PermissionCatalog.Payment.Module)]
    public async Task<IActionResult> Index([FromQuery] TableQuery query, int? chargeId = null)
    {
        var pagedResult = await paymentService.GetPagedAsync(new GetPagedPaymentsInput(
            query,
            chargeId));

        ViewBag.ChargeId = chargeId;
        ViewBag.Query = query;
        ViewBag.Status = query.Status ?? "tum";

        return View(pagedResult);
    }

    [Authorize(Policy = PermissionCatalog.Payment.Module)]
    public async Task<IActionResult> Details(int id)
    {
        var payment = await paymentService.GetByIdAsync(
            new GetPaymentByIdInput(id));
        if (payment == null) return NotFound();

        var documents = await documentService.GetListAsync(
            new GetDocumentsInput(DocumentOwnerType.Payment, id));
        var documentTypes = await documentService.GetTypesAsync(
            new GetDocumentTypesInput(DocumentOwnerType.Payment));

        return View(new PaymentDetailsViewModel(payment, documents, documentTypes));
    }

    [HttpGet]
    [Authorize(Policy = PermissionCatalog.Payment.Module)]
    public async Task<IActionResult> Create(int chargeId)
    {
        var charge = await paymentService.GetCreationContextAsync(
            new GetPaymentCreationContextInput(chargeId));
        var payable = charge.LineItems.Where(item => item.AvailableAmount > 0).ToList();

        return View(new CreatePaymentViewModel
        {
            ChargeId = chargeId,
            PaymentDate = clock.Today,
            ChargeLineItemId = payable.Count == 1 ? payable[0].Id : null,
            Amount = payable.Count == 1 ? payable[0].AvailableAmount : 0m,
            Charge = charge
        });
    }

    [HttpPost]
    [Authorize(Policy = PermissionCatalog.Payment.Create)]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(CreatePaymentViewModel viewModel)
    {
        if (!ModelState.IsValid)
        {
            viewModel.Charge = await paymentService.GetCreationContextAsync(
                new GetPaymentCreationContextInput(viewModel.ChargeId));

            return View(viewModel);
        }

        int paymentId;
        try
        {
            paymentId = await paymentService.CreateAsync(new CreatePaymentInput(
                viewModel.ChargeId,
                viewModel.PaymentDate,
                viewModel.Amount,
                viewModel.PaymentChannel,
                PaymentSourceType.Manual,
                viewModel.Description,
                userManager.GetUserId(User)!,
                ChargeLineItemId: viewModel.ChargeLineItemId));
        }
        catch (BusinessValidationException exception)
        {
            ModelState.AddModelError(exception.Field, exception.Message);
            viewModel.Charge = await paymentService.GetCreationContextAsync(
                new GetPaymentCreationContextInput(viewModel.ChargeId));
            return View(viewModel);
        }

        return RedirectToAction(nameof(Details), new { id = paymentId });
    }

    [HttpPost]
    [Authorize(Policy = PermissionCatalog.Payment.Approve)]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Approve(int id)
    {
        await paymentService.ApproveAsync(new ApprovePaymentInput(
            id,
            userManager.GetUserId(User)!));
        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost]
    [Authorize(Policy = PermissionCatalog.Payment.Reject)]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Reject(RejectPaymentViewModel viewModel)
    {
        if (!ModelState.IsValid)
        {
            var message = ModelState.Values
                .SelectMany(value => value.Errors)
                .Select(error => error.ErrorMessage)
                .FirstOrDefault(error => !string.IsNullOrWhiteSpace(error))
                ?? "Red bilgileri geçersizdir.";
            throw new BusinessException(message);
        }

        await paymentService.RejectAsync(new RejectPaymentInput(
            viewModel.PaymentId,
            viewModel.Reason));
        return RedirectToAction(nameof(Details), new { id = viewModel.PaymentId });
    }
}
