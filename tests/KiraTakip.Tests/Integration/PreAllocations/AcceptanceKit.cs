using KiraTakip.Data;
using KiraTakip.Models.Dtos.Lease;
using KiraTakip.Models.Dtos.Space;
using KiraTakip.Models.Entities;
using KiraTakip.Models.Enums;
using KiraTakip.Repositories.Leases;
using KiraTakip.Repositories.Spaces;
using KiraTakip.Repositories.Tenants;
using KiraTakip.Services.Identity;
using KiraTakip.Services.Interfaces.Settings;
using KiraTakip.Services.Spaces;
using Microsoft.EntityFrameworkCore;
using static KiraTakip.Tests.Integration.Spaces.SpaceTestData;

namespace KiraTakip.Tests.Integration.PreAllocations;

/// <summary>Q7a kabul testleri için ortak kurulum: servisler gerçek, veri teste özel (işlem sonunda geri alınır).</summary>
internal sealed class AcceptanceKit
{
    public static readonly DateTime Start = new(2030, 1, 1);
    public static readonly DateTime End = new(2030, 12, 31);

    private readonly ApplicationDbContext _ctx;

    private AcceptanceKit(ApplicationDbContext ctx, LeaseServiceTestHarness.Seed seed)
    {
        _ctx = ctx;
        Seed = seed;
        Harness = new LeaseServiceTestHarness(ctx);
        Pre = new PreAllocationTestContext(ctx);
        Clock = TestBusinessClock.Create();
    }

    public LeaseServiceTestHarness.Seed Seed { get; }
    public LeaseServiceTestHarness Harness { get; }
    public PreAllocationTestContext Pre { get; }
    public IBusinessClock Clock { get; }

    public static async Task<AcceptanceKit> CreateAsync(ApplicationDbContext ctx)
    {
        var seed = await new LeaseServiceTestHarness(ctx).SeedAsync();
        return new AcceptanceKit(ctx, seed);
    }

    public async Task<Space> RootAsync(bool preAllocatable = true)
    {
        var typeId = await Pre.NewTypeAsync();
        var id = (await Pre.Services.Spaces.CreateAsync(
            Root(typeId, Pre.NextCode()) with { IsPreAllocatable = preAllocatable })).Id;
        return await ReloadAsync(id);
    }

    public async Task<Space> ChildAsync(Space parent, bool preAllocatable = true)
    {
        var typeId = await Pre.NewTypeAsync();
        var id = (await Pre.Services.Spaces.CreateAsync(
            Child(parent.Id, typeId, Pre.NextCode()) with { IsPreAllocatable = preAllocatable })).Id;
        return await ReloadAsync(id);
    }

    public Task<Space> ReloadAsync(int id) => _ctx.Spaces.AsNoTracking().SingleAsync(s => s.Id == id);

    public async Task SetPathAsync(int spaceId, string path)
    {
        var space = await _ctx.Spaces.SingleAsync(s => s.Id == spaceId);
        space.Path = path;
        await _ctx.SaveChangesAsync();
    }

    /// <summary>`space` yolunu, başka bir alanın yolunun sayısal öneki olacak biçimde (/{id}{suffix}/) değiştirir; yapay Id'nin gerçek bir alan olmadığını doğrular.</summary>
    public async Task MakeLookalikeAsync(int spaceId, int realId, string suffix = "0")
    {
        var fakeId = long.Parse($"{realId}{suffix}");
        Assert.False(
            await _ctx.Spaces.AsNoTracking().AnyAsync(s => s.Id == fakeId),
            $"Yapay yol Id'si {fakeId} gerçek bir alana denk geliyor.");
        await SetPathAsync(spaceId, $"/{fakeId}/");
    }

    public async Task SetSharedAsync(int spaceId)
    {
        var space = await _ctx.Spaces.SingleAsync(s => s.Id == spaceId);
        space.IsShared = true;
        await _ctx.SaveChangesAsync();
    }

    public PreAllocationService PreService(PermissionScopeContext? scope = null)
        => new(
            new PreAllocationRepository(_ctx, TestBusinessClock.Create()),
            new LeaseRepository(_ctx, TestBusinessClock.Create()),
            new SpaceRepository(_ctx, Clock),
            new TenantRepository(_ctx, TestBusinessClock.Create()),
            new SpaceLockRepository(_ctx),
            scope ?? TestScopes.Global(),
            new DummyCurrentUserContext(),
            Clock,
            new UnitOfWork(_ctx));

    public Task<int> CreatePreAsync(
        int spaceId, int tenantId, DateTime? start = null, DateTime? end = null, PermissionScopeContext? scope = null)
        => PreService(scope).CreateAsync(new CreatePreAllocationInput(
            spaceId, tenantId, start ?? Start, end ?? End, Clock.Now.AddDays(30)));

    public Task<PreAllocation> LoadPreAsync(int id)
        => _ctx.PreAllocations.AsNoTracking().SingleAsync(p => p.Id == id);

    public CreateLeaseDraftInput DraftInput(
        int tenantId,
        int[] spaceIds,
        int[]? shown = null,
        bool confirm = false,
        DateTime? start = null,
        DateTime? end = null)
        => new(
            spaceIds,
            tenantId,
            start ?? Start,
            end ?? End,
            DueDateRuleType.FixedDayOfMonth,
            10,
            "Kabul testi",
            Harness.Rates(Seed),
            Seed.ApplicantId,
            false,
            shown,
            confirm);

    public async Task<Lease> DraftAsync(
        int tenantId,
        int[] spaceIds,
        int[]? shown = null,
        bool confirm = false,
        DateTime? start = null,
        DateTime? end = null,
        LeaseServiceTestHarness? harness = null)
    {
        var lease = await (harness ?? Harness).CreateService(Seed.ApplicantId)
            .CreateDraftAsync(DraftInput(tenantId, spaceIds, shown, confirm, start, end));
        lease.CreatedBy = Seed.ApplicantId;
        await _ctx.SaveChangesAsync();
        await _ctx.Entry(lease).ReloadAsync();
        return lease;
    }

    public Task<LeasePreAllocationPreviewDto> PreviewAsync(
        int[] spaceIds, int tenantId, LeaseServiceTestHarness? harness = null)
        => (harness ?? Harness).CreateService(Seed.ApplicantId).GetPreAllocationPreviewAsync(
            new GetLeasePreAllocationPreviewInput(spaceIds, [tenantId], Start, End));

    public Task<IReadOnlyList<LeaseSpaceTreeNodeDto>> TreeAsync(
        int rootId, DateTime? start = null, DateTime? end = null, int? tenantId = null)
        => Harness.CreateService(Seed.ApplicantId).GetSpaceTreeAsync(
            new GetLeaseSpaceTreeInput(rootId, start ?? Start, end ?? End, tenantId, null));

    public async Task AddLeaseAsync(
        Space space, int tenantId, LeaseStatus status, DateTime start, DateTime end, DateTime? termination = null)
    {
        _ctx.Leases.Add(new Lease
        {
            LeaseNo = $"T-{Guid.NewGuid():N}"[..20],
            TenantId = tenantId,
            Status = status,
            StartDate = start,
            EndDate = end,
            TerminationDate = termination,
            Areas = [new LeaseArea { SpaceId = space.Id, RentedArea = 5m, SnapshotPath = space.Path }]
        });
        await _ctx.SaveChangesAsync();
    }
}
