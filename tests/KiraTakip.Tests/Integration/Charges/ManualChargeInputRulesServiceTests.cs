using KiraTakip.Data;
using KiraTakip.Domain.Charges;
using KiraTakip.Infrastructure.Exceptions;
using KiraTakip.Models.Dtos.ManualCharge;
using KiraTakip.Models.Enums;
using KiraTakip.Repositories.Charges;
using KiraTakip.Repositories.Leases;
using KiraTakip.Repositories.Spaces;
using KiraTakip.Repositories.Tenants;
using KiraTakip.Services.Charges;
using KiraTakip.Services.Identity;
using KiraTakip.Tests.Integration.Security;
using Microsoft.EntityFrameworkCore;

namespace KiraTakip.Tests.Integration.Charges;

[Collection("Database collection")]
public sealed class ManualChargeInputRulesServiceTests(DatabaseFixture fixture) : ScopeTestBase(fixture)
{
    private static readonly DateTime DueDate = new(2026, 9, 15);

    private ManualChargeService Service(PermissionScopeContext scope)
        => new(
            new ChargeRepository(Ctx),
            new LeaseRepository(Ctx, TestBusinessClock.Create()),
            new ChargeTypeRepository(Ctx),
            new SpaceRepository(Ctx, TestBusinessClock.Create()),
            new TenantRepository(Ctx, TestBusinessClock.Create()),
            scope,
            new SpaceLockRepository(Ctx),
            new UnitOfWork(Ctx));

    private static CreateManualChargeInput Input(ScopeMatrix matrix) => new(
        matrix.A1.Tenant.Id, null, matrix.ChildA1.Id, matrix.ChargeType.Id,
        "Elle borç", 100m, true, 20m, DueDate, null);

    private async Task AssertCreateRejectsAsync(
        ScopeMatrix matrix, CreateManualChargeInput input, string code, string field)
    {
        var before = await Ctx.Charges.CountAsync();

        var exception = await Assert.ThrowsAsync<BusinessValidationException>(
            () => Service(matrix.ScopeGlobal()).CreateAsync(input));

        Assert.Equal(code, exception.Code);
        Assert.Equal(field, exception.Field);
        Ctx.ChangeTracker.Clear();
        Assert.Equal(before, await Ctx.Charges.CountAsync());
    }

    private async Task AssertCreateAcceptsAsync(ScopeMatrix matrix, CreateManualChargeInput input)
    {
        var before = await Ctx.Charges.CountAsync();
        await Service(matrix.ScopeGlobal()).CreateAsync(input);
        Assert.Equal(before + 1, await Ctx.Charges.CountAsync());
    }

    [Fact]
    public async Task Create_MinimumAmount_Accepted()
    {
        var matrix = await SeedAsync();
        await AssertCreateAcceptsAsync(matrix, Input(matrix) with { Amount = 0.01m });
    }

    [Theory]
    [InlineData("0.009")]
    [InlineData("0")]
    [InlineData("-1")]
    public async Task Create_AmountBelowMinimum_RejectedWithoutWrite(string amount)
    {
        var matrix = await SeedAsync();
        await AssertCreateRejectsAsync(
            matrix,
            Input(matrix) with { Amount = decimal.Parse(amount, System.Globalization.CultureInfo.InvariantCulture) },
            "ManualCharge.AmountTooSmall",
            nameof(CreateManualChargeInput.Amount));
    }

    [Fact]
    public async Task Create_AmountWithThreeDecimals_RejectedWithoutWrite()
    {
        var matrix = await SeedAsync();
        await AssertCreateRejectsAsync(
            matrix,
            Input(matrix) with { Amount = 1.001m },
            "ManualCharge.AmountTooManyDecimals",
            nameof(CreateManualChargeInput.Amount));
    }

    [Fact]
    public async Task Create_AmountMax_Accepted()
    {
        var matrix = await SeedAsync();
        await AssertCreateAcceptsAsync(matrix, Input(matrix) with { Amount = ManualChargeInputRules.AmountMax, IsVatApplied = false, VatRate = 0m });
    }

    [Fact]
    public async Task Create_AmountAboveMax_RejectedWithoutWrite()
    {
        var matrix = await SeedAsync();
        await AssertCreateRejectsAsync(
            matrix,
            Input(matrix) with { Amount = ManualChargeInputRules.AmountMax + 0.01m },
            "ManualCharge.AmountTooLarge",
            nameof(CreateManualChargeInput.Amount));
    }

    [Fact]
    public async Task Create_VatRateHundred_Accepted()
    {
        var matrix = await SeedAsync();
        await AssertCreateAcceptsAsync(matrix, Input(matrix) with { VatRate = 100m });
    }

    [Theory]
    [InlineData("100.01")]
    [InlineData("-1")]
    public async Task Create_VatRateOutOfRange_RejectedWithoutWrite(string rate)
    {
        var matrix = await SeedAsync();
        await AssertCreateRejectsAsync(
            matrix,
            Input(matrix) with { VatRate = decimal.Parse(rate, System.Globalization.CultureInfo.InvariantCulture) },
            "ManualCharge.VatRateOutOfRange",
            nameof(CreateManualChargeInput.VatRate));
    }

    [Fact]
    public async Task Create_DefaultDueDate_RejectedWithoutWrite()
    {
        var matrix = await SeedAsync();
        await AssertCreateRejectsAsync(
            matrix,
            Input(matrix) with { DueDate = default },
            "ManualCharge.DueDateRequired",
            nameof(CreateManualChargeInput.DueDate));
    }

    [Fact]
    public async Task Create_DueDateOverflowingPeriodEnd_RejectedWithoutWrite()
    {
        var matrix = await SeedAsync();
        await AssertCreateRejectsAsync(
            matrix,
            Input(matrix) with { DueDate = DateTime.MaxValue },
            "ManualCharge.DueDateOutOfRange",
            nameof(CreateManualChargeInput.DueDate));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Create_BlankDescription_RejectedWithoutWrite(string description)
    {
        var matrix = await SeedAsync();
        await AssertCreateRejectsAsync(
            matrix,
            Input(matrix) with { Description = description },
            "ManualCharge.DescriptionRequired",
            nameof(CreateManualChargeInput.Description));
    }

    [Fact]
    public async Task Create_Description200Accepted_201Rejected()
    {
        var matrix = await SeedAsync();
        await AssertCreateAcceptsAsync(matrix, Input(matrix) with { Description = new string('a', 200) });
        await AssertCreateRejectsAsync(
            matrix,
            Input(matrix) with { Description = new string('a', 201) },
            "ManualCharge.DescriptionTooLong",
            nameof(CreateManualChargeInput.Description));
    }

    [Fact]
    public async Task Create_Note500Accepted_501Rejected()
    {
        var matrix = await SeedAsync();
        await AssertCreateAcceptsAsync(matrix, Input(matrix) with { Note = new string('n', 500) });
        await AssertCreateRejectsAsync(
            matrix,
            Input(matrix) with { Note = new string('n', 501) },
            "ManualCharge.NoteTooLong",
            nameof(CreateManualChargeInput.Note));
    }

    private async Task<int> CreateChargeWithNoteAsync(ScopeMatrix matrix, string? note)
    {
        var tenantId = matrix.A1.Tenant.Id;
        var before = await Ctx.Charges
            .Where(charge => charge.SourceType == ChargeSourceType.Manual && charge.TenantId == tenantId)
            .Select(charge => charge.Id).ToListAsync();
        await Service(matrix.ScopeGlobal()).CreateAsync(Input(matrix) with { Note = note });
        return await Ctx.Charges
            .Where(charge => charge.SourceType == ChargeSourceType.Manual && charge.TenantId == tenantId && !before.Contains(charge.Id))
            .Select(charge => charge.Id).SingleAsync();
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Cancel_BlankReason_RejectedAndChargeStaysActive(string reason)
    {
        var matrix = await SeedAsync();
        var chargeId = await CreateChargeWithNoteAsync(matrix, null);

        var exception = await Assert.ThrowsAsync<BusinessValidationException>(
            () => Service(matrix.ScopeGlobal()).CancelAsync(new CancelManualChargeInput(chargeId, reason)));

        Assert.Equal("ManualCharge.ReasonRequired", exception.Code);
        Assert.Equal(nameof(CancelManualChargeInput.Reason), exception.Field);
        Ctx.ChangeTracker.Clear();
        Assert.Equal(ChargeStatus.Pending, (await Ctx.Charges.SingleAsync(charge => charge.Id == chargeId)).Status);
    }

    [Fact]
    public async Task Cancel_CombinedLengthExactly500_Accepted()
    {
        var matrix = await SeedAsync();
        var note = new string('n', 100);
        var chargeId = await CreateChargeWithNoteAsync(matrix, note);
        var reason = new string('r', ManualChargeInputRules.CancellationReasonMaxLength(note));

        await Service(matrix.ScopeGlobal()).CancelAsync(new CancelManualChargeInput(chargeId, reason));

        Ctx.ChangeTracker.Clear();
        var saved = await Ctx.Charges.SingleAsync(charge => charge.Id == chargeId);
        Assert.Equal(ChargeStatus.Cancelled, saved.Status);
        Assert.Equal(500, saved.CancellationNote!.Length);
        Assert.Equal(ManualChargeInputRules.CombineCancellationNote(note, reason), saved.CancellationNote);
    }

    [Fact]
    public async Task Cancel_CombinedLength501_RejectedWithRemainingCountAndNoChange()
    {
        var matrix = await SeedAsync();
        var note = new string('n', 100);
        var chargeId = await CreateChargeWithNoteAsync(matrix, note);
        var allowed = ManualChargeInputRules.CancellationReasonMaxLength(note);

        var exception = await Assert.ThrowsAsync<BusinessValidationException>(
            () => Service(matrix.ScopeGlobal()).CancelAsync(
                new CancelManualChargeInput(chargeId, new string('r', allowed + 1))));

        Assert.Equal("ManualCharge.ReasonTooLong", exception.Code);
        Assert.Equal(nameof(CancelManualChargeInput.Reason), exception.Field);
        Assert.Contains(allowed.ToString(), exception.Message);
        Ctx.ChangeTracker.Clear();
        var saved = await Ctx.Charges.SingleAsync(charge => charge.Id == chargeId);
        Assert.Equal(ChargeStatus.Pending, saved.Status);
        Assert.Equal(note, saved.CancellationNote);
    }

    [Fact]
    public async Task Cancel_WithoutExistingNote_Reason500Accepted_501Rejected()
    {
        var matrix = await SeedAsync();
        var chargeId = await CreateChargeWithNoteAsync(matrix, null);

        await Assert.ThrowsAsync<BusinessValidationException>(
            () => Service(matrix.ScopeGlobal()).CancelAsync(
                new CancelManualChargeInput(chargeId, new string('r', 501))));
        await Service(matrix.ScopeGlobal()).CancelAsync(
            new CancelManualChargeInput(chargeId, new string('r', 500)));

        Ctx.ChangeTracker.Clear();
        Assert.Equal(500, (await Ctx.Charges.SingleAsync(charge => charge.Id == chargeId)).CancellationNote!.Length);
    }
}
