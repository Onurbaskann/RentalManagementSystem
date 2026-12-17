using KiraTakip.Data;
using KiraTakip.Domain.Reservations;
using KiraTakip.Infrastructure.Exceptions;
using KiraTakip.Infrastructure.Persistence;
using KiraTakip.Models.Dtos.Reservation;
using KiraTakip.Models.Entities;
using KiraTakip.Models.Enums;
using KiraTakip.Repositories.Reservations;
using KiraTakip.Repositories.Charges;
using KiraTakip.Repositories.Tenants;
using KiraTakip.Services.Identity;
using KiraTakip.Services.Interfaces.Identity;
using KiraTakip.Services.Reservations;
using KiraTakip.Tests.Integration.Security;
using Microsoft.EntityFrameworkCore;

namespace KiraTakip.Tests.Integration.Reservations;

[Collection("Database collection")]
public sealed class ReservationInputRulesServiceTests(DatabaseFixture fixture) : ScopeTestBase(fixture)
{
    private static readonly DateTime Start = new(2026, 10, 2, 10, 0, 0);
    private static readonly DateTime End = new(2026, 10, 2, 11, 0, 0);

    private sealed class FakeUser(string userId) : ICurrentUserContext
    {
        public string? UserId => userId;
        public string? DisplayName => "Kural Kullanıcı";
        public string? EmailAddress => "rules@test.local";
        public UserType? UserType => KiraTakip.Models.Enums.UserType.Internal;
        public int? TenantId => null;
        public bool IsKiraciUser => false;
    }

    private ReservationService Service(PermissionScopeContext scope)
        => new(
            new ReservationRepository(Ctx),
            new ReservationRateOverrideRepository(Ctx),
            new ChargeRepository(Ctx),
            new ChargeTypeRepository(Ctx),
            new TenantRepository(Ctx, TestBusinessClock.Create()),
            ReservationBusinessRulesTestFactory.Create(scopeReader: scope),
            scope,
            new FakeUser(Ctx.Users.Select(user => user.Id).First()),
            new TestCurrentUserPermissions(),
            new UnitOfWork(Ctx),
            new EfCoreConcurrencyViolationDetector(),
            new KiraTakip.Repositories.Spaces.SpaceLockRepository(Ctx));

    private async Task<(ScopeMatrix Matrix, Reservation Reservation)> SeedReservationAsync()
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
        var reservation = new Reservation
        {
            ReservationNo = $"TEST-{Guid.NewGuid():N}"[..20],
            SpaceId = matrix.ChildA1.Id,
            ChargeTypeId = matrix.ChargeType.Id,
            TenantId = matrix.A1.Tenant.Id,
            StartDate = Start.AddDays(7),
            EndDate = End.AddDays(7),
            TotalDurationMinutes = 60,
            Status = ReservationStatus.PendingApproval,
            Title = "Eski kayıt"
        };
        Ctx.Reservations.Add(reservation);
        await Ctx.SaveChangesAsync();
        return (matrix, reservation);
    }

    private static UpdateReservationInput UpdateInput(ScopeMatrix matrix, Reservation reservation, string? overrideReason)
        => new(reservation.Id, matrix.ChildA1.Id, matrix.A1.Tenant.Id, Start, End, "Yeni başlık", null, null, null, [],
            reservation.RowVersion.ToArray(), overrideReason);

    [Theory]
    [InlineData(451)]
    [InlineData(2000)]
    public async Task Update_OverrideReasonTooLong_RejectedWithoutWrite(int length)
    {
        var (matrix, reservation) = await SeedReservationAsync();

        var exception = await Assert.ThrowsAsync<BusinessValidationException>(() =>
            Service(matrix.ScopeGlobal()).UpdateAsync(UpdateInput(matrix, reservation, new string('a', length))));

        Assert.Equal("Reservation.OverrideReasonTooLong", exception.Code);
        Assert.Equal(nameof(UpdateReservationInput.OverrideReason), exception.Field);
        Ctx.ChangeTracker.Clear();
        var stored = await Ctx.Reservations.AsNoTracking().SingleAsync(item => item.Id == reservation.Id);
        Assert.Equal("Eski kayıt", stored.Title);
        Assert.Null(stored.LastModificationReason);
    }

    [Fact]
    public async Task Update_OverrideReasonAtLimit_Accepted()
    {
        var (matrix, reservation) = await SeedReservationAsync();

        await Service(matrix.ScopeGlobal()).UpdateAsync(
            UpdateInput(matrix, reservation, new string('a', ReservationInputRules.OverrideReasonMaxLength)));

        Ctx.ChangeTracker.Clear();
        var stored = await Ctx.Reservations.AsNoTracking().SingleAsync(item => item.Id == reservation.Id);
        Assert.Equal(ReservationInputRules.OverrideReasonMaxLength, stored.LastModificationReason!.Length);
    }

    private static SaveReservationRateRuleInput RuleInput(
        int free = 0, int billing = 60, string? description = null)
        => new(0, 0, 0, free, billing, 100m, 20m, description, true);

    private async Task AssertRuleRejectsAsync(SaveReservationRateRuleInput input, string code, string field)
    {
        var before = await Ctx.RezervasyonTarifeler.CountAsync();

        var exception = await Assert.ThrowsAsync<BusinessValidationException>(
            () => Service(TestScopes.Global()).SaveRateRuleAsync(input));

        Assert.Equal(code, exception.Code);
        Assert.Equal(field, exception.Field);
        Ctx.ChangeTracker.Clear();
        Assert.Equal(before, await Ctx.RezervasyonTarifeler.CountAsync());
    }

    private async Task AssertRulePassesInputChecksAsync(SaveReservationRateRuleInput input)
    {
        var exception = await Assert.ThrowsAsync<BusinessValidationException>(
            () => Service(TestScopes.Global()).SaveRateRuleAsync(input));

        Assert.Equal(nameof(SaveReservationRateRuleInput.SpaceId), exception.Field);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(1441)]
    public async Task SaveRateRule_FreeDurationOutOfRange_RejectedWithoutWrite(int minutes)
        => await AssertRuleRejectsAsync(
            RuleInput(free: minutes),
            "ReservationRateRule.FreeDurationOutOfRange",
            nameof(SaveReservationRateRuleInput.FreeDurationMinutes));

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    [InlineData(1441)]
    public async Task SaveRateRule_BillingPeriodOutOfRange_RejectedWithoutWrite(int minutes)
        => await AssertRuleRejectsAsync(
            RuleInput(billing: minutes),
            "ReservationRateRule.BillingPeriodOutOfRange",
            nameof(SaveReservationRateRuleInput.BillingPeriodMinutes));

    [Fact]
    public async Task SaveRateRule_DescriptionTooLong_RejectedWithoutWrite()
        => await AssertRuleRejectsAsync(
            RuleInput(description: new string('a', ReservationInputRules.RateRuleDescriptionMaxLength + 1)),
            "ReservationRateRule.DescriptionTooLong",
            nameof(SaveReservationRateRuleInput.Description));

    [Theory]
    [InlineData(0, 1)]
    [InlineData(1440, 1440)]
    public async Task SaveRateRule_BoundaryDurations_PassInputChecks(int free, int billing)
        => await AssertRulePassesInputChecksAsync(RuleInput(free, billing));

    [Fact]
    public async Task SaveRateRule_DescriptionAtLimit_PassesInputChecks()
        => await AssertRulePassesInputChecksAsync(
            RuleInput(description: new string('a', ReservationInputRules.RateRuleDescriptionMaxLength)));

    public static TheoryData<string, string, string> InvalidRateValues() => new()
    {
        { "-0.01", "20", "ReservationRateRule.PeriodRateNegative" },
        { "100.001", "20", "ReservationRateRule.PeriodRateTooManyDecimals" },
        { "10000000000000000", "20", "ReservationRateRule.PeriodRateTooLarge" },
        { "9999999999999999.99", "-0.01", "ReservationRateRule.KdvRateInvalid" },
        { "100", "100.01", "ReservationRateRule.KdvRateInvalid" },
        { "100", "20.555", "ReservationRateRule.KdvRateInvalid" }
    };

    [Theory]
    [MemberData(nameof(InvalidRateValues))]
    public async Task SaveRateRule_InvalidRates_RejectedWithRightFieldWithoutWrite(string periodRate, string kdvRate, string code)
    {
        var input = RuleInput() with
        {
            PeriodRate = decimal.Parse(periodRate, System.Globalization.CultureInfo.InvariantCulture),
            KdvRate = decimal.Parse(kdvRate, System.Globalization.CultureInfo.InvariantCulture)
        };

        await AssertRuleRejectsAsync(
            input,
            code,
            code.Contains("Kdv") ? nameof(SaveReservationRateRuleInput.KdvRate) : nameof(SaveReservationRateRuleInput.PeriodRate));
    }

    [Theory]
    [InlineData("0", "0")]
    [InlineData("0.01", "20.5")]
    [InlineData("9999999999999999.99", "100")]
    public async Task SaveRateRule_BoundaryRates_PassInputChecks(string periodRate, string kdvRate)
        => await AssertRulePassesInputChecksAsync(RuleInput() with
        {
            PeriodRate = decimal.Parse(periodRate, System.Globalization.CultureInfo.InvariantCulture),
            KdvRate = decimal.Parse(kdvRate, System.Globalization.CultureInfo.InvariantCulture)
        });

    private static ReservationContentPolicyInput Content(string email)
        => new("Başlık", null, null, null, [new ReservationAttendeePolicyInput("Kişi", email, true)]);

    [Fact]
    public void AttendeeEmail_AtLimit_Accepted()
    {
        var email = new string('a', ReservationInputRules.AttendeeEmailMaxLength - "@test.com".Length) + "@test.com";
        Assert.Equal(ReservationInputRules.AttendeeEmailMaxLength, email.Length);

        ReservationBusinessRulesTestFactory.Create().EnsureContentIsValid(Content(email));
    }

    [Theory]
    [InlineData("Ad <kisi@test.com>")]
    [InlineData("kisi")]
    [InlineData("")]
    public void AttendeeEmail_InvalidFormat_Rejected(string email)
        => AssertEmailRejected(email);

    [Fact]
    public void AttendeeEmail_AboveLimit_Rejected()
        => AssertEmailRejected(
            new string('a', ReservationInputRules.AttendeeEmailMaxLength - "@test.com".Length + 1) + "@test.com");

    private static void AssertEmailRejected(string email)
    {
        var exception = Assert.Throws<BusinessValidationException>(
            () => ReservationBusinessRulesTestFactory.Create().EnsureContentIsValid(Content(email)));

        Assert.Equal("RESERVATION_INVALID_ATTENDEE_EMAIL", exception.Code);
    }
}
