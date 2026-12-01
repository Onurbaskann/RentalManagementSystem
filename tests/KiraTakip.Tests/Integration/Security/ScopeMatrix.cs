using KiraTakip.Data;
using KiraTakip.Domain.Spaces;
using KiraTakip.Models.Entities;
using KiraTakip.Models.Enums;
using KiraTakip.Services.Identity;
using Microsoft.EntityFrameworkCore.Storage;

namespace KiraTakip.Tests.Integration.Security;

[Collection("Database collection")]
public abstract class ScopeTestBase : IDisposable
{
    private readonly IDbContextTransaction _transaction;

    protected ScopeTestBase(DatabaseFixture fixture)
    {
        Ctx = fixture.CreateContext();
        _transaction = Ctx.Database.BeginTransaction();
    }

    protected ApplicationDbContext Ctx { get; }

    public void Dispose()
    {
        _transaction.Rollback();
        _transaction.Dispose();
        Ctx.Dispose();
    }

    protected Task<ScopeMatrix> SeedAsync() => ScopeMatrix.CreateAsync(Ctx);
}

public sealed record ScopeSite(
    Space Space,
    Tenant Tenant,
    Lease Lease,
    Charge Charge,
    ChargeLineItem LineItem,
    PaymentAllocation Payment,
    Reservation Reservation);

/// <summary>
/// Kapsam matrisi tohumu: A kökü altında iki kardeş çocuk (A1, A2), ayrı B kökü ve Id'si en az iki haneli PrefixRoot
/// (ScopeNumericPrefix: Id'nin son hanesiz öneki; "/123/" kapsamı "/1234/" yolunu kapsamamalı).
/// Her alan için kiracı, sözleşme, tahakkuk, ödeme ve rezervasyon üretilir. Tüm veri test transaction'ında kalır.
/// </summary>
public sealed class ScopeMatrix
{
    public Space RootA { get; private set; } = null!;
    public Space ChildA1 { get; private set; } = null!;
    public Space ChildA2 { get; private set; } = null!;
    public Space RootB { get; private set; } = null!;
    public Space PrefixRoot { get; private set; } = null!;
    public ScopeSite A1 { get; private set; } = null!;
    public ScopeSite A2 { get; private set; } = null!;
    public ScopeSite B { get; private set; } = null!;
    public ScopeSite Prefix { get; private set; } = null!;
    public Lease TerminatedA1 { get; private set; } = null!;
    public Lease TerminatedB { get; private set; } = null!;
    public ChargeType ChargeType { get; private set; } = null!;
    public int StoreAccountId { get; private set; }
    public string UserId { get; private set; } = string.Empty;

    public IReadOnlyList<ScopeSite> Sites => [A1, A2, B, Prefix];

    public PermissionScopeContext ScopeA() => TestScopes.For(RootA.Path);
    public PermissionScopeContext ScopeA1() => TestScopes.For(ChildA1.Path);
    public PermissionScopeContext ScopeB() => TestScopes.For(RootB.Path);
    public PermissionScopeContext ScopeNumericPrefix() => TestScopes.For($"/{PrefixRoot.Id.ToString()[..^1]}/");
    public PermissionScopeContext ScopeNone() => TestScopes.For();
    public PermissionScopeContext ScopeGlobal() => TestScopes.Global();

    public static async Task<ScopeMatrix> CreateAsync(ApplicationDbContext ctx)
    {
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var matrix = new ScopeMatrix();

        var type = new SpaceType { Code = $"ST_{suffix}", Name = $"Kapsam Türü {suffix}" };
        var user = new ApplicationUser
        {
            Id = Guid.NewGuid().ToString(),
            UserName = $"scope-{suffix}@test.local",
            NormalizedUserName = $"SCOPE-{suffix}@TEST.LOCAL",
            Email = $"scope-{suffix}@test.local",
            NormalizedEmail = $"SCOPE-{suffix}@TEST.LOCAL",
            EmailConfirmed = true,
            IsActive = true
        };
        var chargeType = new ChargeType
        {
            Name = $"Kapsam Borç Tipi {suffix}",
            Code = $"SCT_{suffix}",
            IsActive = true,
            Behavior = ChargeTypeBehavior.UserManual
        };
        ctx.AddRange(type, user, chargeType);
        await ctx.SaveChangesAsync();
        matrix.ChargeType = chargeType;
        matrix.UserId = user.Id;
        matrix.StoreAccountId = await PaymentLineItemTestHelper.CreateStoreAccountAsync(ctx);

        var rootA = NewSpace(type, null, $"Kök A {suffix}");
        var rootB = NewSpace(type, null, $"Kök B {suffix}");
        var prefixRoot = NewSpace(type, null, $"Önek Kök {suffix}");
        ctx.Spaces.AddRange(rootA, rootB, prefixRoot);
        await ctx.SaveChangesAsync();
        var spare = new List<Space>();
        while (prefixRoot.Id < 10)
        {
            spare.Add(prefixRoot);
            prefixRoot = NewSpace(type, null, $"Önek Kök {suffix}");
            ctx.Spaces.Add(prefixRoot);
            await ctx.SaveChangesAsync();
        }
        rootA.Path = SpaceTreePolicy.BuildPath(null, rootA.Id);
        rootB.Path = SpaceTreePolicy.BuildPath(null, rootB.Id);
        prefixRoot.Path = SpaceTreePolicy.BuildPath(null, prefixRoot.Id);
        foreach (var extra in spare)
            extra.Path = SpaceTreePolicy.BuildPath(null, extra.Id);
        await ctx.SaveChangesAsync();

        var a1 = NewSpace(type, rootA, $"Alan A1 {suffix}");
        var a2 = NewSpace(type, rootA, $"Alan A2 {suffix}");
        ctx.Spaces.AddRange(a1, a2);
        await ctx.SaveChangesAsync();
        a1.Path = SpaceTreePolicy.BuildPath(rootA.Path, a1.Id);
        a2.Path = SpaceTreePolicy.BuildPath(rootA.Path, a2.Id);
        await ctx.SaveChangesAsync();

        matrix.RootA = rootA;
        matrix.RootB = rootB;
        matrix.PrefixRoot = prefixRoot;
        matrix.ChildA1 = a1;
        matrix.ChildA2 = a2;

        var tenants = new[] { "A1", "A2", "B", "P" }
            .Select(label => new Tenant
            {
                TenantCategory = TestTenantCategory.New(),
                TenantNo = $"SC{label}-{suffix}",
                Name = $"Kapsam Kiracı {label} {suffix}"
            }).ToArray();
        ctx.Tenants.AddRange(tenants);
        await ctx.SaveChangesAsync();

        var spaces = new[] { a1, a2, rootB, prefixRoot };
        var leases = new Lease[4];
        var reservations = new Reservation[4];
        for (var i = 0; i < 4; i++)
        {
            leases[i] = NewLease($"{suffix}{i}", tenants[i], spaces[i], LeaseStatus.Active);
            reservations[i] = new Reservation
            {
                ReservationNo = $"TEST-{Guid.NewGuid():N}"[..20],
                SpaceId = spaces[i].Id,
                ChargeTypeId = chargeType.Id,
                TenantId = tenants[i].Id,
                StartDate = new DateTime(2026, 10, 1, 9, 0, 0),
                EndDate = new DateTime(2026, 10, 1, 10, 0, 0),
                TotalDurationMinutes = 60,
                Status = ReservationStatus.PendingApproval,
                Title = $"Kapsam rezervasyonu {i}"
            };
        }
        matrix.TerminatedA1 = NewLease($"{suffix}T1", tenants[0], a1, LeaseStatus.Terminated);
        matrix.TerminatedB = NewLease($"{suffix}T2", tenants[2], rootB, LeaseStatus.Terminated);
        ctx.Leases.AddRange(leases);
        ctx.Leases.AddRange(matrix.TerminatedA1, matrix.TerminatedB);
        ctx.Reservations.AddRange(reservations);
        await ctx.SaveChangesAsync();

        var charges = new Charge[4];
        for (var i = 0; i < 4; i++)
        {
            charges[i] = new Charge
            {
                ChargeNo = $"TEST-{Guid.NewGuid():N}"[..20],
                TenantId = tenants[i].Id,
                SpaceId = spaces[i].Id,
                LeaseId = leases[i].Id,
                PeriodStart = new DateTime(2026, 1, 1),
                PeriodEnd = new DateTime(2026, 1, 31),
                DueDate = new DateTime(2026, 2, 5),
                ExpectedAmount = 1000m,
                TotalAmount = 1000m,
                PaidAmount = 0m,
                Status = ChargeStatus.Pending,
                LineItems =
                [
                    new ChargeLineItem
                    {
                        ChargeTypeId = chargeType.Id,
                        Description = "Kapsam kalemi",
                        Amount = 1000m,
                        TotalAmount = 1000m
                    }
                ]
            };
        }
        ctx.Charges.AddRange(charges);
        await ctx.SaveChangesAsync();

        var payments = new PaymentAllocation[4];
        for (var i = 0; i < 4; i++)
        {
            payments[i] = new PaymentAllocation
            {
                EntryDate = TestBusinessClock.Create().Now,
                PaymentNo = $"TEST-{Guid.NewGuid():N}"[..20],
                ChargeId = charges[i].Id,
                ChargeLineItemId = charges[i].LineItems.Single().Id,
                StoreAccountId = matrix.StoreAccountId,
                LeaseId = leases[i].Id,
                CreatedByUserId = user.Id,
                PaymentDate = new DateTime(2026, 2, 1),
                Amount = 500m,
                PaymentChannel = PaymentChannel.Eft,
                Status = PaymentStatus.PendingApproval
            };
        }
        ctx.PaymentAllocations.AddRange(payments);
        await ctx.SaveChangesAsync();

        ScopeSite Site(int i) => new(
            spaces[i], tenants[i], leases[i], charges[i], charges[i].LineItems.Single(), payments[i], reservations[i]);
        matrix.A1 = Site(0);
        matrix.A2 = Site(1);
        matrix.B = Site(2);
        matrix.Prefix = Site(3);
        return matrix;
    }

    private static Space NewSpace(SpaceType type, Space? parent, string name)
        => new()
        {
            ParentId = parent?.Id,
            SpaceTypeId = type.Id,
            Name = name,
            Code = $"S_{Guid.NewGuid():N}"[..20],
            Area = 100m,
            Depth = parent == null ? 0 : parent.Depth + 1
        };

    private static Lease NewLease(string no, Tenant tenant, Space space, LeaseStatus status)
        => new()
        {
            LeaseNo = $"TEST-{no}-{Guid.NewGuid():N}"[..20],
            TenantId = tenant.Id,
            StartDate = new DateTime(2026, 1, 1),
            EndDate = new DateTime(2026, 12, 31),
            Status = status,
            Areas = [new LeaseArea { SpaceId = space.Id, RentedArea = 50m, SnapshotPath = space.Path }]
        };
}
