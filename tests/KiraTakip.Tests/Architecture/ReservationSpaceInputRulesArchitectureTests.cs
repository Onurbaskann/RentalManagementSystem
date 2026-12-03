using KiraTakip.Data;
using KiraTakip.Domain.Reservations;
using KiraTakip.Domain.Spaces;
using KiraTakip.Models.Entities;
using Microsoft.EntityFrameworkCore;

namespace KiraTakip.Tests;

public class ReservationSpaceInputRulesArchitectureTests
{
    private static ApplicationDbContext ModelOnlyContext()
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlServer("Server=(localdb)\\mssqllocaldb;Database=ModelOnly;Trusted_Connection=True")
            .Options;
        return new ApplicationDbContext(
            options,
            new DummyHttpContextAccessor(),
            new DummyCurrentUserContext(),
            TestBusinessClock.Create());
    }

    private static int? MaxLength<TEntity>(ApplicationDbContext context, string property)
        => context.Model.FindEntityType(typeof(TEntity))!.FindProperty(property)!.GetMaxLength();

    [Fact]
    public void ReservationColumns_UseInputRulesLengths()
    {
        using var context = ModelOnlyContext();
        Assert.Equal(ReservationInputRules.OverrideReasonMaxLength, MaxLength<Reservation>(context, nameof(Reservation.LastModificationReason)));
        Assert.Equal(ReservationInputRules.AttendeeEmailMaxLength, MaxLength<ReservationAttendee>(context, nameof(ReservationAttendee.EmailAddress)));
        Assert.Equal(ReservationInputRules.AttendeeEmailMaxLength, MaxLength<ReservationAttendee>(context, nameof(ReservationAttendee.NormalizedEmailAddress)));
    }

    [Fact]
    public void RateRuleColumns_UseInputRulesLengths()
    {
        using var context = ModelOnlyContext();
        Assert.Equal(ReservationInputRules.RateRuleDescriptionMaxLength, MaxLength<ReservationRateOverride>(context, nameof(ReservationRateOverride.Description)));
    }

    [Fact]
    public void SpaceAddressColumns_UseInputRulesLengths()
    {
        using var context = ModelOnlyContext();
        Assert.Equal(SpaceAddressInputRules.CityMaxLength, MaxLength<SpaceAddress>(context, nameof(SpaceAddress.City)));
        Assert.Equal(SpaceAddressInputRules.DistrictMaxLength, MaxLength<SpaceAddress>(context, nameof(SpaceAddress.District)));
        Assert.Equal(SpaceAddressInputRules.NeighborhoodMaxLength, MaxLength<SpaceAddress>(context, nameof(SpaceAddress.Neighborhood)));
        Assert.Equal(SpaceAddressInputRules.AddressMaxLength, MaxLength<SpaceAddress>(context, nameof(SpaceAddress.Address)));
    }
}
