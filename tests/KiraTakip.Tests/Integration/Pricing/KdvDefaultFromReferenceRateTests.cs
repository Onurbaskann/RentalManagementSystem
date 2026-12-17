using KiraTakip.Data;
using KiraTakip.Infrastructure.Exceptions;
using KiraTakip.Models.Dtos.Pricing;
using KiraTakip.Models.Dtos.RateSchedule;
using KiraTakip.Repositories.Catalog;
using KiraTakip.Repositories.Charges;
using KiraTakip.Repositories.Pricing;
using KiraTakip.Services.Interfaces.Pricing;
using KiraTakip.Services.Pricing;
using KiraTakip.Services.Spaces;
using KiraTakip.Web.Controllers;
using KiraTakip.Web.Models.ViewModels;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace KiraTakip.Tests.Integration.Pricing;

[Collection("Database collection")]
public class KdvDefaultFromReferenceRateTests : IDisposable
{
    private const int Year = 2098;

    private readonly ApplicationDbContext _ctx;
    private readonly IDbContextTransaction _tx;

    public KdvDefaultFromReferenceRateTests(DatabaseFixture fixture)
    {
        _ctx = fixture.CreateContext();
        _tx = _ctx.Database.BeginTransaction();
    }

    public void Dispose()
    {
        _tx.Rollback();
        _tx.Dispose();
        _ctx.Dispose();
    }

    private RateScheduleService CreateService(decimal? kdv) => new(
        new RateScheduleRepository(_ctx),
        new CategoryRepository(_ctx),
        new ChargeTypeRepository(_ctx),
        new FakeReferenceRates(kdv),
        new UnitOfWork(_ctx));

    [Fact]
    public async Task CreateYear_WithoutKdvRecord_IsRejected()
    {
        var exception = await Assert.ThrowsAsync<BusinessValidationException>(
            () => CreateService(null).CreateYearAsync(new CreateRateYearInput(Year, null)));

        Assert.Equal(nameof(CreateRateYearInput.Year), exception.Field);
        Assert.Contains("Oranlar'da KDV tanımlı değil", exception.Message);
        Assert.False(await _ctx.GenelTarifeler.AnyAsync(k => k.Year == Year));
    }

    [Fact]
    public async Task CreateYear_UsesKdvFromReferenceRates()
    {
        await CreateService(18m).CreateYearAsync(new CreateRateYearInput(Year, null));

        var rows = await _ctx.GenelTarifeler.Where(k => k.Year == Year).ToListAsync();
        Assert.NotEmpty(rows);
        Assert.All(rows, row => Assert.Equal(18m, row.KdvRate));
    }

    [Theory]
    [InlineData(20)]
    [InlineData(null)]
    public async Task Matrix_NewCellDefaultsToReferenceKdv_OrEmpty(int? kdv)
    {
        decimal? expected = kdv;
        await CreateService(20m).CreateYearAsync(new CreateRateYearInput(Year, null));
        var removed = await _ctx.GenelTarifeler.FirstAsync(k => k.Year == Year);
        _ctx.GenelTarifeler.Remove(removed);
        await _ctx.SaveChangesAsync();

        var matrix = await CreateService(expected).GetMatrixAsync(new GetRateMatrixInput(Year));

        var cell = matrix!.Rows.SelectMany(r => r.Cells)
            .Single(c => c.TenantCategoryId == removed.TenantCategoryId && c.ChargeTypeId == removed.ChargeTypeId);
        Assert.Equal(0, cell.LineItemId);
        Assert.Equal(expected, cell.KdvRate);
    }

    [Theory]
    [InlineData(20)]
    [InlineData(null)]
    public async Task ReservationRuleCreateForm_DefaultsToReferenceKdv_OrEmpty(int? kdv)
    {
        decimal? expected = kdv;
        var controller = new AdminReservationRateRuleController(
            KiraTakip.Tests.Unit.Spaces.SpaceControllerTabRedirectTests.StubService<KiraTakip.Services.Interfaces.Reservations.IReservationService>.Create(),
            new FakeReferenceRates(expected));

        var view = Assert.IsType<ViewResult>(await controller.Create((int?)null));

        Assert.Equal(expected, Assert.IsType<ReservationRateOverrideViewModel>(view.Model).KdvRate);
    }

    [Theory]
    [InlineData(20)]
    [InlineData(null)]
    public async Task SpaceRateDefault_ComesFromReferenceKdv(int? kdv)
    {
        decimal? expected = kdv;
        var service = new SpaceRateService(null!, null!, null!, null!, null!, new FakeReferenceRates(expected), null!);

        Assert.Equal(expected, await service.GetDefaultKdvRateAsync());
    }

    private sealed class FakeReferenceRates(decimal? kdv) : IReferenceRateService
    {
        public Task<decimal?> GetKdvRateAsync() => Task.FromResult(kdv);
        public Task<List<ReferenceRateDto>> GetListAsync(ListReferenceRatesInput input) => throw new NotSupportedException();
        public Task<ReferenceRateDto?> GetAsync(GetReferenceRateInput input) => throw new NotSupportedException();
        public Task<decimal?> GetTufeRateAsync(GetTufeRateInput input) => throw new NotSupportedException();
        public Task<int> SaveAsync(SaveReferenceRateInput input) => throw new NotSupportedException();
        public Task DeleteAsync(DeleteReferenceRateInput input) => throw new NotSupportedException();
    }
}
