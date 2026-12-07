using KiraTakip.Authorization;
using KiraTakip.Web.Authorization;
using KiraTakip.Infrastructure.Exceptions;
using KiraTakip.Models.Dtos;
using KiraTakip.Web.Models.ViewModels;
using KiraTakip.Services.Interfaces.Banking;
using KiraTakip.Services.Interfaces.Identity;
using KiraTakip.Services.Interfaces.Payments;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using KiraTakip.Models.Dtos.Payment;
using KiraTakip.Models.Dtos.BankTransaction;

namespace KiraTakip.Web.Controllers;

[Authorize]
[Route("BankTransaction")]
[RequireOnlinePaymentEnabled]
public class BankTransactionController(
    IBankTransactionService bankTransactionService,
    IPaymentService paymentService) : Controller
{
    [HttpGet("")]
    [Authorize(Policy = PermissionCatalog.Payment.Module)]
    public async Task<IActionResult> Index([FromQuery] TableQuery query)
    {
        var pagedResult = await bankTransactionService.GetPagedAsync(query);

        ViewBag.Query = query;
        ViewBag.Status = query.Status ?? "tum";

        return View(pagedResult);
    }

    [HttpGet("Import")]
    [Authorize(Policy = PermissionCatalog.Payment.Module)]
    public async Task<IActionResult> Import()
    {
        return View(new BankTransactionImportViewModel
        {
            StoreOptions = await bankTransactionService.GetImportStoreOptionsAsync()
        });
    }

    [HttpPost("Import")]
    [Authorize(Policy = PermissionCatalog.Payment.ImportBankStatement)]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Import(BankTransactionImportViewModel model)
    {
        if (!ModelState.IsValid)
        {
            model.StoreOptions = await bankTransactionService.GetImportStoreOptionsAsync();
            return View(model);
        }

        try
        {
            await using var stream = model.File!.OpenReadStream();
            await bankTransactionService.ImportAsync(
                new ImportBankTransactionsInput(stream, model.BankCode, model.StoreId));
        }
        catch (BusinessValidationException exception)
        {
            ModelState.AddModelError(exception.Field, exception.Message);
            model.StoreOptions = await bankTransactionService.GetImportStoreOptionsAsync();
            return View(model);
        }

        return RedirectToAction(nameof(Index));
    }

    [HttpGet("SelectMatch/{id}")]
    [Authorize(Policy = PermissionCatalog.Payment.Module)]
    public async Task<IActionResult> SelectMatch(int id)
    {
        var bankTransaction = await bankTransactionService.GetByIdAsync(new GetBankTransactionByIdInput(id));
        if (bankTransaction == null) return NotFound();

        var paymentCandidates = await bankTransactionService.GetPaymentCandidatesAsync(
            new GetBankTransactionPaymentCandidatesInput(id));

        return View(new BankTransactionMatchSelectionViewModel
        {
            BankTransaction = bankTransaction,
            PaymentCandidates = paymentCandidates,
        });
    }

    [HttpGet("SelectForPayment/{id}")]
    [Authorize(Policy = PermissionCatalog.Payment.Module)]
    public async Task<IActionResult> SelectForPayment(int id)
    {
        var payment = await paymentService.GetByIdAsync(
            new GetPaymentByIdInput(id));
        if (payment == null) return NotFound();

        var transactionCandidates = await bankTransactionService.GetTransactionCandidatesAsync(
            new GetBankTransactionCandidatesInput(id));
        return View(new SelectPaymentBankTransactionViewModel
        {
            Payment = payment,
            TransactionCandidates = transactionCandidates
        });
    }

    [HttpPost("Match")]
    [Authorize(Policy = PermissionCatalog.Payment.MatchBankTransaction)]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Match(BankTransactionMatchViewModel model)
    {
        if (!ModelState.IsValid)
        {
            var message = ModelState.Values
                .SelectMany(value => value.Errors)
                .Select(error => error.ErrorMessage)
                .FirstOrDefault(error => !string.IsNullOrWhiteSpace(error))
                ?? "Girilen eşleştirme bilgileri geçersiz.";
            throw new BusinessException(message);
        }

        await bankTransactionService.MatchAsync(new MatchBankTransactionInput(
            model.PaymentId,
            model.BankTransactionId));

        return RedirectToAction(nameof(Index));
    }

    [HttpPost("Unmatch")]
    [Authorize(Policy = PermissionCatalog.Payment.UnmatchBankTransaction)]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Unmatch(int matchId)
    {
        await bankTransactionService.UnmatchAsync(new UnmatchBankTransactionInput(matchId));
        return RedirectToAction(nameof(Index));
    }

    [HttpPost("RemovePaymentMatch")]
    [Authorize(Policy = PermissionCatalog.Payment.RemovePaymentMatch)]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> RemovePaymentMatch(int matchId)
    {
        var paymentId = await bankTransactionService.UnmatchAsync(new UnmatchBankTransactionInput(matchId));

        return RedirectToAction(
            nameof(PaymentController.Details),
            "Payment",
            new { id = paymentId });
    }
}
