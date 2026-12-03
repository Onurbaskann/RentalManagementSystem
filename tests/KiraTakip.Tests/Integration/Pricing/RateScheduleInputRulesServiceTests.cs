using KiraTakip.Data;
using KiraTakip.Domain.Pricing;
using KiraTakip.Infrastructure.Exceptions;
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
    [InlineData(RateScheduleInputRules.YearMin)]
    [InlineData(RateScheduleInputRules.YearMax)]
    public async Task CreateYear_BoundaryYear_PassesYearCheck(int year)
    {
        var exception = await Record.ExceptionAsync(
            () => Service().CreateYearAsync(new CreateRateYearInput(year, null)));

        Assert.True(exception is not BusinessValidationException { Code: "RateSchedule.YearOutOfRange" });
    }
}
