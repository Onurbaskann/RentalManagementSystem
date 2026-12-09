using KiraTakip.Data;
using KiraTakip.Domain.Spaces;
using KiraTakip.Models.Dtos.Space;
using KiraTakip.Models.Entities;
using KiraTakip.Models.Enums;
using KiraTakip.Repositories.Spaces;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using static KiraTakip.Tests.Integration.Spaces.SpaceTestData;

namespace KiraTakip.Tests.Integration.PreAllocations;

[Collection("Database collection")]
public class SpaceOpenRecordsTreeTests : IDisposable
{
    private readonly ApplicationDbContext _ctx;
    private readonly IDbContextTransaction _tx;
    private readonly PreAllocationTestContext _t;
    private readonly DateTime _now = TestBusinessClock.Create().Now;

    public SpaceOpenRecordsTreeTests(DatabaseFixture fixture)
    {
        _ctx = fixture.CreateContext();
        _tx = _ctx.Database.BeginTransaction();
        _t = new PreAllocationTestContext(_ctx);
    }

    public void Dispose()
    {
        _tx.Rollback();
        _tx.Dispose();
        _ctx.Dispose();
    }

    private async Task<(int Floor, int Office, int Tenant)> NewFloorAndOfficeAsync()
    {
        var typeId = await _t.NewTypeAsync();
        var floor = await _t.NewRootAsync(typeId);
        var office = await _t.NewChildAsync(floor, typeId);
        return (floor, office, (await _t.NewTenantAsync()).Id);
    }

    private async Task<bool> IsActiveAsync(int id)
        => (await _ctx.Spaces.AsNoTracking().SingleAsync(s => s.Id == id)).IsActive;

    private Task<Space> LoadAsync(int id) => _ctx.Spaces.AsNoTracking().SingleAsync(s => s.Id == id);

    [Fact]
    public async Task OpenRecords_FillSelfAncestorAndSubtreeSeparately()
    {
        var (floor, office, tenant) = await NewFloorAndOfficeAsync();
        await _t.AddAsync(office, tenant, _now.AddDays(1));
        var repo = new SpaceRepository(_ctx, TestBusinessClock.Create());

        var onFloor = await repo.GetOpenRecordsAsync(floor);
        var onOffice = await repo.GetOpenRecordsAsync(office);

        Assert.False(onFloor.OnSelf.Any);
        Assert.True(onFloor.OnSubtree.ActivePreAllocation);
        Assert.False(onFloor.OnAncestors.Any);
        Assert.True(onOffice.OnSelf.ActivePreAllocation);
        Assert.False(onOffice.OnSubtree.Any);
        Assert.False(onOffice.OnAncestors.Any);
    }

    [Fact]
    public async Task OpenRecords_AncestorLeaseIsReportedOnAncestors()
    {
        var (floor, office, tenant) = await NewFloorAndOfficeAsync();
        await _t.AddLeaseAreaAsync(floor, tenant, LeaseStatus.Active);
        var repo = new SpaceRepository(_ctx, TestBusinessClock.Create());

        var onOffice = await repo.GetOpenRecordsAsync(office);

        Assert.True(onOffice.OnAncestors.OpenLease);
        Assert.False(onOffice.OnSelf.Any);
    }

    [Theory]
    [InlineData("lease")]
    [InlineData("preallocation")]
    [InlineData("reservation")]
    public async Task Deactivate_FloorWithOpenRecordOnOffice_IsRejectedAndNothingDeactivated(string kind)
    {
        var (floor, office, tenant) = await NewFloorAndOfficeAsync();
        switch (kind)
        {
            case "lease": await _t.AddLeaseAreaAsync(office, tenant, LeaseStatus.Active); break;
            case "preallocation": await _t.AddAsync(office, tenant, _now.AddDays(1)); break;
            default: await _t.AddReservationAsync(office, tenant, _now.AddDays(1)); break;
        }

        await AssertBusinessErrorAsync(
            () => _t.Services.Spaces.DeactivateAsync(new DeactivateSpaceInput(floor)), "Space.DeactivateWithOpenRecords");

        Assert.True(await IsActiveAsync(floor));
        Assert.True(await IsActiveAsync(office));
    }

    [Fact]
    public async Task Deactivate_FloorWithOnlyClosedRecordsOnOffice_Succeeds()
    {
        var (floor, office, tenant) = await NewFloorAndOfficeAsync();
        await _t.AddLeaseAreaAsync(office, tenant, LeaseStatus.Ended);
        await _t.AddLeaseAreaAsync(office, tenant, LeaseStatus.Terminated, -1);
        await _t.AddAsync(office, tenant, _now.AddMinutes(-1));
        await _t.AddReservationAsync(office, tenant, _now.AddHours(-2));

        await _t.Services.Spaces.DeactivateAsync(new DeactivateSpaceInput(floor));

        Assert.False(await IsActiveAsync(floor));
        Assert.False(await IsActiveAsync(office));
    }

    [Fact]
    public async Task AreaChange_OfOffice_IsNotBlockedByLeaseOnFloor()
    {
        var (floor, office, tenant) = await NewFloorAndOfficeAsync();
        await _t.AddLeaseAreaAsync(floor, tenant, LeaseStatus.Active);

        await _t.Services.Spaces.UpdateAsync(Update(await LoadAsync(office)) with { Area = 11m });

        Assert.Equal(11m, (await LoadAsync(office)).Area);
    }
}
