using KiraTakip.Data;
using KiraTakip.Domain.Banking;
using KiraTakip.Domain.Documents;
using KiraTakip.Domain.Payments;
using KiraTakip.Models.Entities;
using Microsoft.EntityFrameworkCore;

namespace KiraTakip.Tests;

public class PaymentInputRulesArchitectureTests
{
    private static ApplicationDbContext ModelOnlyContext()
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlServer("Server=(localdb)\\mssqllocaldb;Database=ModelOnly;Trusted_Connection=True")
            .Options;
        return new ApplicationDbContext(
            options,
            new DummyHttpContextAccessor(),
            new DummyCurrentUserContext(),
            TestBusinessClock.Create());
    }

    private static int? MaxLength<TEntity>(ApplicationDbContext context, string property)
        => context.Model.FindEntityType(typeof(TEntity))!.FindProperty(property)!.GetMaxLength();

    [Fact]
    public void PaymentColumns_UseInputRulesLengths()
    {
        using var context = ModelOnlyContext();
        Assert.Equal(PaymentInputRules.RejectionReasonMaxLength, MaxLength<PaymentAllocation>(context, nameof(PaymentAllocation.RejectionReason)));
        Assert.Equal(PaymentInputRules.PosReferenceNoMaxLength, MaxLength<PaymentAllocation>(context, nameof(PaymentAllocation.PosReferenceNo)));
    }

    [Fact]
    public void DocumentColumns_UseInputRulesLengths()
    {
        using var context = ModelOnlyContext();
        Assert.Equal(DocumentInputRules.FileNameMaxLength, MaxLength<Document>(context, nameof(Document.FileName)));
        Assert.Equal(DocumentInputRules.MimeTypeMaxLength, MaxLength<Document>(context, nameof(Document.MimeType)));
        Assert.Equal(DocumentInputRules.DescriptionMaxLength, MaxLength<Document>(context, nameof(Document.Description)));
    }

    [Fact]
    public void BankTransactionColumns_UseInputRulesLengths()
    {
        using var context = ModelOnlyContext();
        Assert.Equal(BankTransactionInputRules.DescriptionMaxLength, MaxLength<BankTransaction>(context, nameof(BankTransaction.Description)));
        Assert.Equal(BankTransactionInputRules.SenderIbanMaxLength, MaxLength<BankTransaction>(context, nameof(BankTransaction.SenderIban)));
        Assert.Equal(BankTransactionInputRules.SenderInfoMaxLength, MaxLength<BankTransaction>(context, nameof(BankTransaction.SenderInfo)));
    }
}
