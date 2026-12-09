using KiraTakip.Data;
using KiraTakip.Infrastructure.Exceptions;
using KiraTakip.Infrastructure.Transactions;
using KiraTakip.Models.Dtos.Lease;
using KiraTakip.Models.Entities;
using KiraTakip.Models.Enums;
using KiraTakip.Repositories.Interfaces.Leases;
using KiraTakip.Services.Interfaces.Leases;
using KiraTakip.Services.Interfaces.Settings;

namespace KiraTakip.Services.Leases;

public class LeaseExpirationService(
    ILeaseRepository leaseRepository,
    IUnitOfWork unitOfWork,
    IConcurrencyViolationDetector concurrencyDetector,
    IBusinessClock businessClock) : ILeaseExpirationService, ITransactionalService
{
    public Task<List<int>> FindCandidatesAsync(FindLeaseExpirationCandidatesInput input)
    {
        Guard.Against(
            input.BatchSize <= 0,
            "Sözleşme sona erme batch boyutu pozitif olmalıdır.",
            "LEASE_EXPIRATION_INVALID_BATCH_SIZE");
        return leaseRepository.GetExpiredActiveLeaseIdsAsync(businessClock.Today, input.BatchSize);
    }

    public async Task<bool> ExpireAsync(ExpireLeaseInput input)
    {
        Guard.Against(
            input.LeaseId <= 0,
            "Sözleşme bilgisi geçersizdir.",
            "LEASE_EXPIRATION_INVALID_ID");

        var lease = await leaseRepository.GetForExpirationAsync(input.LeaseId);
        if (lease == null
            || lease.Status != LeaseStatus.Active
            || lease.EndDate.Date >= businessClock.Today)
        {
            return false;
        }

        lease.Status = LeaseStatus.Ended;
        lease.ActivityLog.Add(new LeaseActivityLog
        {
            LeaseId = lease.Id,
            ActivityType = LeaseActivityType.Expiration,
            TransactionDate = businessClock.Now,
            Description = "Bitiş tarihi geçtiği için otomatik sona erdi.",
            OldEndDate = lease.EndDate,
            NewEndDate = lease.EndDate
        });

        try
        {
            await unitOfWork.SaveChangesAsync();
        }
        catch (Exception exception) when (concurrencyDetector.IsConcurrencyViolation(exception))
        {
            return false;
        }

        return true;
    }
}
