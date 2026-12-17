using KiraTakip.Data;
using KiraTakip.Domain.Pricing;
using KiraTakip.Infrastructure.Exceptions;
using KiraTakip.Models.Entities;
using KiraTakip.Models.Enums;
using KiraTakip.Models.Dtos.RateSchedule;
using KiraTakip.Repositories.Catalog;
using KiraTakip.Repositories.Charges;
using KiraTakip.Repositories.Pricing;
using KiraTakip.Services.Pricing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace KiraTakip.Tests.Integration.Pricing;

[Collection("Database collection")]
public sealed class RateScheduleInputRulesServiceTests : IDisposable
{
    private readonly ApplicationDbContext _context;
    private readonly IDbContextTransaction _transaction;

    public RateScheduleInputRulesServiceTests(DatabaseFixture fixture)
    {
        _context = fixture.CreateContext();
        _transaction = _context.Database.BeginTransaction();
    }

    public void Dispose()
    {
        _transaction.Rollback();
        _transaction.Dispose();
        _context.Dispose();
    }

    private RateScheduleService Service()
        => new(
            new RateScheduleRepository(_context),
            new CategoryRepository(_context),
            new ChargeTypeRepository(_context),
            new ReferenceRateService(new ReferenceRateRepository(_context), new UnitOfWork(_context)),
            new UnitOfWork(_context));

    [Theory]
    [InlineData(1999)]
    [InlineData(2101)]
    [InlineData(0)]
    [InlineData(-1)]
    public async Task CreateYear_OutOfRange_RejectedWithoutWrite(int year)
    {
        var before = await _context.GenelTarifeler.CountAsync();

        var exception = await Assert.ThrowsAsync<BusinessValidationException>(
            () => Service().CreateYearAsync(new CreateRateYearInput(year, null)));

        Assert.Equal("RateSchedule.YearOutOfRange", exception.Code);
        Assert.Equal(nameof(CreateRateYearInput.Year), exception.Field);
        _context.ChangeTracker.Clear();
        Assert.Equal(before, await _context.GenelTarifeler.CountAsync());
    }

    [Theory]
    [InlineData("12.345", false)]
    [InlineData("12.34", true)]
    [InlineData("99999999999999.99", true)]
    [InlineData("99999999999999.995", false)]
    [InlineData("100000000000000", false)]
    public async Task SaveMatrix_UnitValue_PrecisionAndMaxEnforcedBeforeWrite(string unit, bool accepted)
    {
        var uid = Guid.NewGuid().ToString("N")[..8];
        var category = new Category { Type = CategoryType.Tenant, Name = $"K{uid}", Code = $"ZK{uid}", Order = 1 };
        var chargeType = new ChargeType { Name = $"B{uid}", Code = $"ZB{uid}", SortOrder = 1 };
        _context.AddRange(category, chargeType);
        await _context.SaveChangesAsync();
        const int year = 2098;
        _context.GenelTarifeler.Add(new RateSchedule
        {
            Year = year, TenantCategoryId = category.Id, ChargeTypeId = chargeType.Id,
            CalculationMethod = CalculationMethod.Fixed, UnitValue = 10m, KdvRate = 0m
        });
        await _context.SaveChangesAsync();
        var value = decimal.Parse(unit, System.Globalization.CultureInfo.InvariantCulture);
        var input = new SaveRateMatrixInput(
            year,
            [new SaveRateCellInput(0, category.Id, chargeType.Id, CalculationMethod.Fixed, value, 0m)]);

        if (accepted)
        {
            await Service().SaveMatrixAsync(input);
            _context.ChangeTracker.Clear();
            Assert.Equal(value, (await _context.GenelTarifeler.SingleAsync(r => r.Year == year)).UnitValue);
            return;
        }

        await Assert.ThrowsAsync<BusinessException>(() => Service().SaveMatrixAsync(input));
        _context.ChangeTracker.Clear();
        Assert.Equal(10m, (await _context.GenelTarifeler.SingleAsync(r => r.Year == year)).UnitValue);
    }

    [Theory]
    [InlineData(RateScheduleInputRules.YearMin)]
    [InlineData(RateScheduleInputRules.YearMax)]
    public async Task CreateYear_BoundaryYear_PassesYearCheck(int year)
    {
        var exception = await Record.ExceptionAsync(
            () => Service().CreateYearAsync(new CreateRateYearInput(year, null)));

        Assert.True(exception is not BusinessValidationException { Code: "RateSchedule.YearOutOfRange" });
    }
}
