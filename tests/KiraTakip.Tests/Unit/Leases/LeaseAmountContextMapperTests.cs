using KiraTakip.Models.Dtos.Lease;
using KiraTakip.Models.Entities;
using KiraTakip.Services.Leases;

namespace KiraTakip.Tests;

public class LeaseAmountContextMapperTests
{
    [Fact]
    public void FromLease_SelectsLowestAreaIdAndHandlesUnloadedSpace()
    {
        var lease = new Lease
        {
            Id = 1,
            TenantId = 2,
            StartDate = new DateTime(2026, 1, 1),
            LeaseGroupId = 3,
            IsRentFree = true,
            Areas =
            [
                new LeaseArea { Id = 5, SpaceId = 20, RentedArea = 120m, Space = new Space { Area = 200m } },
                new LeaseArea { Id = 4, SpaceId = 21, RentedArea = 90m }
            ]
        };

        var context = LeaseAmountContextMapper.FromLease(lease);

        Assert.Equal(new LeaseAmountContextDto(1, 2, true, lease.StartDate, true,
            new LeaseAmountPrimaryAreaDto(4, 21, 0m, 90m)), context);
    }

    [Fact]
    public void FromLease_WithoutAreas_LeavesPrimaryAreaEmpty()
    {
        var context = LeaseAmountContextMapper.FromLease(new Lease());

        Assert.Null(context.PrimaryArea);
        Assert.False(context.IsInLeaseGroup);
    }
}
