using KiraTakip.Models.Dtos.Lease;
using KiraTakip.Models.Entities;

namespace KiraTakip.Services.Leases;

public static class LeaseAmountContextMapper
{
    public static LeaseAmountContextDto FromLease(Lease lease)
    {
        var primary = lease.Areas.OrderBy(area => area.Id).FirstOrDefault();
        return new LeaseAmountContextDto(
            lease.Id,
            lease.TenantId,
            lease.IsRentFree,
            lease.StartDate,
            lease.LeaseGroupId != null,
            primary == null
                ? null
                : new LeaseAmountPrimaryAreaDto(primary.Id, primary.SpaceId, primary.Space?.Area ?? 0m, primary.RentedArea));
    }
}
