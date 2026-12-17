using KiraTakip.Infrastructure.Exceptions;
using KiraTakip.Infrastructure.Persistence;
using KiraTakip.Models.Common;
using KiraTakip.Models.Dtos.Reservation;
using KiraTakip.Models.Entities;
using KiraTakip.Models.Enums;
using KiraTakip.Data;
using KiraTakip.Repositories;
using KiraTakip.Repositories.Charges;
using KiraTakip.Repositories.Reservations;
using KiraTakip.Repositories.Tenants;
using KiraTakip.Services.Identity;
using KiraTakip.Services.Interfaces.Identity;
using KiraTakip.Services.Reservations;
using Microsoft.EntityFrameworkCore;

namespace KiraTakip.Tests.Integration.Security;

[Collection("Database collection")]
public sealed class ReservationScopeTests(DatabaseFixture fixture) : ScopeTestBase(fixture)
{
    private static readonly DateTime Start = new(2026, 10, 2, 10, 0, 0);
    private static readonly DateTime End = new(2026, 10, 2, 11, 0, 0);

    private sealed class FakeUser(int? tenantId, string userId) : ICurrentUserContext
    {
        public string? UserId => userId;
        public string? DisplayName => "Kapsam Kullanıcı";
        public string? EmailAddress => "scope@test.local";
        public UserType? UserType => tenantId.HasValue
            ? KiraTakip.Models.Enums.UserType.Tenant
            : KiraTakip.Models.Enums.UserType.Internal;
        public int? TenantId => tenantId;
        public bool IsKiraciUser => tenantId.HasValue;
    }

    private ReservationService Service(PermissionScopeContext scope, int? portalTenantId = null)
        => new(
            new ReservationRepository(Ctx),
            new ReservationRateOverrideRepository(Ctx),
            new ChargeRepository(Ctx),
            new ChargeTypeRepository(Ctx),
            new TenantRepository(Ctx, TestBusinessClock.Create()),
            ReservationBusinessRulesTestFactory.Create(scopeReader: scope),
            scope,
            new FakeUser(portalTenantId, Ctx.Users.Select(user => user.Id).First()),
            new TestCurrentUserPermissions(),
            new UnitOfWork(Ctx),
            new EfCoreConcurrencyViolationDetector(),
            new KiraTakip.Repositories.Spaces.SpaceLockRepository(Ctx));

    private ReservationService ReadService(PermissionScopeContext scope)
        => new(new ReservationRepository(Ctx), null!, null!, null!, null!,
            ReservationBusinessRulesTestFactory.Create(scopeReader: scope), scope, null!, null!, null!, null!, null!);

    private async Task<ScopeMatrix> SeedReservableAsync()
    {
        var matrix = await SeedAsync();
        matrix.ChildA1.Usage = SpaceUsage.Reservable;
        Ctx.RezervasyonTarifeler.Add(new ReservationRateOverride
        {
            SpaceId = matrix.RootA.Id,
            ChargeTypeId = matrix.ChargeType.Id,
            BillingPeriodMinutes = 60,
            PeriodRate = 100m
        });
        await Ctx.SaveChangesAsync();
        return matrix;
    }

    private static CreateReservationRequestInput CreateInput(ScopeMatrix matrix, int tenantId)
        => new(matrix.ChildA1.Id, tenantId, Start, End, "Toplantı", null, null, null, [], false);

    private static UpdateReservationInput UpdateInput(ScopeMatrix matrix, Reservation reservation, int tenantId, string title)
        => new(reservation.Id, matrix.ChildA1.Id, tenantId, Start, End, title, null, null, null, [],
            reservation.RowVersion.ToArray(), null);

    private Task<int> CountAsync(int spaceId)
        => Ctx.Reservations.CountAsync(reservation => reservation.SpaceId == spaceId);

    private async Task<Reservation> AddReservationAsync(ScopeMatrix matrix, int tenantId)
    {
        var reservation = new Reservation
        {
            ReservationNo = $"TEST-{Guid.NewGuid():N}"[..20],
            SpaceId = matrix.ChildA1.Id,
            ChargeTypeId = matrix.ChargeType.Id,
            TenantId = tenantId,
            StartDate = Start.AddDays(7),
            EndDate = End.AddDays(7),
            TotalDurationMinutes = 60,
            Status = ReservationStatus.PendingApproval,
            Title = "Eski kayıt"
        };
        Ctx.Reservations.Add(reservation);
        await Ctx.SaveChangesAsync();
        return reservation;
    }

    private async Task<int> StoredTenantIdAsync(int reservationId)
        => await Ctx.Reservations.AsNoTracking()
            .Where(reservation => reservation.Id == reservationId)
            .Select(reservation => reservation.TenantId)
            .SingleAsync();

    private async Task<string> StoredTitleAsync(int reservationId)
        => await Ctx.Reservations.AsNoTracking()
            .Where(reservation => reservation.Id == reservationId)
            .Select(reservation => reservation.Title)
            .SingleAsync();

    private async Task<Tenant> AddLeaselessTenantAsync()
    {
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var tenant = new Tenant
        {
            TenantCategory = TestTenantCategory.New(),
            TenantNo = $"RL-{suffix}",
            Name = $"Sözleşmesiz {suffix}"
        };
        Ctx.Tenants.Add(tenant);
        await Ctx.SaveChangesAsync();
        return tenant;
    }

    [Fact]
    public async Task Create_NarrowUserWithOutOfScopeTenant_IsRejectedAndDbUnchanged()
    {
        var matrix = await SeedReservableAsync();
        var before = await CountAsync(matrix.ChildA1.Id);

        var exception = await Assert.ThrowsAsync<BusinessValidationException>(() =>
            Service(matrix.ScopeA1()).CreateRequestAsync(CreateInput(matrix, matrix.B.Tenant.Id)));

        Assert.Equal("RESERVATION_TENANT_NOT_ACTIVE", exception.Code);
        Assert.Equal(before, await CountAsync(matrix.ChildA1.Id));
    }

    [Fact]
    public async Task Create_NarrowUserWithLeaselessTenant_IsRejectedAndDbUnchanged()
    {
        var matrix = await SeedReservableAsync();
        var tenant = await AddLeaselessTenantAsync();
        var before = await CountAsync(matrix.ChildA1.Id);

        var exception = await Assert.ThrowsAsync<BusinessValidationException>(() =>
            Service(matrix.ScopeA1()).CreateRequestAsync(CreateInput(matrix, tenant.Id)));

        Assert.Equal("RESERVATION_TENANT_NOT_ACTIVE", exception.Code);
        Assert.Equal(before, await CountAsync(matrix.ChildA1.Id));
    }

    [Fact]
    public async Task Create_NarrowUserWithInScopeTenant_Succeeds()
    {
        var matrix = await SeedReservableAsync();

        var id = await Service(matrix.ScopeA1()).CreateRequestAsync(CreateInput(matrix, matrix.A1.Tenant.Id));

        Assert.Equal(matrix.A1.Tenant.Id, await StoredTenantIdAsync(id));
    }

    [Fact]
    public async Task Create_GlobalUserWithAnyActiveTenant_Succeeds()
    {
        var matrix = await SeedReservableAsync();
        var leaseless = await AddLeaselessTenantAsync();
        var service = Service(matrix.ScopeGlobal());

        var outOfScopeId = await service.CreateRequestAsync(CreateInput(matrix, matrix.B.Tenant.Id));
        var leaselessId = await service.CreateRequestAsync(CreateInput(matrix, leaseless.Id));

        Assert.Equal(matrix.B.Tenant.Id, await StoredTenantIdAsync(outOfScopeId));
        Assert.Equal(leaseless.Id, await StoredTenantIdAsync(leaselessId));
    }

    [Fact]
    public async Task Update_NarrowUserChangingToOutOfScopeTenant_IsRejectedAndDbUnchanged()
    {
        var matrix = await SeedReservableAsync();
        var reservation = matrix.A1.Reservation;
        var originalTitle = await StoredTitleAsync(reservation.Id);

        var exception = await Assert.ThrowsAsync<BusinessValidationException>(() =>
            Service(matrix.ScopeA1()).UpdateAsync(UpdateInput(matrix, reservation, matrix.B.Tenant.Id, "Değişti")));

        Assert.Equal("RESERVATION_TENANT_NOT_ACTIVE", exception.Code);
        Assert.Equal(matrix.A1.Tenant.Id, await StoredTenantIdAsync(reservation.Id));
        Assert.Equal(originalTitle, await StoredTitleAsync(reservation.Id));
    }

    [Fact]
    public async Task Update_NarrowUserChangingToInScopeTenant_Succeeds()
    {
        var matrix = await SeedReservableAsync();
        var reservation = await AddReservationAsync(matrix, matrix.B.Tenant.Id);

        await Service(matrix.ScopeA1()).UpdateAsync(
            UpdateInput(matrix, reservation, matrix.A1.Tenant.Id, "Kiracı değişti"));

        Assert.Equal(matrix.A1.Tenant.Id, await StoredTenantIdAsync(reservation.Id));
    }

    [Fact]
    public async Task Update_NarrowUserKeepingUnchangedOutOfScopeTenant_Succeeds()
    {
        var matrix = await SeedReservableAsync();
        var reservation = await AddReservationAsync(matrix, matrix.B.Tenant.Id);

        await Service(matrix.ScopeA1()).UpdateAsync(
            UpdateInput(matrix, reservation, matrix.B.Tenant.Id, "Yeni başlık"));

        Assert.Equal(matrix.B.Tenant.Id, await StoredTenantIdAsync(reservation.Id));
        Assert.Equal("Yeni başlık", await StoredTitleAsync(reservation.Id));
    }

    [Fact]
    public async Task Create_PortalUserWithLeaselessOwnTenant_Succeeds()
    {
        var matrix = await SeedReservableAsync();
        var own = await AddLeaselessTenantAsync();

        var id = await Service(matrix.ScopeGlobal(), own.Id).CreateRequestAsync(CreateInput(matrix, own.Id));

        Assert.Equal(own.Id, await StoredTenantIdAsync(id));
    }

    [Fact]
    public async Task Create_PortalUserWithOtherTenantId_IsRejectedAndDbUnchanged()
    {
        var matrix = await SeedReservableAsync();
        var own = await AddLeaselessTenantAsync();
        var before = await CountAsync(matrix.ChildA1.Id);

        var exception = await Assert.ThrowsAsync<BusinessValidationException>(() =>
            Service(matrix.ScopeGlobal(), own.Id).CreateRequestAsync(CreateInput(matrix, matrix.A1.Tenant.Id)));

        Assert.Equal("RESERVATION_TENANT_NOT_ACTIVE", exception.Code);
        Assert.Equal(before, await CountAsync(matrix.ChildA1.Id));
    }

    [Fact]
    public async Task Update_PortalUserChangingToOtherTenantId_IsRejectedAndDbUnchanged()
    {
        var matrix = await SeedReservableAsync();
        var reservation = matrix.A1.Reservation;

        var exception = await Assert.ThrowsAsync<BusinessValidationException>(() =>
            Service(matrix.ScopeGlobal(), matrix.A1.Tenant.Id)
                .UpdateAsync(UpdateInput(matrix, reservation, matrix.A2.Tenant.Id, "Değişti")));

        Assert.Equal("RESERVATION_TENANT_NOT_ACTIVE", exception.Code);
        Assert.Equal(matrix.A1.Tenant.Id, await StoredTenantIdAsync(reservation.Id));
    }

    [Fact]
    public async Task List_GlobalUser_SeesAllReservations()
    {
        var matrix = await SeedAsync();
        var service = ReadService(matrix.ScopeGlobal());
        var expected = matrix.Sites.Select(site => site.Reservation.Id).ToArray();

        ScopeAssert.Contains((await service.GetAllAsync()).Select(item => item.Id), expected);
        var page = await service.GetPageAsync(new TableQuery { Size = 1000 });
        ScopeAssert.Contains(page.Items.Select(item => item.Id), expected);
    }

    [Fact]
    public async Task List_RootScope_SeesOnlySubtreeNotSiblingOrNumericPrefixRoot()
    {
        var matrix = await SeedAsync();
        var service = ReadService(matrix.ScopeA());
        var expected = new[] { matrix.A1.Reservation.Id, matrix.A2.Reservation.Id };

        ScopeAssert.Exactly((await service.GetAllAsync()).Select(item => item.Id), expected);
        var page = await service.GetPageAsync(new TableQuery { Size = 100 });
        ScopeAssert.Exactly(page.Items.Select(item => item.Id), expected);
        Assert.Equal(expected.Length, page.Total);
    }

    [Fact]
    public async Task List_LeafScope_HidesSiblingBranch()
    {
        var matrix = await SeedAsync();
        var service = ReadService(matrix.ScopeA1());

        ScopeAssert.Exactly((await service.GetAllAsync()).Select(item => item.Id), matrix.A1.Reservation.Id);
        var page = await service.GetPageAsync(new TableQuery { Size = 100 });
        ScopeAssert.Exactly(page.Items.Select(item => item.Id), matrix.A1.Reservation.Id);
        Assert.Equal(1, page.Total);
    }

    [Fact]
    public async Task List_ZeroRootScope_SeesNothing()
    {
        var matrix = await SeedAsync();
        var service = ReadService(matrix.ScopeNone());

        Assert.Empty(await service.GetAllAsync());
        var page = await service.GetPageAsync(new TableQuery { Size = 100 });
        Assert.Empty(page.Items);
        Assert.Equal(0, page.Total);
        Assert.Equal(0, await service.GetCancelledCountAsync());
    }

    [Fact]
    public async Task CancelledCount_NarrowScope_CountsOnlyScopedReservations()
    {
        var matrix = await SeedAsync();
        matrix.A1.Reservation.Status = ReservationStatus.Cancelled;
        matrix.B.Reservation.Status = ReservationStatus.Cancelled;
        await Ctx.SaveChangesAsync();

        Assert.Equal(1, await ReadService(matrix.ScopeA()).GetCancelledCountAsync());
        Assert.Equal(1, await ReadService(matrix.ScopeB()).GetCancelledCountAsync());
        Assert.True(await ReadService(matrix.ScopeGlobal()).GetCancelledCountAsync() >= 2);
    }

    [Fact]
    public async Task GetById_InScope_ReturnsReservation_OutOfScopeIsForbidden()
    {
        var matrix = await SeedAsync();
        var service = ReadService(matrix.ScopeA());

        var visible = await service.GetByIdAsync(new GetReservationByIdInput(matrix.A1.Reservation.Id));
        Assert.Equal(matrix.A1.Reservation.Id, visible.Id);

        foreach (var hidden in new[] { matrix.B.Reservation, matrix.Prefix.Reservation })
            await ScopeAssert.RejectsAsync(
                () => service.GetByIdAsync(new GetReservationByIdInput(hidden.Id)),
                ErrorType.Forbidden, "RESERVATION_OUT_OF_SCOPE");
    }

    [Fact]
    public async Task GetById_ZeroRootScope_IsForbidden()
    {
        var matrix = await SeedAsync();

        await ScopeAssert.RejectsAsync(
            () => ReadService(matrix.ScopeNone()).GetByIdAsync(new GetReservationByIdInput(matrix.A1.Reservation.Id)),
            ErrorType.Forbidden, "RESERVATION_OUT_OF_SCOPE");
    }

    [Fact]
    public async Task GetTenantById_PortalWithOtherTenantId_IsRejected()
    {
        var matrix = await SeedAsync();
        var own = await Service(matrix.ScopeGlobal(), matrix.A1.Tenant.Id).GetTenantByIdAsync(
            new GetTenantReservationByIdInput(matrix.A1.Reservation.Id));
        Assert.Equal(matrix.A1.Reservation.Id, own.Id);

        await ScopeAssert.RejectsAsync(
            () => Service(matrix.ScopeGlobal(), matrix.A2.Tenant.Id).GetTenantByIdAsync(
                new GetTenantReservationByIdInput(matrix.A1.Reservation.Id)),
            ErrorType.Forbidden, "RESERVATION_TENANT_SCOPE_VIOLATION");
    }

    [Fact]
    public async Task NumericPrefixScope_HidesPrefixRootReservations()
    {
        var matrix = await SeedAsync();
        var service = ReadService(matrix.ScopeNumericPrefix());
        var hidden = matrix.Prefix.Reservation.Id;

        Assert.DoesNotContain(hidden, (await service.GetAllAsync()).Select(item => item.Id));
        var page = await service.GetPageAsync(new TableQuery { Size = 1000 });
        Assert.DoesNotContain(hidden, page.Items.Select(item => item.Id));
        await ScopeAssert.RejectsAsync(
            () => service.GetByIdAsync(new GetReservationByIdInput(hidden)),
            ErrorType.Forbidden, "RESERVATION_OUT_OF_SCOPE");
    }
}
