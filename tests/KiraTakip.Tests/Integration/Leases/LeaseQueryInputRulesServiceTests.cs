using KiraTakip.Data;
using KiraTakip.Domain.Leases;
using KiraTakip.Infrastructure.Exceptions;
using KiraTakip.Models.Dtos.Lease;
using KiraTakip.Models.Dtos.Report;
using KiraTakip.Repositories.Charges;
using KiraTakip.Repositories.Payments;
using KiraTakip.Services.Reporting;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace KiraTakip.Tests;

[Collection("Database collection")]
public class LeaseQueryInputRulesServiceTests : IDisposable
{
    private static readonly DateTime Start = new(2030, 1, 1);
    private static readonly DateTime End = new(2030, 12, 31);

    private readonly ApplicationDbContext _context;
    private readonly IDbContextTransaction _transaction;
    private readonly LeaseServiceTestHarness _harness;

    public LeaseQueryInputRulesServiceTests(DatabaseFixture fixture)
    {
        _context = fixture.CreateContext();
        _transaction = _context.Database.BeginTransaction();
        _harness = new LeaseServiceTestHarness(_context);
    }

    public void Dispose()
    {
        _transaction.Rollback();
        _transaction.Dispose();
        _context.Dispose();
    }

    [Fact]
    public async Task PreAllocationPreview_ReversedRange_RejectedAsWrongPreview()
    {
        var seed = await _harness.SeedAsync(area: 100);

        var exception = await Assert.ThrowsAsync<BusinessValidationException>(() =>
            _harness.CreateService(seed.ApplicantId).GetPreAllocationPreviewAsync(
                new GetLeasePreAllocationPreviewInput([seed.SpaceId], [seed.TenantId], End, Start)));

        Assert.Equal("Lease.InvalidDateRange", exception.Code);
        Assert.Equal(nameof(GetLeasePreAllocationPreviewInput.EndDate), exception.Field);
    }

    [Fact]
    public async Task PreAllocationPreview_EqualDates_Rejected()
    {
        var seed = await _harness.SeedAsync(area: 100);

        var exception = await Assert.ThrowsAsync<BusinessValidationException>(() =>
            _harness.CreateService(seed.ApplicantId).GetPreAllocationPreviewAsync(
                new GetLeasePreAllocationPreviewInput([seed.SpaceId], [seed.TenantId], Start, Start)));

        Assert.Equal("Lease.InvalidDateRange", exception.Code);
    }

    [Fact]
    public async Task PreAllocationPreview_MinimalValidRange_Accepted()
    {
        var seed = await _harness.SeedAsync(area: 100);

        var preview = await _harness.CreateService(seed.ApplicantId).GetPreAllocationPreviewAsync(
            new GetLeasePreAllocationPreviewInput([seed.SpaceId], [seed.TenantId], Start, Start.AddDays(1)));

        Assert.Empty(preview.ToRemove);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PreAllocationPreview_TooManyIds_Rejected(bool spaces)
    {
        var seed = await _harness.SeedAsync(area: 100);
        var tooMany = Enumerable.Range(1, LeasePreAllocationPreviewInputRules.MaxIds + 1).ToList();

        var input = spaces
            ? new GetLeasePreAllocationPreviewInput(tooMany, [seed.TenantId], Start, End)
            : new GetLeasePreAllocationPreviewInput([seed.SpaceId], tooMany, Start, End);
        var exception = await Assert.ThrowsAsync<BusinessValidationException>(() =>
            _harness.CreateService(seed.ApplicantId).GetPreAllocationPreviewAsync(input));

        Assert.Equal("Lease.PreAllocationPreviewTooManyIds", exception.Code);
        Assert.Equal(spaces ? nameof(input.SpaceIds) : nameof(input.TenantIds), exception.Field);
    }

    [Fact]
    public async Task PreAllocationPreview_AtMaxIds_Accepted()
    {
        var seed = await _harness.SeedAsync(area: 100);
        var atLimit = Enumerable.Range(1, LeasePreAllocationPreviewInputRules.MaxIds).ToList();

        var preview = await _harness.CreateService(seed.ApplicantId).GetPreAllocationPreviewAsync(
            new GetLeasePreAllocationPreviewInput(atLimit, atLimit, Start, End));

        Assert.NotNull(preview);
    }

    [Fact]
    public void PreAllocationPreview_ValidatorAndServiceShareLimit()
    {
        var validator = new KiraTakip.Web.Validators.GetLeasePreAllocationPreviewViewModelValidator();
        var model = new KiraTakip.Web.Models.ViewModels.GetLeasePreAllocationPreviewViewModel
        {
            SpaceIds = Enumerable.Range(1, LeasePreAllocationPreviewInputRules.MaxIds + 1).ToList(),
            TenantIds = [1],
            StartDate = Start,
            EndDate = End
        };
        Assert.False(validator.Validate(model).IsValid);
        model.SpaceIds = Enumerable.Range(1, LeasePreAllocationPreviewInputRules.MaxIds).ToList();
        Assert.True(validator.Validate(model).IsValid);
    }

    [Fact]
    public async Task SpaceTree_ReversedRange_RejectedWithFieldAndCode()
    {
        var seed = await _harness.SeedAsync(area: 100);

        var exception = await Assert.ThrowsAsync<BusinessValidationException>(() =>
            _harness.CreateService(seed.ApplicantId).GetSpaceTreeAsync(
                new GetLeaseSpaceTreeInput(seed.SpaceId, End, Start, null, null)));

        Assert.Equal("Lease.InvalidDateRange", exception.Code);
        Assert.Equal(nameof(GetLeaseSpaceTreeInput.EndDate), exception.Field);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(1999)]
    [InlineData(2101)]
    [InlineData(9998)]
    public async Task MonthlyReport_YearOutsideFormRange_RejectedWithFieldAndCode(int year)
    {
        var service = new ReportService(
            new ChargeRepository(_context),
            new PaymentAllocationRepository(_context),
            new StoreRepository(_context),
            new ChargeTypeRepository(_context),
            TestScopes.Global());

        var exception = await Assert.ThrowsAsync<BusinessValidationException>(() =>
            service.GetMonthlyCollectionReportAsync(
                new GetMonthlyCollectionReportInput(year, new DateTime(2026, 1, 1))));

        Assert.Equal("Report.YearOutOfRange", exception.Code);
        Assert.Equal("Year", exception.Field);
    }

    [Fact]
    public async Task PreAllocationPreview_DefaultStartDate_RejectedWithFieldAndCode()
    {
        var seed = await _harness.SeedAsync(area: 100);

        var exception = await Assert.ThrowsAsync<BusinessValidationException>(() =>
            _harness.CreateService(seed.ApplicantId).GetPreAllocationPreviewAsync(
                new GetLeasePreAllocationPreviewInput([seed.SpaceId], [seed.TenantId], default, End)));

        Assert.Equal("Lease.StartDateRequired", exception.Code);
        Assert.Equal(nameof(GetLeasePreAllocationPreviewInput.StartDate), exception.Field);
    }

    [Fact]
    public async Task PreAllocationPreview_DefaultStartDateWithEmptyLists_StillRejected()
    {
        var seed = await _harness.SeedAsync(area: 100);

        var exception = await Assert.ThrowsAsync<BusinessValidationException>(() =>
            _harness.CreateService(seed.ApplicantId).GetPreAllocationPreviewAsync(
                new GetLeasePreAllocationPreviewInput([], [], default, End)));

        Assert.Equal("Lease.StartDateRequired", exception.Code);
    }

    [Fact]
    public async Task PreAllocationPreview_EmptyLists_ReturnEmptyWithValidStart()
    {
        var seed = await _harness.SeedAsync(area: 100);

        var preview = await _harness.CreateService(seed.ApplicantId).GetPreAllocationPreviewAsync(
            new GetLeasePreAllocationPreviewInput([], [], Start, End));

        Assert.Empty(preview.ToRemove);
    }

    [Fact]
    public async Task SpaceTree_DefaultStartDate_RejectedWithFieldAndCode()
    {
        var seed = await _harness.SeedAsync(area: 100);

        var exception = await Assert.ThrowsAsync<BusinessValidationException>(() =>
            _harness.CreateService(seed.ApplicantId).GetSpaceTreeAsync(
                new GetLeaseSpaceTreeInput(seed.SpaceId, default, End, null, null)));

        Assert.Equal("Lease.StartDateRequired", exception.Code);
        Assert.Equal(nameof(GetLeaseSpaceTreeInput.StartDate), exception.Field);
    }
}
