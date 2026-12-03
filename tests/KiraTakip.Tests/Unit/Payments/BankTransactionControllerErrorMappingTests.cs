using KiraTakip.Infrastructure.Exceptions;
using KiraTakip.Models.Common;
using KiraTakip.Models.Dtos;
using KiraTakip.Models.Dtos.BankTransaction;
using KiraTakip.Models.Dtos.Payment;
using KiraTakip.Models.Dtos.PaymentStoreRouting;
using KiraTakip.Services.Interfaces.Banking;
using KiraTakip.Web.Controllers;
using KiraTakip.Web.Models.ViewModels;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace KiraTakip.Tests.Unit.Payments;

public class BankTransactionControllerErrorMappingTests
{
    private sealed class ThrowingBankTransactionService(BusinessValidationException failure) : IBankTransactionService
    {
        public Task ImportAsync(ImportBankTransactionsInput input) => Task.FromException(failure);
        public Task<List<StoreRoutingOptionDto>> GetImportStoreOptionsAsync() => Task.FromResult(new List<StoreRoutingOptionDto>());
        public Task<List<BankTransactionListItemDto>> GetAllAsync(GetBankTransactionsInput input) => throw new NotSupportedException();
        public Task<PagedResult<BankTransactionListItemDto>> GetPagedAsync(TableQuery query) => throw new NotSupportedException();
        public Task<BankTransactionDetailDto?> GetByIdAsync(GetBankTransactionByIdInput input) => throw new NotSupportedException();
        public Task<int> GetUnmatchedCountAsync() => throw new NotSupportedException();
        public Task MatchAsync(MatchBankTransactionInput input) => throw new NotSupportedException();
        public Task<int> UnmatchAsync(UnmatchBankTransactionInput input) => throw new NotSupportedException();
        public Task<List<PaymentCandidateDto>> GetPaymentCandidatesAsync(GetBankTransactionPaymentCandidatesInput input) => throw new NotSupportedException();
        public Task<List<BankTransactionListItemDto>> GetTransactionCandidatesAsync(GetBankTransactionCandidatesInput input) => throw new NotSupportedException();
    }

    [Fact]
    public async Task Import_ServiceRowError_LandsUnderSameFieldWithRowMessage()
    {
        const string message = "3. satır: Açıklama en fazla 500 karakter olabilir.";
        var failure = new BusinessValidationException("File", message, "BankTransaction.DescriptionTooLong");
        var controller = new BankTransactionController(new ThrowingBankTransactionService(failure), null!);

        await using var content = new MemoryStream([1, 2, 3]);
        var model = new BankTransactionImportViewModel
        {
            BankCode = "ziraat",
            StoreId = 1,
            File = new FormFile(content, 0, content.Length, "File", "ekstre.csv")
        };

        var result = await controller.Import(model);

        var view = Assert.IsType<ViewResult>(result);
        Assert.Same(model, view.Model);
        Assert.True(controller.ModelState.TryGetValue("File", out var entry));
        Assert.Equal(message, entry!.Errors.Single().ErrorMessage);
    }
}
