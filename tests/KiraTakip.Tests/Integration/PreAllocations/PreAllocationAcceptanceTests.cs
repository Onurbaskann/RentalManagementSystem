using KiraTakip.Data;
using KiraTakip.Infrastructure.Exceptions;
using KiraTakip.Models.Common;
using KiraTakip.Models.Dtos.Lease;
using KiraTakip.Models.Dtos.Space;
using KiraTakip.Models.Enums;
using KiraTakip.Services.Leases;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using static KiraTakip.Tests.Integration.Spaces.SpaceTestData;
using static KiraTakip.Tests.Integration.PreAllocations.AcceptanceKit;

namespace KiraTakip.Tests.Integration.PreAllocations;

/// <summary>
/// Q7a: analiz §3.1 (Kat 1) ve §4.1 (kurallar 1-9) kabul testleri.
/// Kural 6'nın servis tarafı (SpaceShared) PreAllocationServiceTests'teki sharedNotPreAllocatable vakasında sınanır;
/// burada DB check'i (CK_Alanlar_Bayraklar) doğrulanır.
/// Kural 9 (süre dolumu, uzatma) PreAllocationServiceTests.Extend_HoldElapsedButStatusActive_IsRejected,
/// Cancel_HoldElapsedButStatusActive_IsRejected ve PreAllocationExpirationServiceTests ile kapsanır.
/// Kural 3'ün "kaldırıldı, neden" kısmı LeasePreAllocationDraftTests.CreateDraft_ShouldRemoveConfirmedPreAllocationOnOtherSpace ile,
/// kural 8'in taslak engeli CreateDraft_ShouldFailWhenPreAllocationToRemoveIsOutOfScope ile kapsanır.
/// </summary>
[Collection("Database collection")]
public class PreAllocationAcceptanceTests : IDisposable
{
    private readonly ApplicationDbContext _ctx;
    private readonly IDbContextTransaction _tx;

    public PreAllocationAcceptanceTests(DatabaseFixture fixture)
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

    private Task<AcceptanceKit> KitAsync() => AcceptanceKit.CreateAsync(_ctx);

    [Fact]
    public async Task Kat1Scenario_EndToEnd()
    {
        var k = await KitAsync();
        var kat1 = await k.RootAsync();
        var o101 = await k.ChildAsync(kat1);
        var o102 = await k.ChildAsync(kat1);
        var ao = await k.ChildAsync(kat1);
        var m1 = await k.ChildAsync(ao);
        var m2 = await k.ChildAsync(ao);
        var firmaB = await k.Pre.NewTenantAsync();
        var firmaC = await k.Pre.NewTenantAsync();
        var firmaD = await k.Pre.NewTenantAsync();

        await k.DraftAsync(firmaB.Id, [m1.Id]);
        var preD = await k.CreatePreAsync(o101.Id, firmaD.Id);

        var tree = await k.TreeAsync(kat1.Id);
        Assert.False(tree.Single(n => n.Id == kat1.Id).IsSelectable);
        Assert.False(tree.Single(n => n.Id == ao.Id).IsSelectable);
        Assert.Equal(LeaseSpaceNodeState.Occupied, tree.Single(n => n.Id == m1.Id).State);
        Assert.Equal(LeaseSpaceNodeState.PreAllocated, tree.Single(n => n.Id == o101.Id).State);
        Assert.Equal(LeaseSpaceNodeState.Selectable, tree.Single(n => n.Id == o102.Id).State);
        Assert.Equal(LeaseSpaceNodeState.Selectable, tree.Single(n => n.Id == m2.Id).State);

        // Kat 1'i Firma C'ye ver: torunlarında ön tahsis ve sözleşme var
        var katEx = await Assert.ThrowsAnyAsync<BusinessException>(() => k.DraftAsync(firmaC.Id, [kat1.Id]));
        Assert.Equal(LeaseErrorCodes.SpaceOccupied, katEx.Code);

        // Ofis 101'i Firma C'ye ver: Firma D'nin ön tahsisinde
        var o101Ex = await Assert.ThrowsAnyAsync<BusinessException>(() => k.DraftAsync(firmaC.Id, [o101.Id]));
        Assert.Equal(LeaseErrorCodes.SpaceOccupied, o101Ex.Code);

        // Ofis 102'yi Firma C'ye ön tahsis et: kendisi, ataları ve torunları boş
        var preC = await k.CreatePreAsync(o102.Id, firmaC.Id);
        Assert.Equal(PreAllocationStatus.Active, (await k.LoadPreAsync(preC)).Status);

        // Kat 1'e ön tahsis de yapılamaz
        var katPre = await Assert.ThrowsAnyAsync<BusinessException>(() => k.CreatePreAsync(kat1.Id, firmaC.Id));
        Assert.Contains(katPre.Code, new[] { "PreAllocation.BlockedByLease", "PreAllocation.BlockedByPreAllocation" });

        // Ofis 101'i Firma D'ye ver: kendi ön tahsisi sözleşmeye dönüşür
        var leaseD = await k.DraftAsync(firmaD.Id, [o101.Id]);
        var storedD = await k.LoadPreAsync(preD);
        Assert.Equal(PreAllocationStatus.Converted, storedD.Status);
        Assert.Equal(leaseD.Id, storedD.LeaseId);

        // Masa 2 + Ofis 102, tek sözleşme (Firma C'nin Ofis 102 ön tahsisi dönüşür)
        var leaseC = await k.DraftAsync(firmaC.Id, [m2.Id, o102.Id]);
        Assert.Equal(2, await _ctx.LeaseAreas.AsNoTracking().CountAsync(a => a.LeaseId == leaseC.Id));
        Assert.Equal(PreAllocationStatus.Converted, (await k.LoadPreAsync(preC)).Status);
    }

    [Fact]
    public async Task Rule1_PreAllocationIsOptional_FlaggedSpaceCanBeLeasedDirectly()
    {
        var k = await KitAsync();
        var office = await k.RootAsync(preAllocatable: true);
        var tenant = await k.Pre.NewTenantAsync();

        var lease = await k.DraftAsync(tenant.Id, [office.Id]);

        Assert.Equal(LeaseStatus.Draft, lease.Status);
        Assert.False(await _ctx.PreAllocations.AsNoTracking().AnyAsync(p => p.SpaceId == office.Id));
    }

    [Fact]
    public async Task Rule2And3_PreAllocationDoesNotBindTenant_OtherSpaceIsRemindedAndRemovedOnConfirm()
    {
        var k = await KitAsync();
        var floor = await k.RootAsync();
        var o102 = await k.ChildAsync(floor);
        var o103 = await k.ChildAsync(floor);
        var tenantA = await k.Pre.NewTenantAsync();
        var pre = await k.CreatePreAsync(o102.Id, tenantA.Id);

        var preview = await k.PreviewAsync([o103.Id], tenantA.Id);
        Assert.Equal([pre], preview.ToRemove.Select(r => r.Id));
        Assert.Empty(preview.ToConvert);
        Assert.False(preview.HasOutOfScopeRemoval);

        var withoutConfirm = await Assert.ThrowsAnyAsync<BusinessException>(() =>
            k.DraftAsync(tenantA.Id, [o103.Id], [pre], confirm: false));
        Assert.Equal(LeaseErrorCodes.PreAllocationRemovalNotConfirmed, withoutConfirm.Code);
        Assert.Equal(PreAllocationStatus.Active, (await k.LoadPreAsync(pre)).Status);

        var lease = await k.DraftAsync(tenantA.Id, [o103.Id], [pre], confirm: true);

        Assert.Equal(LeaseStatus.Draft, lease.Status);
        var stored = await k.LoadPreAsync(pre);
        Assert.Equal(PreAllocationStatus.Removed, stored.Status);
        Assert.Equal($"Başka alan için taslak: {lease.LeaseNo}", stored.StatusReason);

        // Taslak silinirse o alana gerekirse yeniden ön tahsis yapılır (K24)
        await k.Harness.CreateService(k.Seed.ApplicantId).DeleteDraftAsync(
            new DeleteLeaseDraftInput(lease.Id, "Ret", lease.RowVersion, k.Seed.ApplicantId));
        Assert.Equal(PreAllocationStatus.Removed, (await k.LoadPreAsync(pre)).Status);
        var again = await k.CreatePreAsync(o102.Id, tenantA.Id);
        Assert.Equal(PreAllocationStatus.Active, (await k.LoadPreAsync(again)).Status);
    }

    [Fact]
    public async Task Rule4_OwnPreAllocation_IsNotReminded_AndConvertsToLease()
    {
        var k = await KitAsync();
        var office = await k.RootAsync();
        var tenant = await k.Pre.NewTenantAsync();
        var pre = await k.CreatePreAsync(office.Id, tenant.Id);

        var preview = await k.PreviewAsync([office.Id], tenant.Id);
        Assert.Empty(preview.ToRemove);
        Assert.Equal([pre], preview.ToConvert.Select(r => r.Id));

        var lease = await k.DraftAsync(tenant.Id, [office.Id]);

        var stored = await k.LoadPreAsync(pre);
        Assert.Equal(PreAllocationStatus.Converted, stored.Status);
        Assert.Equal(lease.Id, stored.LeaseId);
    }

    [Fact]
    public async Task Rule5_MultiSpaceDraft_ConvertsOwnSpaces_RemovesAncestorPreAllocation_AndRejectedDraftDoesNotRestore()
    {
        var k = await KitAsync();
        var floor = await k.RootAsync();
        var office = await k.ChildAsync(floor);
        var openOffice = await k.ChildAsync(floor);
        var desk = await k.ChildAsync(openOffice);
        var tenant = await k.Pre.NewTenantAsync();
        var onOffice = await k.CreatePreAsync(office.Id, tenant.Id);
        var onOpenOffice = await k.CreatePreAsync(openOffice.Id, tenant.Id);

        // Eşleşme alanın kendisine göre: AçıkOfis ön tahsisi (masanın atası) taslakta olmayan alandır.
        var preview = await k.PreviewAsync([office.Id, desk.Id], tenant.Id);
        Assert.Equal([onOffice], preview.ToConvert.Select(r => r.Id));
        Assert.Equal([onOpenOffice], preview.ToRemove.Select(r => r.Id));

        var notConfirmed = await Assert.ThrowsAnyAsync<BusinessException>(() =>
            k.DraftAsync(tenant.Id, [office.Id, desk.Id], [onOpenOffice], confirm: false));
        Assert.Equal(LeaseErrorCodes.PreAllocationRemovalNotConfirmed, notConfirmed.Code);
        Assert.Equal(PreAllocationStatus.Active, (await k.LoadPreAsync(onOffice)).Status);

        var lease = await k.DraftAsync(tenant.Id, [office.Id, desk.Id], [onOpenOffice], confirm: true);

        Assert.Equal(PreAllocationStatus.Converted, (await k.LoadPreAsync(onOffice)).Status);
        Assert.Equal(PreAllocationStatus.Removed, (await k.LoadPreAsync(onOpenOffice)).Status);

        await k.Harness.CreateService(k.Seed.ApplicantId).DeleteDraftAsync(
            new DeleteLeaseDraftInput(lease.Id, "Ret", lease.RowVersion, k.Seed.ApplicantId));

        Assert.Equal(PreAllocationStatus.Converted, (await k.LoadPreAsync(onOffice)).Status);
        Assert.Equal(PreAllocationStatus.Removed, (await k.LoadPreAsync(onOpenOffice)).Status);
    }

    [Fact]
    public async Task Rule6_SharedSpace_CannotBePreAllocated()
    {
        // K58 DB düzeyinde zorlanır (CK_Alanlar_Bayraklar): ön tahsise açık alan paylaşımlı yapılamaz,
        // dolayısıyla servisin SpaceShared kodu için ayrı kurulum mümkün değil.
        var k = await KitAsync();
        var space = await k.RootAsync(preAllocatable: true);

        await Assert.ThrowsAnyAsync<DbUpdateException>(() => k.SetSharedAsync(space.Id));
    }

    [Fact]
    public async Task Rule7_ShownListIsRecheckedAtSave_NewPreAllocationAddedAfterPreview_BlocksSave()
    {
        var k = await KitAsync();
        var floor = await k.RootAsync();
        var target = await k.ChildAsync(floor);
        var other1 = await k.ChildAsync(floor);
        var other2 = await k.ChildAsync(floor);
        var tenant = await k.Pre.NewTenantAsync();
        var first = await k.CreatePreAsync(other1.Id, tenant.Id);
        var shown = (await k.PreviewAsync([target.Id], tenant.Id)).ToRemove.Select(r => r.Id).ToArray();
        var late = await k.CreatePreAsync(other2.Id, tenant.Id);

        var ex = await Assert.ThrowsAnyAsync<BusinessException>(() =>
            k.DraftAsync(tenant.Id, [target.Id], shown, confirm: true));

        Assert.Equal(LeaseErrorCodes.PreAllocationListChanged, ex.Code);
        Assert.Equal(PreAllocationStatus.Active, (await k.LoadPreAsync(first)).Status);
        Assert.Equal(PreAllocationStatus.Active, (await k.LoadPreAsync(late)).Status);
        Assert.False(await _ctx.Leases.AsNoTracking().AnyAsync(l => l.TenantId == tenant.Id));

        // Yeni liste gösterilip onaylanınca ikisi de kaldırılır.
        var reshown = (await k.PreviewAsync([target.Id], tenant.Id)).ToRemove.Select(r => r.Id).ToArray();
        await k.DraftAsync(tenant.Id, [target.Id], reshown, confirm: true);
        Assert.Equal(PreAllocationStatus.Removed, (await k.LoadPreAsync(first)).Status);
        Assert.Equal(PreAllocationStatus.Removed, (await k.LoadPreAsync(late)).Status);
    }

    [Fact]
    public async Task Rule8_OutOfScopeRemoval_PreviewFlagsItWithoutNaming_AndDraftIsBlocked()
    {
        var k = await KitAsync();
        var target = await k.RootAsync();
        var inScopeOther = await k.RootAsync();
        var outOfScope = await k.RootAsync();
        var tenant = await _ctx.Tenants.AsNoTracking().SingleAsync(t => t.Id == k.Seed.TenantId);
        await k.AddLeaseAsync(inScopeOther, tenant.Id, LeaseStatus.Ended, new DateTime(2020, 1, 1), new DateTime(2020, 12, 31));
        var pre = await k.CreatePreAsync(outOfScope.Id, tenant.Id);
        var scoped = new LeaseServiceTestHarness(_ctx, TestScopes.For(target.Path, inScopeOther.Path));

        var preview = await k.PreviewAsync([target.Id], tenant.Id, scoped);
        Assert.True(preview.HasOutOfScopeRemoval);
        Assert.Empty(preview.ToRemove);

        var ex = await Assert.ThrowsAnyAsync<BusinessException>(() =>
            k.DraftAsync(tenant.Id, [target.Id], [pre], confirm: true, harness: scoped));
        Assert.Equal(LeaseErrorCodes.PreAllocationOutOfScope, ex.Code);
        Assert.Equal(PreAllocationStatus.Active, (await k.LoadPreAsync(pre)).Status);
    }

    [Fact]
    public async Task Scope_OutOfScopePreAllocation_IsNotListedNotReadableAndNotCreatable()
    {
        var k = await KitAsync();
        var kat1 = await k.RootAsync();
        var office = await k.ChildAsync(kat1);
        var otherRoot = await k.RootAsync();
        var prefixRoot = await k.RootAsync();
        await k.MakeLookalikeAsync(prefixRoot.Id, kat1.Id);
        var tenant = await k.Pre.NewTenantAsync();
        var mine = await k.CreatePreAsync(office.Id, tenant.Id);
        var theirs = await k.CreatePreAsync(otherRoot.Id, tenant.Id);
        var prefixed = await k.CreatePreAsync(prefixRoot.Id, tenant.Id);
        var scope = TestScopes.For(kat1.Path);
        var service = k.PreService(scope);

        var page = await service.GetPageAsync(new TableQuery(), new PreAllocationFilter());
        Assert.Contains(page.Items, i => i.Id == mine);
        Assert.DoesNotContain(page.Items, i => i.Id == theirs || i.Id == prefixed);

        foreach (var hidden in new[] { theirs, prefixed })
        {
            var detail = await Assert.ThrowsAnyAsync<BusinessException>(() => service.GetByIdAsync(hidden));
            Assert.Equal("PreAllocation.NotFound", detail.Code);
        }

        var creatable = await service.GetCreatableSpacesAsync();
        Assert.DoesNotContain(creatable, o => o.Id == otherRoot.Id || o.Id == prefixRoot.Id);
        Assert.Contains(creatable, o => o.Id == kat1.Id || o.Id == office.Id);

        var before = await _ctx.PreAllocations.AsNoTracking().CountAsync();
        var create = await Assert.ThrowsAnyAsync<BusinessException>(() =>
            k.CreatePreAsync(otherRoot.Id, tenant.Id, Start.AddYears(5), End.AddYears(5), scope));
        Assert.Equal("PreAllocation.Forbidden", create.Code);
        Assert.Equal(before, await _ctx.PreAllocations.AsNoTracking().CountAsync());
    }

    [Fact]
    public async Task PreviewToRemove_PassedAsShownIds_CreateAndUpdateDraftBothSucceed()
    {
        var k = await KitAsync();
        var floor = await k.RootAsync();
        var target = await k.ChildAsync(floor);
        var target2 = await k.ChildAsync(floor);
        var held1 = await k.ChildAsync(floor);
        var held2 = await k.ChildAsync(floor);
        var tenant = await k.Pre.NewTenantAsync();
        var pre1 = await k.CreatePreAsync(held1.Id, tenant.Id);

        // Create
        var preview1 = await k.PreviewAsync([target.Id], tenant.Id);
        var shown1 = preview1.ToRemove.Select(r => r.Id).ToArray();
        Assert.Equal([pre1], shown1);
        var lease = await k.DraftAsync(tenant.Id, [target.Id], shown1, confirm: true);
        Assert.Equal(PreAllocationStatus.Removed, (await k.LoadPreAsync(pre1)).Status);

        // UpdateDraft: sonradan yeni ön tahsis doğdu, önizleme yeniden alınır
        var pre2 = await k.CreatePreAsync(held2.Id, tenant.Id);
        var preview2 = await k.PreviewAsync([target2.Id], tenant.Id);
        var shown2 = preview2.ToRemove.Select(r => r.Id).ToArray();
        Assert.Equal([pre2], shown2);
        var update = new UpdateLeaseDraftInput(
            lease.Id,
            [target2.Id],
            tenant.Id,
            Start,
            End,
            DueDateRuleType.FixedDayOfMonth,
            10,
            "Güncel",
            k.Harness.Rates(k.Seed),
            lease.RowVersion,
            k.Seed.ApplicantId,
            false,
            shown2,
            true);

        await k.Harness.CreateService(k.Seed.ApplicantId).UpdateDraftAsync(update);

        Assert.Equal(PreAllocationStatus.Removed, (await k.LoadPreAsync(pre2)).Status);
        var areas = await _ctx.LeaseAreas.AsNoTracking().Where(a => a.LeaseId == lease.Id).ToListAsync();
        Assert.Equal([target2.Id], areas.Select(a => a.SpaceId));
    }
}
