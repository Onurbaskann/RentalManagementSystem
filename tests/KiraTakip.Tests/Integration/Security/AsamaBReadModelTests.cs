using KiraTakip.Models.Common;
using KiraTakip.Models.Dtos;
using KiraTakip.Models.Dtos.Charge;
using KiraTakip.Models.Entities;
using KiraTakip.Models.Enums;
using KiraTakip.Repositories.Charges;
using KiraTakip.Repositories.Leases;
using KiraTakip.Repositories.Reservations;

namespace KiraTakip.Tests.Integration.Security;

// Aşama B: çok alanlı sözleşme detayı, tahakkuk kalemi DTO'su ve alan kırılımı, rezervasyonda okunur alan yolu.
[Collection("Database collection")]
public sealed class AsamaBReadModelTests(DatabaseFixture fixture) : ScopeTestBase(fixture)
{
    private static readonly SpaceAccessScope Global = new(true, []);

    private async Task<(Lease Lease, Charge Charge)> AddMultiAreaLeaseWithChargeAsync(ScopeMatrix matrix)
    {
        var uid = Guid.NewGuid().ToString("N")[..8];
        var monthlyType = new ChargeType
        {
            Name = $"AB Kira {uid}",
            Code = $"AB_{uid}",
            SortOrder = 1,
            Behavior = ChargeTypeBehavior.MonthlyFixed
        };
        Ctx.ChargeTypes.Add(monthlyType);

        var lease = new Lease
        {
            LeaseNo = $"AB-{uid}",
            TenantId = matrix.A1.Tenant.Id,
            StartDate = new DateTime(2026, 1, 1),
            EndDate = new DateTime(2026, 12, 31),
            Status = LeaseStatus.Active,
            Areas =
            [
                new LeaseArea { SpaceId = matrix.ChildA1.Id, RentedArea = 10m, SnapshotName = matrix.ChildA1.Name, SnapshotPath = "Kök A / A1" },
                new LeaseArea { SpaceId = matrix.ChildA2.Id, RentedArea = 20m, SnapshotName = matrix.ChildA2.Name, SnapshotPath = "Kök A / A2" }
            ]
        };
        Ctx.Leases.Add(lease);
        await Ctx.SaveChangesAsync();

        var areas = lease.Areas.OrderBy(area => area.Id).ToList();
        var charge = new Charge
        {
            ChargeNo = $"AB-{Guid.NewGuid():N}"[..20],
            TenantId = lease.TenantId,
            LeaseId = lease.Id,
            SourceType = ChargeSourceType.Lease,
            PeriodStart = new DateTime(2026, 3, 1),
            PeriodEnd = new DateTime(2026, 3, 31),
            DueDate = new DateTime(2026, 4, 5),
            ExpectedAmount = 360m,
            TotalAmount = 360m,
            Status = ChargeStatus.Pending,
            LineItems =
            [
                new ChargeLineItem
                {
                    ChargeTypeId = monthlyType.Id,
                    Description = "AB kira",
                    CalculationMethod = CalculationMethod.M2,
                    UnitValue = 10m,
                    Amount = 300m,
                    KdvRate = 20m,
                    KdvAmount = 60m,
                    TotalAmount = 360m,
                    Details =
                    [
                        new ChargeLineItemDetail { LeaseAreaId = areas[0].Id, CalculationMethod = CalculationMethod.M2, UnitValue = 10m, Multiplier = 10m, KdvRate = 20m, Amount = 100m, KdvAmount = 20m },
                        new ChargeLineItemDetail { LeaseAreaId = areas[1].Id, CalculationMethod = CalculationMethod.M2, UnitValue = 10m, Multiplier = 20m, KdvRate = 20m, Amount = 200m, KdvAmount = 40m }
                    ]
                }
            ]
        };
        Ctx.Charges.Add(charge);
        await Ctx.SaveChangesAsync();
        return (lease, charge);
    }

    [Fact]
    public async Task LeaseDetails_MultiAreaLease_ReturnsAllAreasInIdOrder()
    {
        var matrix = await SeedAsync();
        var (lease, _) = await AddMultiAreaLeaseWithChargeAsync(matrix);

        var detail = await new LeaseRepository(Ctx, TestBusinessClock.Create()).GetDetailsAsync(lease.Id, Global);

        Assert.NotNull(detail);
        Assert.True(detail.IsMultiArea);
        Assert.Equal([matrix.ChildA1.Id, matrix.ChildA2.Id], detail.Areas.Select(area => area.SpaceId));
        Assert.Equal(matrix.ChildA1.Id, detail.SpaceId);
        Assert.Equal(10m, detail.RentedArea);
        Assert.Equal(30m, detail.TotalRentedArea);
    }

    [Fact]
    public async Task CurrentLeaseCharge_ReturnsLineItemDtosWithAreaBreakdown()
    {
        var matrix = await SeedAsync();
        var (lease, _) = await AddMultiAreaLeaseWithChargeAsync(matrix);
        var repository = new ChargeRepository(Ctx);

        var current = await repository.GetCurrentLeaseChargeAsync(
            new GetCurrentLeaseChargeInput(lease.Id, new DateTime(2026, 3, 15)));
        var tenantData = await repository.GetTenantLeaseDataAsync(
            new GetTenantLeaseChargeDataInput(lease.TenantId, lease.Id, new DateTime(2026, 3, 15), IncludeHistory: true));

        foreach (var lineItems in new[] { current.LineItems, tenantData.CurrentCharge.LineItems })
        {
            var item = Assert.Single(lineItems);
            Assert.StartsWith("AB Kira", item.ChargeTypeName);
            Assert.Equal(60m, item.VatAmount);
            Assert.Equal([100m, 200m], item.Details.Select(detail => detail.Amount));
            Assert.Equal(["Kök A / A1", "Kök A / A2"], item.Details.Select(detail => detail.SpacePath));
        }
        Assert.Equal(new DateTime(2026, 3, 1), current.Period);
        Assert.Equal(2, tenantData.Charges.Single(charge => charge.LeaseId == lease.Id).LineItems.Single().Details.Count);
    }

    [Fact]
    public async Task CurrentLeaseCharge_WithoutCharge_ReturnsEmpty()
    {
        var matrix = await SeedAsync();
        var (lease, _) = await AddMultiAreaLeaseWithChargeAsync(matrix);

        var current = await new ChargeRepository(Ctx).GetCurrentLeaseChargeAsync(
            new GetCurrentLeaseChargeInput(lease.Id, new DateTime(2026, 2, 1)));

        Assert.Null(current.Period);
        Assert.Empty(current.LineItems);
    }

    [Fact]
    public async Task ChargeLists_FillLineItemAreaBreakdown()
    {
        var matrix = await SeedAsync();
        var (lease, charge) = await AddMultiAreaLeaseWithChargeAsync(matrix);
        var repository = new ChargeRepository(Ctx);

        var list = await repository.GetListAsync(lease.Id, Global);
        var page = await repository.GetPagedListAsync(new TableQuery { Size = 1000 }, lease.Id, Global);

        Assert.Equal(2, list.Single(item => item.Id == charge.Id).LineItems.Single().Details.Count);
        Assert.Equal(2, page.Items.Single(item => item.Id == charge.Id).LineItems.Single().Details.Count);
    }

    [Fact]
    public async Task ReservationSpaceOptions_CarryReadableNamePath()
    {
        var matrix = await SeedAsync();

        var options = await new ReservationRepository(Ctx).GetActiveSpaceOptionsAsync(Global);

        var child = options.Single(option => option.Id == matrix.ChildA1.Id);
        Assert.Equal($"{matrix.RootA.Name} / {matrix.ChildA1.Name}", child.NamePath);
        Assert.Equal(matrix.ChildA1.Path, child.Path);
        Assert.Equal(matrix.RootA.Name, options.Single(option => option.Id == matrix.RootA.Id).NamePath);
    }

    [Fact]
    public async Task ReservationList_CarriesReadableSpaceNamePath()
    {
        var matrix = await SeedAsync();
        var uid = Guid.NewGuid().ToString("N")[..8];
        var reservation = new Reservation
        {
            ReservationNo = $"AB-{uid}",
            SpaceId = matrix.ChildA1.Id,
            TenantId = matrix.A1.Tenant.Id,
            ChargeTypeId = matrix.ChargeType.Id,
            StartDate = new DateTime(2026, 5, 4, 10, 0, 0),
            EndDate = new DateTime(2026, 5, 4, 11, 0, 0),
            Status = ReservationStatus.Confirmed,
            Title = "AB toplantı"
        };
        Ctx.Reservations.Add(reservation);
        await Ctx.SaveChangesAsync();
        var repository = new ReservationRepository(Ctx);

        var page = await repository.GetTenantPagedListAsync(
            matrix.A1.Tenant.Id, new TableQuery { Size = 1000 }, Global);
        var byId = await repository.GetByIdAsync(reservation.Id);

        var expected = $"{matrix.RootA.Name} / {matrix.ChildA1.Name}";
        Assert.Equal(expected, page.Items.Single(item => item.Id == reservation.Id).SpaceNamePath);
        Assert.Equal(expected, byId!.SpaceNamePath);
    }

    // Belge listeleri entity olarak taşınıyor; genel entity temizliği paketinde DTO'ya geçecek. Liste yalnız küçülür.
    private static readonly HashSet<string> PendingEntityProperties =
    [
        "LeaseDetailsViewModel.Documents",
        "LeaseDetailsViewModel.DocumentTypes",
        "TenantLeaseDetailsViewModel.Documents",
        "TenantLeaseDetailsViewModel.DocumentTypes"
    ];

    [Fact]
    public void LeaseDetailReadModels_DoNotExposeEntities()
    {
        var entityNamespace = typeof(ChargeLineItem).Namespace!;
        Type[] models =
        [
            typeof(LeaseDetailDto),
            typeof(CurrentLeaseChargeDto),
            typeof(TenantLeaseChargeDataDto),
            typeof(KiraTakip.Web.Models.ViewModels.LeaseDetailsViewModel),
            typeof(KiraTakip.Web.Models.ViewModels.TenantLeaseDetailsViewModel)
        ];

        var offending = models
            .SelectMany(model => model.GetProperties().Select(property => (model, property)))
            .Where(pair => ReferencedTypes(pair.property.PropertyType).Any(type => type.Namespace == entityNamespace))
            .Select(pair => $"{pair.model.Name}.{pair.property.Name}")
            .ToList();

        Assert.True(
            offending.ToHashSet().SetEquals(PendingEntityProperties),
            $"Beklenen: {string.Join(", ", PendingEntityProperties.Order())} · Bulunan: {string.Join(", ", offending.Order())}");
    }

    private static IEnumerable<Type> ReferencedTypes(Type type)
    {
        yield return type;
        foreach (var argument in type.GetGenericArguments().SelectMany(ReferencedTypes))
            yield return argument;
    }
}
