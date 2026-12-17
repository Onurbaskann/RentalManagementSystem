using KiraTakip.Data;
using KiraTakip.Infrastructure.Exceptions;
using KiraTakip.Models.Dtos.Pricing;
using KiraTakip.Models.Entities;
using KiraTakip.Models.Enums;
using KiraTakip.Repositories.Pricing;
using KiraTakip.Services.Pricing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace KiraTakip.Tests.Integration.Pricing;

[Collection("Database collection")]
public class ReferenceRateServiceTests : IDisposable
{
    private const int Year = 2099;

    private readonly ApplicationDbContext _ctx;
    private readonly IDbContextTransaction _tx;
    private readonly ReferenceRateService _service;

    public ReferenceRateServiceTests(DatabaseFixture fixture)
    {
        _ctx = fixture.CreateContext();
        _tx = _ctx.Database.BeginTransaction();
        _service = new ReferenceRateService(new ReferenceRateRepository(_ctx), new UnitOfWork(_ctx));
    }

    public void Dispose()
    {
        _tx.Rollback();
        _tx.Dispose();
        _ctx.Dispose();
    }

    private async Task ClearKdvAsync()
    {
        foreach (var rate in await _ctx.ReferenceRates.Where(r => r.RateType == ReferenceRateType.Kdv).ToListAsync())
            await _service.DeleteAsync(new DeleteReferenceRateInput(rate.Id));
    }

    private static SaveReferenceRateInput Kdv(decimal value, int? id = null)
        => new(id, ReferenceRateType.Kdv, null, null, value);

    private static SaveReferenceRateInput Tufe(int month, decimal value, int? id = null)
        => new(id, ReferenceRateType.TufeOrtalama12, Year, month, value);

    private static async Task<BusinessValidationException> FieldErrorAsync(Func<Task> action, string field)
    {
        var exception = await Assert.ThrowsAsync<BusinessValidationException>(action);
        Assert.Equal(field, exception.Field);
        return exception;
    }

    [Fact]
    public async Task Kdv_IsSingleRecord_AndCanBeEdited()
    {
        await ClearKdvAsync();
        Assert.Null(await _service.GetKdvRateAsync());

        var id = await _service.SaveAsync(Kdv(20m));
        Assert.Equal(20m, await _service.GetKdvRateAsync());

        await FieldErrorAsync(() => _service.SaveAsync(Kdv(10m)), "RateType");

        await _service.SaveAsync(Kdv(18m, id));
        Assert.Equal(18m, await _service.GetKdvRateAsync());
    }

    [Fact]
    public async Task Kdv_AfterDelete_ReturnsNull_AndCanBeCreatedAgain()
    {
        await ClearKdvAsync();
        var id = await _service.SaveAsync(Kdv(20m));

        await _service.DeleteAsync(new DeleteReferenceRateInput(id));
        Assert.Null(await _service.GetKdvRateAsync());

        await _service.SaveAsync(Kdv(20m));
        Assert.Equal(20m, await _service.GetKdvRateAsync());
    }

    [Theory]
    [InlineData(-0.01)]
    [InlineData(100.01)]
    public async Task Kdv_RejectsValueOutsideRange(double value)
    {
        await ClearKdvAsync();
        await FieldErrorAsync(() => _service.SaveAsync(Kdv((decimal)value)), "Value");
        Assert.Null(await _service.GetKdvRateAsync());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(100)]
    public async Task Kdv_AcceptsBoundaryValues(int value)
    {
        await ClearKdvAsync();
        await _service.SaveAsync(Kdv(value));
        Assert.Equal((decimal)value, await _service.GetKdvRateAsync());
    }

    [Fact]
    public async Task Kdv_RejectsYearOrMonth()
    {
        await ClearKdvAsync();
        await FieldErrorAsync(() => _service.SaveAsync(new SaveReferenceRateInput(null, ReferenceRateType.Kdv, Year, null, 20m)), "Year");
        await FieldErrorAsync(() => _service.SaveAsync(new SaveReferenceRateInput(null, ReferenceRateType.Kdv, null, 1, 20m)), "Month");
    }

    [Fact]
    public async Task Tufe_SameMonthTwice_IsRejected_ButOtherMonthsAreAllowed()
    {
        var id = await _service.SaveAsync(Tufe(3, 45.1234m));
        await FieldErrorAsync(() => _service.SaveAsync(Tufe(3, 50m)), "Month");

        await _service.SaveAsync(Tufe(4, 46m));
        Assert.Equal(45.1234m, await _service.GetTufeRateAsync(new GetTufeRateInput(Year, 3)));
        Assert.Equal(46m, await _service.GetTufeRateAsync(new GetTufeRateInput(Year, 4)));
        Assert.Null(await _service.GetTufeRateAsync(new GetTufeRateInput(Year, 5)));

        await _service.SaveAsync(Tufe(3, 47m, id));
        Assert.Equal(47m, await _service.GetTufeRateAsync(new GetTufeRateInput(Year, 3)));
    }

    [Fact]
    public async Task Tufe_EditingToAnExistingMonth_IsRejected()
    {
        await _service.SaveAsync(Tufe(3, 40m));
        var id = await _service.SaveAsync(Tufe(4, 41m));

        await FieldErrorAsync(() => _service.SaveAsync(Tufe(3, 42m, id)), "Month");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(13)]
    public async Task Tufe_RejectsInvalidMonth(int month)
        => await FieldErrorAsync(() => _service.SaveAsync(Tufe(month, 40m)), "Month");

    [Fact]
    public async Task Tufe_RejectsMissingYearOrMonth()
    {
        await FieldErrorAsync(() => _service.SaveAsync(new SaveReferenceRateInput(null, ReferenceRateType.TufeOrtalama12, null, 3, 40m)), "Year");
        await FieldErrorAsync(() => _service.SaveAsync(new SaveReferenceRateInput(null, ReferenceRateType.TufeOrtalama12, Year, null, 40m)), "Month");
    }

    [Fact]
    public async Task Save_RejectsUndefinedTypeAndTooManyDecimals()
    {
        await FieldErrorAsync(() => _service.SaveAsync(new SaveReferenceRateInput(null, (ReferenceRateType)99, null, null, 20m)), "RateType");
        await FieldErrorAsync(() => _service.SaveAsync(Tufe(3, 1.23456m)), "Value");
        await FieldErrorAsync(() => _service.SaveAsync(Tufe(3, 100000m)), "Value");
    }

    [Fact]
    public async Task DeleteAndEdit_UnknownId_ThrowNotFound()
    {
        await Assert.ThrowsAsync<BusinessException>(() => _service.DeleteAsync(new DeleteReferenceRateInput(int.MaxValue)));
        await Assert.ThrowsAsync<BusinessException>(() => _service.SaveAsync(Kdv(20m, int.MaxValue)));
    }

    [Fact]
    public async Task GetList_FiltersByType()
    {
        await _service.SaveAsync(Tufe(6, 44m));

        var tufe = await _service.GetListAsync(new ListReferenceRatesInput(ReferenceRateType.TufeOrtalama12));
        Assert.Contains(tufe, r => r.Year == Year && r.Month == 6);
        Assert.All(tufe, r => Assert.Equal(ReferenceRateType.TufeOrtalama12, r.RateType));

        var kdv = await _service.GetListAsync(new ListReferenceRatesInput(ReferenceRateType.Kdv));
        Assert.DoesNotContain(kdv, r => r.RateType == ReferenceRateType.TufeOrtalama12);
    }

    [Fact]
    public async Task Database_RejectsKdvWithMonth()
    {
        await ClearKdvAsync();
        _ctx.ReferenceRates.Add(new ReferenceRate { RateType = ReferenceRateType.Kdv, Month = 1, Value = 20m });
        await Assert.ThrowsAsync<DbUpdateException>(() => _ctx.SaveChangesAsync());
    }
}
