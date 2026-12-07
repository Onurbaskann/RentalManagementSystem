using System.Text;
using KiraTakip.Data;
using KiraTakip.Domain.Banking;
using KiraTakip.Infrastructure.Exceptions;
using KiraTakip.Models.Dtos.BankTransaction;
using KiraTakip.Repositories;
using KiraTakip.Repositories.Banking;
using KiraTakip.Repositories.Payments;
using KiraTakip.Services.Banking;
using KiraTakip.Tests.Integration.Security;
using Microsoft.EntityFrameworkCore;

namespace KiraTakip.Tests.Integration.Banking;

[Collection("Database collection")]
public sealed class BankTransactionInputRulesServiceTests(DatabaseFixture fixture) : ScopeTestBase(fixture)
{
    private const string Header = "Tarih;Açıklama;Borç;Alacak;Bakiye;Karşı Hesap No;Karşı Hesap Adı";

    private BankTransactionService Service()
        => new(
            new BankTransactionRepository(Ctx), new PaymentAllocationRepository(Ctx), new PaymentMatchRepository(Ctx),
            [new AkbankCsvParser()], new TestOperationalPolicyProvider(), new StoreRepository(Ctx), new StoreAccountRepository(Ctx),
            TestScopes.Global(), new UnitOfWork(Ctx));

    private static string Row(string description = "Kira", string iban = "TR01", string info = "Firma")
        => $"01.02.2026;{description};0;100,00;100,00;{iban};{info}";

    private async Task<int> StoreIdAsync(ScopeMatrix matrix)
        => await Ctx.StoreAccounts.Where(account => account.Id == matrix.StoreAccountId)
            .Select(account => account.StoreId).SingleAsync();

    private async Task<(bool Rejected, BusinessValidationException? Exception)> ImportAsync(
        ScopeMatrix matrix, params string[] rows)
    {
        var csv = string.Join('\n', new[] { Header }.Concat(rows));
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(csv));
        try
        {
            await Service().ImportAsync(new ImportBankTransactionsInput(stream, "AKBANK", await StoreIdAsync(matrix)));
            return (false, null);
        }
        catch (BusinessValidationException exception)
        {
            return (true, exception);
        }
    }

    [Theory]
    [InlineData(501, 0, 0, "BankTransaction.DescriptionTooLong", "Açıklama")]
    [InlineData(0, 51, 0, "BankTransaction.SenderIbanTooLong", "Karşı hesap no")]
    [InlineData(0, 0, 201, "BankTransaction.SenderInfoTooLong", "Karşı hesap adı")]
    public async Task OverLimitCell_RejectsWholeFileWithRowAndFieldAndWritesNothing(
        int descriptionLength, int ibanLength, int infoLength, string code, string fieldLabel)
    {
        var matrix = await SeedAsync();
        var before = await Ctx.BankTransactions.CountAsync();
        var bad = Row(
            descriptionLength > 0 ? new string('a', descriptionLength) : "Kira",
            ibanLength > 0 ? new string('1', ibanLength) : "TR01",
            infoLength > 0 ? new string('f', infoLength) : "Firma");

        var (rejected, exception) = await ImportAsync(matrix, Row(), Row(), bad, Row());

        Assert.True(rejected);
        Assert.Equal(code, exception!.Code);
        Assert.Equal("File", exception.Field);
        Assert.Contains("4. satır:", exception.Message);
        Assert.Contains(fieldLabel, exception.Message);
        Assert.DoesNotContain("aaaa", exception.Message);
        Assert.DoesNotContain("1111", exception.Message);
        Assert.DoesNotContain("ffff", exception.Message);
        Ctx.ChangeTracker.Clear();
        Assert.Equal(before, await Ctx.BankTransactions.CountAsync());
    }

    [Fact]
    public async Task OverLimitCell_ReportsPhysicalFileLine_SkippingBlankAndUndatedLines()
    {
        var matrix = await SeedAsync();
        var before = await Ctx.BankTransactions.CountAsync();
        var bad = Row(new string('a', BankTransactionInputRules.DescriptionMaxLength + 1));

        var (rejected, exception) = await ImportAsync(
            matrix, "", Row(), "", "gecersiz;Atlanan;0;1,00;1,00;TR01;Firma", bad);

        Assert.True(rejected);
        Assert.Equal("BankTransaction.DescriptionTooLong", exception!.Code);
        Assert.Contains("6. satır: Açıklama en fazla 500 karakter olabilir.", exception.Message);
        Ctx.ChangeTracker.Clear();
        Assert.Equal(before, await Ctx.BankTransactions.CountAsync());
    }

    [Fact]
    public async Task CellsAtLimit_AcceptedWithoutTruncation()
    {
        var matrix = await SeedAsync();
        var before = await Ctx.BankTransactions.CountAsync();
        var description = new string('a', BankTransactionInputRules.DescriptionMaxLength);
        var iban = new string('1', BankTransactionInputRules.SenderIbanMaxLength);
        var info = new string('f', BankTransactionInputRules.SenderInfoMaxLength);

        var (rejected, _) = await ImportAsync(matrix, Row(description, iban, info));

        Assert.False(rejected);
        Ctx.ChangeTracker.Clear();
        Assert.Equal(before + 1, await Ctx.BankTransactions.CountAsync());
        var stored = await Ctx.BankTransactions.OrderByDescending(item => item.Id).FirstAsync();
        Assert.Equal(description, stored.Description);
        Assert.Equal(iban, stored.SenderIban);
        Assert.Equal(info, stored.SenderInfo);
    }
}
