using KiraTakip.Infrastructure.Exceptions;
using KiraTakip.Models.Common;
using KiraTakip.Models.Dtos.BankTransaction;
using KiraTakip.Models.Entities;
using KiraTakip.Models.Enums;
using KiraTakip.Data;
using KiraTakip.Repositories;
using KiraTakip.Repositories.Banking;
using KiraTakip.Repositories.Payments;
using KiraTakip.Services.Banking;
using KiraTakip.Services.Identity;
using Microsoft.EntityFrameworkCore;

namespace KiraTakip.Tests.Integration.Security;

[Collection("Database collection")]
public sealed class BankTransactionScopeTests(DatabaseFixture fixture) : ScopeTestBase(fixture)
{
    private sealed record BankSeed(
        ScopeMatrix Matrix,
        BankTransaction Unmatched,
        BankTransaction InScope,
        BankTransaction OutOfScope,
        BankTransaction PrefixScope,
        PaymentMatch InScopeMatch,
        PaymentMatch OutOfScopeMatch)
    {
        public int[] All => [Unmatched.Id, InScope.Id, OutOfScope.Id, PrefixScope.Id];
    }

    private BankTransactionService Service(PermissionScopeContext scope)
        => new(new BankTransactionRepository(Ctx),
            new PaymentAllocationRepository(Ctx),
            new PaymentMatchRepository(Ctx),
            [new AkbankCsvParser()],
            new TestOperationalPolicyProvider(),
            new StoreRepository(Ctx),
            new StoreAccountRepository(Ctx),
            scope,
            new UnitOfWork(Ctx));

    private BankTransaction NewTransaction(ScopeMatrix matrix, BankMatchStatus status)
        => new()
        {
            BankCode = "AKBANK",
            TransactionAmount = 500m,
            TransactionDate = new DateTime(2026, 2, 1),
            Description = "Kapsam hareketi",
            StoreAccountId = matrix.StoreAccountId,
            MatchStatus = status
        };

    private async Task<BankSeed> SeedBankAsync()
    {
        var matrix = await SeedAsync();
        var unmatched = NewTransaction(matrix, BankMatchStatus.Unmatched);
        var inScope = NewTransaction(matrix, BankMatchStatus.ManuallyMatched);
        var outOfScope = NewTransaction(matrix, BankMatchStatus.ManuallyMatched);
        var prefixScope = NewTransaction(matrix, BankMatchStatus.ManuallyMatched);
        Ctx.BankTransactions.AddRange(unmatched, inScope, outOfScope, prefixScope);
        await Ctx.SaveChangesAsync();

        var inScopeMatch = NewMatch(matrix.A1.Payment, inScope);
        var outOfScopeMatch = NewMatch(matrix.B.Payment, outOfScope);
        Ctx.PaymentMatches.AddRange(inScopeMatch, outOfScopeMatch, NewMatch(matrix.Prefix.Payment, prefixScope));
        await Ctx.SaveChangesAsync();
        return new BankSeed(matrix, unmatched, inScope, outOfScope, prefixScope, inScopeMatch, outOfScopeMatch);
    }

    private static PaymentMatch NewMatch(PaymentAllocation payment, BankTransaction transaction)
        => new()
        {
            PaymentAllocationId = payment.Id,
            BankTransactionId = transaction.Id,
            MatchType = KiraTakip.Models.Enums.MatchType.Manual
        };

    private static int[] Seeded(BankSeed seed, IEnumerable<int> ids)
        => ids.Intersect(seed.All).ToArray();

    private async Task<BankMatchStatus> StoredStatusAsync(int transactionId)
        => await Ctx.BankTransactions.AsNoTracking()
            .Where(transaction => transaction.Id == transactionId)
            .Select(transaction => transaction.MatchStatus).SingleAsync();

    private Task<int> MatchCountForPaymentAsync(int paymentId)
        => Ctx.PaymentMatches.CountAsync(match => match.PaymentAllocationId == paymentId);

    [Fact]
    public async Task List_GlobalUser_SeesAllTransactions()
    {
        var seed = await SeedBankAsync();
        var service = Service(seed.Matrix.ScopeGlobal());

        ScopeAssert.Contains((await service.GetAllAsync(new GetBankTransactionsInput())).Select(item => item.Id), seed.All);
        var page = await service.GetPagedAsync(new TableQuery { Size = 1000 });
        ScopeAssert.Contains(page.Items.Select(item => item.Id), seed.All);
    }

    [Fact]
    public async Task List_RootScope_ShowsUnmatchedAndInScopeMatchedOnly()
    {
        var seed = await SeedBankAsync();
        var service = Service(seed.Matrix.ScopeA());
        var expected = new[] { seed.Unmatched.Id, seed.InScope.Id };

        ScopeAssert.Exactly(Seeded(seed, (await service.GetAllAsync(new GetBankTransactionsInput())).Select(item => item.Id)), expected);
        var page = await service.GetPagedAsync(new TableQuery { Size = 1000 });
        ScopeAssert.Exactly(Seeded(seed, page.Items.Select(item => item.Id)), expected);
    }

    [Fact]
    public async Task Total_PagingAndCount_UseSameSetAsList()
    {
        var seed = await SeedBankAsync();
        var service = Service(seed.Matrix.ScopeA());

        var all = await service.GetAllAsync(new GetBankTransactionsInput());
        var page = await service.GetPagedAsync(new TableQuery { Size = 1000 });
        var pageSizeOne = await service.GetPagedAsync(new TableQuery { Size = 1 });

        Assert.Equal(all.Count, page.Total);
        Assert.Equal(all.Count, pageSizeOne.Total);
        ScopeAssert.Exactly(page.Items.Select(item => item.Id), all.Select(item => item.Id).ToArray());
        Assert.DoesNotContain(page.Items, item => item.Id == seed.OutOfScope.Id || item.Id == seed.PrefixScope.Id);
    }

    [Fact]
    public async Task List_ZeroRootScope_ShowsOnlyUnmatched()
    {
        var seed = await SeedBankAsync();
        var service = Service(seed.Matrix.ScopeNone());

        ScopeAssert.Exactly(
            Seeded(seed, (await service.GetAllAsync(new GetBankTransactionsInput())).Select(item => item.Id)),
            seed.Unmatched.Id);
        var page = await service.GetPagedAsync(new TableQuery { Size = 1000 });
        ScopeAssert.Exactly(Seeded(seed, page.Items.Select(item => item.Id)), seed.Unmatched.Id);
    }

    [Fact]
    public async Task List_StatusFilterMatched_HidesOutOfScopeMatches()
    {
        var seed = await SeedBankAsync();

        var matched = await Service(seed.Matrix.ScopeA1())
            .GetAllAsync(new GetBankTransactionsInput(BankMatchStatus.ManuallyMatched));

        ScopeAssert.Exactly(Seeded(seed, matched.Select(item => item.Id)), seed.InScope.Id);
    }

    [Fact]
    public async Task GetById_HidesOutOfScopeMatchedTransaction_ShowsUnmatchedToEveryone()
    {
        var seed = await SeedBankAsync();
        var service = Service(seed.Matrix.ScopeA());

        Assert.NotNull(await service.GetByIdAsync(new GetBankTransactionByIdInput(seed.InScope.Id)));
        Assert.NotNull(await service.GetByIdAsync(new GetBankTransactionByIdInput(seed.Unmatched.Id)));
        Assert.Null(await service.GetByIdAsync(new GetBankTransactionByIdInput(seed.OutOfScope.Id)));
        Assert.Null(await service.GetByIdAsync(new GetBankTransactionByIdInput(seed.PrefixScope.Id)));

        var zeroRoot = Service(seed.Matrix.ScopeNone());
        Assert.NotNull(await zeroRoot.GetByIdAsync(new GetBankTransactionByIdInput(seed.Unmatched.Id)));
        Assert.Null(await zeroRoot.GetByIdAsync(new GetBankTransactionByIdInput(seed.InScope.Id)));

        Assert.NotNull(await Service(seed.Matrix.ScopeGlobal()).GetByIdAsync(new GetBankTransactionByIdInput(seed.OutOfScope.Id)));
    }

    [Fact]
    public async Task PaymentCandidates_ForMatchedTransaction_AreEmpty_ForUnmatchedOnlyInScopePayments()
    {
        var seed = await SeedBankAsync();
        var matrix = seed.Matrix;

        Assert.Empty(await Service(matrix.ScopeA())
            .GetPaymentCandidatesAsync(new GetBankTransactionPaymentCandidatesInput(seed.OutOfScope.Id)));

        var rootScope = await Service(matrix.ScopeA())
            .GetPaymentCandidatesAsync(new GetBankTransactionPaymentCandidatesInput(seed.Unmatched.Id));
        ScopeAssert.Exactly(rootScope.Select(item => item.Id), matrix.A2.Payment.Id);

        var leafScope = await Service(matrix.ScopeA1())
            .GetPaymentCandidatesAsync(new GetBankTransactionPaymentCandidatesInput(seed.Unmatched.Id));
        Assert.Empty(leafScope);
    }

    [Fact]
    public async Task TransactionCandidates_ExcludeMatchedTransactions_AndOutOfScopePaymentIsNotFound()
    {
        var seed = await SeedBankAsync();
        var matrix = seed.Matrix;

        var candidates = await Service(matrix.ScopeA())
            .GetTransactionCandidatesAsync(new GetBankTransactionCandidatesInput(matrix.A2.Payment.Id));
        Assert.Contains(candidates, item => item.Id == seed.Unmatched.Id);
        Assert.DoesNotContain(candidates, item => item.Id == seed.OutOfScope.Id || item.Id == seed.InScope.Id);

        await ScopeAssert.RejectsAsync(
            () => Service(matrix.ScopeA1())
                .GetTransactionCandidatesAsync(new GetBankTransactionCandidatesInput(matrix.A2.Payment.Id)),
            ErrorType.NotFound);
    }

    [Fact]
    public async Task Match_OutOfScopePayment_IsForbiddenAndDbUnchanged()
    {
        var seed = await SeedBankAsync();
        var matrix = seed.Matrix;

        await ScopeAssert.RejectsAsync(
            () => Service(matrix.ScopeA1()).MatchAsync(new MatchBankTransactionInput(matrix.A2.Payment.Id, seed.Unmatched.Id)),
            ErrorType.Forbidden);

        Assert.Equal(0, await MatchCountForPaymentAsync(matrix.A2.Payment.Id));
        Assert.Equal(BankMatchStatus.Unmatched, await StoredStatusAsync(seed.Unmatched.Id));
    }

    [Fact]
    public async Task Match_InScopePaymentWithOutOfScopeMatchedTransaction_IsNotFoundAndDbUnchanged()
    {
        var seed = await SeedBankAsync();
        var matrix = seed.Matrix;

        await ScopeAssert.RejectsAsync(
            () => Service(matrix.ScopeA()).MatchAsync(new MatchBankTransactionInput(matrix.A2.Payment.Id, seed.OutOfScope.Id)),
            ErrorType.NotFound);

        Assert.Equal(0, await MatchCountForPaymentAsync(matrix.A2.Payment.Id));
        Assert.Equal(BankMatchStatus.ManuallyMatched, await StoredStatusAsync(seed.OutOfScope.Id));
    }

    [Fact]
    public async Task Match_InScopePaymentWithUnmatchedTransaction_Succeeds()
    {
        var seed = await SeedBankAsync();
        var matrix = seed.Matrix;

        await Service(matrix.ScopeA()).MatchAsync(new MatchBankTransactionInput(matrix.A2.Payment.Id, seed.Unmatched.Id));

        Assert.Equal(1, await MatchCountForPaymentAsync(matrix.A2.Payment.Id));
        Assert.Equal(BankMatchStatus.ManuallyMatched, await StoredStatusAsync(seed.Unmatched.Id));
    }

    [Fact]
    public async Task Unmatch_OutOfScopePayment_IsForbiddenAndMatchKept()
    {
        var seed = await SeedBankAsync();

        await ScopeAssert.RejectsAsync(
            () => Service(seed.Matrix.ScopeA1()).UnmatchAsync(new UnmatchBankTransactionInput(seed.OutOfScopeMatch.Id)),
            ErrorType.Forbidden);

        Assert.Equal(1, await MatchCountForPaymentAsync(seed.Matrix.B.Payment.Id));
        Assert.Equal(BankMatchStatus.ManuallyMatched, await StoredStatusAsync(seed.OutOfScope.Id));
    }

    [Fact]
    public async Task Unmatch_InScopePayment_Succeeds()
    {
        var seed = await SeedBankAsync();

        var paymentId = await Service(seed.Matrix.ScopeA1()).UnmatchAsync(new UnmatchBankTransactionInput(seed.InScopeMatch.Id));

        Assert.Equal(seed.Matrix.A1.Payment.Id, paymentId);
        Assert.Equal(0, await MatchCountForPaymentAsync(paymentId));
        Assert.Equal(BankMatchStatus.Unmatched, await StoredStatusAsync(seed.InScope.Id));
    }

    [Fact]
    public async Task NumericPrefixScope_HidesTransactionMatchedToPrefixRootPayment()
    {
        var seed = await SeedBankAsync();
        var service = Service(seed.Matrix.ScopeNumericPrefix());

        Assert.DoesNotContain(seed.PrefixScope.Id, (await service.GetAllAsync(new GetBankTransactionsInput())).Select(item => item.Id));
        var page = await service.GetPagedAsync(new TableQuery { Size = 1000 });
        Assert.DoesNotContain(seed.PrefixScope.Id, page.Items.Select(item => item.Id));
        Assert.Null(await service.GetByIdAsync(new GetBankTransactionByIdInput(seed.PrefixScope.Id)));
    }
}
