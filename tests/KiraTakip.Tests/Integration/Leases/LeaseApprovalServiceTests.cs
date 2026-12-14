using Castle.DynamicProxy;
using KiraTakip.Data;
using KiraTakip.Infrastructure.Exceptions;
using KiraTakip.Infrastructure.Transactions;
using KiraTakip.Models.Dtos;
using KiraTakip.Models.Dtos.Lease;
using KiraTakip.Models.Entities;
using KiraTakip.Models.Enums;
using KiraTakip.Models.Constants;
using KiraTakip.Repositories.Charges;
using KiraTakip.Repositories.Payments;
using KiraTakip.Repositories.Documents;
using KiraTakip.Repositories.Identity;
using KiraTakip.Repositories.Leases;
using KiraTakip.Repositories.Pricing;
using KiraTakip.Repositories.Spaces;
using KiraTakip.Repositories.Tenants;
using KiraTakip.Services.Charges;
using KiraTakip.Services.Documents;
using KiraTakip.Services.Identity;
using KiraTakip.Services.Interfaces.Charges;
using KiraTakip.Services.Interfaces.Identity;
using KiraTakip.Services.Interfaces.Leases;
using KiraTakip.Services.Leases;
using KiraTakip.Services.Payments;
using KiraTakip.Services.Pricing;
using KiraTakip.Services.Reporting;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging.Abstractions;

namespace KiraTakip.Tests;

[Collection("Database collection")]
public class LeaseApprovalServiceTests : IDisposable
{
    private readonly ApplicationDbContext _context;
    private IDbContextTransaction? _transaction;

    public LeaseApprovalServiceTests(DatabaseFixture fixture)
    {
        _context = fixture.CreateContext();
        _transaction = _context.Database.BeginTransaction();
    }

    public void Dispose()
    {
        _transaction?.Rollback();
        _transaction?.Dispose();
        _context.Dispose();
    }

    [Fact]
    public async Task CreateDraft_ShouldPersistRatesAndHistoryWithoutFinancialRecords()
    {
        var seed = await SeedAsync();
        var lease = await CreateDraftAsync(seed);

        Assert.Equal(LeaseStatus.Draft, lease.Status);
        Assert.False(await _context.Charges.AnyAsync(charge => charge.LeaseId == lease.Id));
        Assert.False(await _context.SozlesmeIslemGecmisleri.AnyAsync(activity =>
            activity.LeaseId == lease.Id && activity.ActivityType == LeaseActivityType.Creation));
        Assert.Single(await _context.SozlesmeTarifeler.Where(rate => rate.LeaseId == lease.Id).ToListAsync());
        var history = Assert.Single(await _context.SozlesmeIncelemeGecmisleri
            .Where(item => item.LeaseId == lease.Id)
            .ToListAsync());
        Assert.Equal(LeaseReviewActionType.DraftCreated, history.ActionType);
        Assert.Equal(seed.ApplicantId, history.ActorUserId);
    }

    [Fact]
    public async Task RevisionAndResubmit_ShouldEnforceReasonOwnershipAndHistory()
    {
        var seed = await SeedAsync();
        var lease = await CreateDraftAsync(seed);
        var reviewer = CreateService(seed.ReviewerId);

        await Assert.ThrowsAsync<BusinessException>(() => reviewer.RequestRevisionAsync(
            new RequestLeaseRevisionInput(
                lease.Id,
                "   ",
                lease.RowVersion,
                seed.ReviewerId)));
        await Assert.ThrowsAsync<BusinessException>(() => reviewer.RequestRevisionAsync(
            new RequestLeaseRevisionInput(
                lease.Id,
                new string('x', 1001),
                lease.RowVersion,
                seed.ReviewerId)));
        await reviewer.RequestRevisionAsync(new RequestLeaseRevisionInput(
            lease.Id,
            "  Tarihleri düzeltin.  ",
            lease.RowVersion,
            seed.ReviewerId));
        await _context.Entry(lease).ReloadAsync();
        Assert.Equal(LeaseStatus.RevisionRequested, lease.Status);

        var approval1 = await ApprovalAsync(lease, seed.ReviewerId);
        await Assert.ThrowsAsync<BusinessException>(() => reviewer.ApproveAsync(
            approval1));

        var applicant = CreateService(seed.ApplicantId);
        await applicant.ResubmitRevisionAsync(new ResubmitLeaseRevisionInput(
            lease.Id,
            [seed.SpaceId],
            seed.TenantId,
            lease.StartDate,
            lease.EndDate.AddDays(1),
            lease.DueDateRuleType,
            lease.DueDay,
            "Güncellendi",
            Rates(seed),
            "Revizyon tamamlandı",
            lease.RowVersion,
            seed.ApplicantId));
        await _context.Entry(lease).ReloadAsync();

        Assert.Equal(LeaseStatus.Draft, lease.Status);
        var history = await _context.SozlesmeIncelemeGecmisleri
            .Where(item => item.LeaseId == lease.Id)
            .OrderBy(item => item.Id)
            .ToListAsync();
        Assert.Equal(3, history.Count);
        Assert.Equal("Tarihleri düzeltin.", history[1].Explanation);
        Assert.Equal(LeaseReviewActionType.Resubmitted, history[2].ActionType);

        await Assert.ThrowsAsync<BusinessException>(() => CreateService(seed.ReviewerId).UpdateDraftAsync(
            new UpdateLeaseDraftInput(
                lease.Id,
                [seed.SpaceId],
                seed.TenantId,
                lease.StartDate,
                lease.EndDate,
                lease.DueDateRuleType,
                lease.DueDay,
                lease.Description,
                Rates(seed),
                lease.RowVersion,
                seed.ReviewerId)));
        await reviewer.RequestRevisionAsync(new RequestLeaseRevisionInput(
            lease.Id,
            "İkinci revizyon turu",
            lease.RowVersion,
            seed.ReviewerId));
        await _context.Entry(lease).ReloadAsync();
        await applicant.ResubmitRevisionAsync(new ResubmitLeaseRevisionInput(
            lease.Id,
            [seed.SpaceId],
            seed.TenantId,
            lease.StartDate,
            lease.EndDate,
            lease.DueDateRuleType,
            lease.DueDay,
            lease.Description,
            Rates(seed),
            null,
            lease.RowVersion,
            seed.ApplicantId));
        Assert.Equal(
            2,
            await _context.SozlesmeIncelemeGecmisleri.CountAsync(historyItem =>
                historyItem.LeaseId == lease.Id
                && historyItem.ActionType == LeaseReviewActionType.RevisionRequested));
    }

    [Fact]
    public async Task Approval_ShouldWriteHistoryDatesInBusinessTime()
    {
        var seed = await SeedAsync();
        var lease = await CreateDraftAsync(seed);
        var requiredTypes = await _context.DocumentTypes
            .Where(type => type.TargetEntity == DocumentOwnerType.Lease
                && type.Required
                && type.IsActive)
            .ToListAsync();
        _context.Belgeler.AddRange(requiredTypes.Select(type => new Document
        {
            DocumentTypeId = type.Id,
            OwnerType = DocumentOwnerType.Lease,
            OwnerId = lease.Id,
            FileName = $"sozlesme-{type.Id}.pdf",
            MimeType = "application/pdf",
            FileSize = 10
        }));
        await _context.SaveChangesAsync();
        await _context.Entry(lease).ReloadAsync();

        await CreateService(seed.ReviewerId).ApproveAsync(await ApprovalAsync(lease, seed.ReviewerId));

        var businessNow = TestBusinessClock.Create().Now;
        var activityDate = await _context.SozlesmeIslemGecmisleri
            .Where(activity => activity.LeaseId == lease.Id && activity.ActivityType == LeaseActivityType.Creation)
            .Select(activity => activity.TransactionDate)
            .SingleAsync();
        var reviewDates = await _context.SozlesmeIncelemeGecmisleri
            .Where(history => history.LeaseId == lease.Id)
            .Select(history => history.ActionDate)
            .ToListAsync();

        Assert.NotEmpty(reviewDates);
        Assert.All(reviewDates.Append(activityDate), date =>
            Assert.True((businessNow - date).Duration() < TimeSpan.FromMinutes(5),
                $"{date:O} iş saatinde değil (iş saati {businessNow:O})."));
    }

    [Fact]
    public async Task Approval_ShouldRequireDocumentsAndCreateActiveFinancialRecords()
    {
        var seed = await SeedAsync();
        var requiredType = new DocumentType
        {
            Code = $"REQ_{seed.Suffix}",
            Name = "Zorunlu Sözleşme Belgesi",
            TargetEntity = DocumentOwnerType.Lease,
            Required = true,
            IsActive = true
        };
        _context.DocumentTypes.Add(requiredType);
        await _context.SaveChangesAsync();
        var lease = await CreateDraftAsync(seed);
        var reviewer = CreateService(seed.ReviewerId);

        var approval2 = await ApprovalAsync(lease, seed.ReviewerId);
        await Assert.ThrowsAnyAsync<BusinessException>(() => reviewer.ApproveAsync(
            approval2));

        var requiredTypes = await _context.DocumentTypes
            .Where(type => type.TargetEntity == DocumentOwnerType.Lease
                && type.Required
                && type.IsActive)
            .ToListAsync();
        _context.Belgeler.AddRange(requiredTypes.Select(type => new Document
        {
            DocumentTypeId = type.Id,
            OwnerType = DocumentOwnerType.Lease,
            OwnerId = lease.Id,
            FileName = $"sozlesme-{type.Id}.pdf",
            MimeType = "application/pdf",
            FileSize = 10
        }));
        await _context.SaveChangesAsync();
        await _context.Entry(lease).ReloadAsync();

        await reviewer.ApproveAsync(await ApprovalAsync(lease, seed.ReviewerId));
        await _context.Entry(lease).ReloadAsync();

        Assert.Equal(LeaseStatus.Active, lease.Status);
        Assert.Single(await _context.SozlesmeIslemGecmisleri.Where(activity =>
            activity.LeaseId == lease.Id && activity.ActivityType == LeaseActivityType.Creation).ToListAsync());
        Assert.Single(await _context.SozlesmeIncelemeGecmisleri.Where(history =>
            history.LeaseId == lease.Id && history.ActionType == LeaseReviewActionType.Approved).ToListAsync());
        var charges = await _context.Charges
            .Include(charge => charge.LineItems)
            .Where(charge => charge.LeaseId == lease.Id)
            .ToListAsync();
        Assert.NotEmpty(charges);
        Assert.All(charges, charge => Assert.NotEmpty(charge.LineItems));
        var approval3 = await ApprovalAsync(lease, seed.ReviewerId);
        await Assert.ThrowsAsync<BusinessException>(() => reviewer.ApproveAsync(
            approval3));
        await Assert.ThrowsAsync<BusinessException>(() => reviewer.DeleteDraftAsync(
            new DeleteLeaseDraftInput(
                lease.Id,
                "Aktif kayıt silinemez",
                lease.RowVersion,
                seed.ReviewerId)));
    }

    [Fact]
    public async Task Approval_ShouldAllowRentFreeLeaseAndKeepOtherChargeTypes()
    {
        var seed = await SeedAsync();
        var lease = await CreateDraftAsync(
            seed,
            isRentFree: true,
            rates: [new LeaseRateOverrideInput(
                seed.ChargeTypeId,
                250,
                CalculationMethod.Fixed,
                0)]);
        await AddAllRequiredDocumentsAsync(lease.Id);

        await CreateService(seed.ReviewerId).ApproveAsync(await ApprovalAsync(lease, seed.ReviewerId));

        var storedLease = await _context.Leases.SingleAsync(item => item.Id == lease.Id);
        var lineItems = await _context.ChargeLineItems
            .Include(item => item.ChargeType)
            .Where(item => item.Charge.LeaseId == lease.Id)
            .ToListAsync();

        Assert.True(storedLease.IsRentFree);
        Assert.NotEmpty(lineItems);
        Assert.DoesNotContain(lineItems, item => item.ChargeType.Code == BorcTipiConsts.Kira);
        Assert.Contains(lineItems, item => item.ChargeTypeId == seed.ChargeTypeId);
        Assert.All(
            await _context.Charges.Where(charge => charge.LeaseId == lease.Id).ToListAsync(),
            charge => Assert.True(charge.TotalAmount > 0));
    }

    [Fact]
    public async Task Approval_ShouldNotCreateZeroAmountChargesForRentFreeLease()
    {
        var seed = await SeedAsync();
        var generationTypes = await _context.ChargeTypes
            .Where(type => type.Behavior == ChargeTypeBehavior.MonthlyFixed
                || type.Behavior == ChargeTypeBehavior.FirstMonthOneTime)
            .ToListAsync();
        foreach (var chargeType in generationTypes.Where(type =>
                     type.Code != BorcTipiConsts.Kira))
            chargeType.IsActive = false;
        await _context.SaveChangesAsync();

        var lease = await CreateDraftAsync(seed, isRentFree: true, rates: []);
        await AddAllRequiredDocumentsAsync(lease.Id);
        await CreateService(seed.ReviewerId).ApproveAsync(await ApprovalAsync(lease, seed.ReviewerId));

        Assert.Equal(LeaseStatus.Active, lease.Status);
        Assert.False(await _context.Charges.AnyAsync(charge => charge.LeaseId == lease.Id));
    }

    [Fact]
    public async Task RentFreeDraft_ShouldRejectRentRateOverride()
    {
        var seed = await SeedAsync();

        var exception = await Assert.ThrowsAsync<BusinessValidationException>(() =>
            CreateDraftAsync(seed, isRentFree: true, rates: Rates(seed)));

        Assert.Equal("Lease.RentFreeRentRateForbidden", exception.Code);
    }

    [Fact]
    public async Task CreateDraft_ShouldRejectSecondOpenApplicationForSameUnit()
    {
        var seed = await SeedAsync();
        await CreateDraftAsync(seed);

        var exception = await Assert.ThrowsAsync<BusinessValidationException>(() =>
            CreateDraftAsync(seed, startDate: new DateTime(2027, 1, 1), endDate: new DateTime(2027, 2, 28)));

        Assert.Equal("Lease.OpenApplicationConflict", exception.Code);
    }

    [Fact]
    public async Task Approval_ShouldRejectPaidLeaseWithoutPositiveRentRate()
    {
        var seed = await SeedAsync();
        var lease = await CreateDraftAsync(seed, rates: []);
        await AddAllRequiredDocumentsAsync(lease.Id);

        var approvalInput = await ApprovalAsync(lease, seed.ReviewerId);
        var exception = await Assert.ThrowsAsync<BusinessException>(() =>
            CreateService(seed.ReviewerId).ApproveAsync(approvalInput));

        Assert.Equal("Lease.PositiveRentRateRequired", exception.Code);
        Assert.Equal(LeaseStatus.Draft, lease.Status);
    }

    [Fact]
    public async Task Approval_ShouldRejectPaidLeaseWhenRentChargeTypeIsInactive()
    {
        var seed = await SeedAsync();
        var lease = await CreateDraftAsync(seed, rates: []);
        await AddAllRequiredDocumentsAsync(lease.Id);
        var rentChargeType = await _context.ChargeTypes.SingleAsync(type =>
            type.Id == seed.RentChargeTypeId);
        rentChargeType.IsActive = false;
        await _context.SaveChangesAsync();
        await _context.Entry(lease).ReloadAsync();

        var approvalInput = await ApprovalAsync(lease, seed.ReviewerId);
        var exception = await Assert.ThrowsAsync<BusinessException>(() =>
            CreateService(seed.ReviewerId).ApproveAsync(approvalInput));

        Assert.Equal("Lease.ActiveRentChargeTypeRequired", exception.Code);
        Assert.Equal(LeaseStatus.Draft, lease.Status);
    }

    [Fact]
    public async Task DeleteDraft_ShouldRequireReasonAndSoftDeleteDependentsButKeepHistory()
    {
        var seed = await SeedAsync();
        var lease = await CreateDraftAsync(seed);
        var optionalType = new DocumentType
        {
            Code = $"OPT_{seed.Suffix}",
            Name = "İsteğe Bağlı Belge",
            TargetEntity = DocumentOwnerType.Lease,
            IsActive = true
        };
        _context.DocumentTypes.Add(optionalType);
        await _context.SaveChangesAsync();
        var document = new Document
        {
            DocumentTypeId = optionalType.Id,
            OwnerType = DocumentOwnerType.Lease,
            OwnerId = lease.Id,
            FileName = "ek.pdf",
            MimeType = "application/pdf",
            FileSize = 5
        };
        _context.Belgeler.Add(document);
        await _context.SaveChangesAsync();
        await _context.Entry(lease).ReloadAsync();
        var reviewer = CreateService(seed.ReviewerId);

        await Assert.ThrowsAsync<BusinessException>(() => reviewer.DeleteDraftAsync(
            new DeleteLeaseDraftInput(
                lease.Id,
                " ",
                lease.RowVersion,
                seed.ReviewerId)));
        await reviewer.DeleteDraftAsync(new DeleteLeaseDraftInput(
            lease.Id,
            "  Başvuru mükerrer. ",
            lease.RowVersion,
            seed.ReviewerId));

        var deletedLease = await _context.Leases.IgnoreQueryFilters().SingleAsync(item => item.Id == lease.Id);
        Assert.True(deletedLease.IsDeleted);
        Assert.All(
            await _context.SozlesmeTarifeler.IgnoreQueryFilters().Where(rate => rate.LeaseId == lease.Id).ToListAsync(),
            rate => Assert.True(rate.IsDeleted));
        Assert.True((await _context.Belgeler.IgnoreQueryFilters().SingleAsync(item => item.Id == document.Id)).IsDeleted);
        var deletedHistory = await _context.SozlesmeIncelemeGecmisleri
            .SingleAsync(history => history.LeaseId == lease.Id
                && history.ActionType == LeaseReviewActionType.Deleted);
        Assert.Equal("Başvuru mükerrer.", deletedHistory.Explanation);
    }

    [Fact]
    public async Task Draft_ShouldRejectOutOfScopeAndActiveOnlyOperations()
    {
        var seed = await SeedAsync();
        var lease = await CreateDraftAsync(seed);
        var reviewer = CreateService(seed.ReviewerId);
        var outOfScopeReviewer = CreateService(seed.ReviewerId, scopeContext: TestScopes.For());

        await Assert.ThrowsAsync<BusinessException>(() => outOfScopeReviewer.RequestRevisionAsync(
            new RequestLeaseRevisionInput(
                lease.Id,
                "Düzeltin",
                lease.RowVersion,
                seed.ReviewerId)));
        await Assert.ThrowsAsync<BusinessException>(() => outOfScopeReviewer.ApproveAsync(
            new ApproveLeaseInput(
                lease.Id,
                null,
                lease.RowVersion,
                seed.ReviewerId)));
        await Assert.ThrowsAsync<BusinessException>(() => outOfScopeReviewer.DeleteDraftAsync(
            new DeleteLeaseDraftInput(
                lease.Id,
                "Silinsin",
                lease.RowVersion,
                seed.ReviewerId)));
        await Assert.ThrowsAsync<BusinessException>(() => reviewer.ExtendAsync(new ExtendLeaseInput(
            lease.Id,
            lease.EndDate.AddMonths(1),
            false,
            0,
            null,
            null,
            false,
            [])));
        await Assert.ThrowsAsync<BusinessException>(() => reviewer.TerminateAsync(new TerminateLeaseInput(
            lease.Id,
            DateTime.Today,
            "Test",
            null)));
        await Assert.ThrowsAsync<BusinessException>(() => reviewer.RegenerateAsync(new RegenerateLeaseInput(
            lease.Id,
            lease.StartDate,
            false,
            [])));
        await Assert.ThrowsAsync<BusinessException>(() => reviewer.UpdateDueDateAsync(
            new UpdateLeaseDueDateInput(
                lease.Id,
                DueDateRuleType.FixedDayOfMonth,
                15,
                null)));
        await Assert.ThrowsAsync<BusinessException>(() => CreateChargeGenerationService()
            .GenerateForLeaseAsync(new GenerateLeaseChargesInput(lease.Id)));
    }

    [Fact]
    public async Task Applicant_ShouldBeAllowedToApproveOwnApplication()
    {
        var seed = await SeedAsync();
        var lease = await CreateDraftAsync(seed);
        await AddAllRequiredDocumentsAsync(lease.Id);
        await _context.Entry(lease).ReloadAsync();

        await CreateService(seed.ApplicantId).ApproveAsync(await ApprovalAsync(lease, seed.ApplicantId));

        Assert.Equal(LeaseStatus.Active, lease.Status);
        Assert.Single(await _context.SozlesmeIncelemeGecmisleri
            .Where(history => history.LeaseId == lease.Id
                && history.ActionType == LeaseReviewActionType.Approved
                && history.ActorUserId == seed.ApplicantId)
            .ToListAsync());
    }

    [Fact]
    public async Task Applicant_ShouldBeAllowedToRequestRevisionOnOwnApplication()
    {
        var seed = await SeedAsync();
        var lease = await CreateDraftAsync(seed);

        await CreateService(seed.ApplicantId).RequestRevisionAsync(new RequestLeaseRevisionInput(
            lease.Id,
            "Kendi revizyonum",
            lease.RowVersion,
            seed.ApplicantId));
        await _context.Entry(lease).ReloadAsync();

        Assert.Equal(LeaseStatus.RevisionRequested, lease.Status);
    }

    [Fact]
    public async Task Applicant_ShouldBeAllowedToDeleteOwnApplication()
    {
        var seed = await SeedAsync();
        var lease = await CreateDraftAsync(seed);

        await CreateService(seed.ApplicantId).DeleteDraftAsync(new DeleteLeaseDraftInput(
            lease.Id,
            "Kendi başvurum silinsin",
            lease.RowVersion,
            seed.ApplicantId));

        Assert.True(lease.IsDeleted);
    }

    [Fact]
    public async Task SuperAdmin_ShouldBeAllowedToReviewOwnApplication()
    {
        var revisionSeed = await SeedAsync();
        var revisionLease = await CreateDraftAsync(revisionSeed);
        var revisionAdmin = CreateService(revisionSeed.ApplicantId, isSuperAdmin: true);

        await revisionAdmin.RequestRevisionAsync(new RequestLeaseRevisionInput(
            revisionLease.Id,
            "Süper admin revizyon kontrolü",
            revisionLease.RowVersion,
            revisionSeed.ApplicantId));
        Assert.Equal(LeaseStatus.RevisionRequested, revisionLease.Status);

        await revisionAdmin.DeleteDraftAsync(new DeleteLeaseDraftInput(
            revisionLease.Id,
            "Süper admin silme kontrolü",
            revisionLease.RowVersion,
            revisionSeed.ApplicantId));
        Assert.True(revisionLease.IsDeleted);

        var approvalSeed = await SeedAsync();
        var approvalLease = await CreateDraftAsync(approvalSeed);
        await AddAllRequiredDocumentsAsync(approvalLease.Id);
        var approvalAdmin = CreateService(approvalSeed.ApplicantId, isSuperAdmin: true);

        await approvalAdmin.ApproveAsync(await ApprovalAsync(approvalLease, approvalSeed.ApplicantId));
        Assert.Equal(LeaseStatus.Active, approvalLease.Status);
        Assert.Contains(await _context.SozlesmeIncelemeGecmisleri
            .Where(history => history.LeaseId == approvalLease.Id)
            .ToListAsync(), history => history.ActionType == LeaseReviewActionType.Approved);
    }

    [Fact]
    public async Task Decisions_ShouldRejectStaleRowVersionAndActiveUnitConflict()
    {
        var seed = await SeedAsync();
        var lease = await CreateDraftAsync(seed);
        var staleVersion = lease.RowVersion.ToArray();
        lease.Description = "Başka kullanıcı güncelledi";
        await _context.SaveChangesAsync();

        var reviewer = CreateService(seed.ReviewerId);
        await Assert.ThrowsAsync<BusinessException>(() => reviewer.RequestRevisionAsync(
            new RequestLeaseRevisionInput(
                lease.Id,
                "Düzeltin",
                staleVersion,
                seed.ReviewerId)));

        var conflict = new Lease
        {
            Areas = [Area(seed)],
            TenantId = seed.TenantId,
            Status = LeaseStatus.Active,
            StartDate = new DateTime(2026, 10, 15),
            EndDate = new DateTime(2026, 12, 31)
        };
        _context.Leases.Add(conflict);
        await _context.SaveChangesAsync();
        await _context.Entry(lease).ReloadAsync();

        var approval4 = await ApprovalAsync(lease, seed.ReviewerId);
        var ex = await Assert.ThrowsAnyAsync<BusinessException>(() => reviewer.ApproveAsync(
            approval4));
        Assert.Equal(LeaseErrorCodes.SpaceOccupied, ex.Code);
        Assert.Equal(LeaseStatus.Draft, lease.Status);
    }

    [Fact]
    public async Task CreateDraft_ShouldRejectOverlappingRangeButAllowNonOverlappingRanges()
    {
        var seed = await SeedAsync();
        _context.Leases.Add(new Lease
        {
            Areas = [Area(seed)],
            TenantId = seed.TenantId,
            Status = LeaseStatus.Active,
            StartDate = new DateTime(2026, 9, 1),
            EndDate = new DateTime(2026, 10, 31)
        });
        await _context.SaveChangesAsync();

        var ex = await Assert.ThrowsAnyAsync<BusinessException>(() => CreateDraftAsync(
            seed,
            startDate: new DateTime(2026, 10, 31),
            endDate: new DateTime(2026, 12, 31)));
        Assert.Equal(LeaseErrorCodes.SpaceOccupied, ex.Code);

        var after = await CreateDraftAsync(
            seed,
            startDate: new DateTime(2026, 11, 1),
            endDate: new DateTime(2026, 12, 31));
        Assert.Equal(LeaseStatus.Draft, after.Status);
        after.Status = LeaseStatus.Ended;
        await _context.SaveChangesAsync();

        var before = await CreateDraftAsync(
            seed,
            startDate: new DateTime(2026, 6, 1),
            endDate: new DateTime(2026, 8, 31));
        Assert.Equal(LeaseStatus.Draft, before.Status);
    }

    [Fact]
    public async Task DeleteDraft_ShouldRejectUnexpectedCharges()
    {
        var seed = await SeedAsync();
        var lease = await CreateDraftAsync(seed);
        _context.Charges.Add(new Charge
        {
            ChargeNo = $"TEST-{Guid.NewGuid():N}"[..20],
            TenantId = seed.TenantId,
            SpaceId = seed.SpaceId,
            LeaseId = lease.Id,
            PeriodStart = new DateTime(2026, 9, 1),
            PeriodEnd = new DateTime(2026, 9, 30),
            DueDate = new DateTime(2026, 9, 10),
            ExpectedAmount = 10,
            TotalAmount = 10,
            SourceType = ChargeSourceType.Lease
        });
        await _context.SaveChangesAsync();
        await _context.Entry(lease).ReloadAsync();

        await Assert.ThrowsAsync<BusinessException>(() => CreateService(seed.ReviewerId)
            .DeleteDraftAsync(new DeleteLeaseDraftInput(
                lease.Id,
                "Silinsin",
                lease.RowVersion,
                seed.ReviewerId)));
        Assert.False(lease.IsDeleted);
    }

    [Fact]
    public async Task ApprovalFailure_ShouldRollbackStatusHistoryAndActivityThroughProxy()
    {
        var seed = await SeedAsync();
        var lease = await CreateDraftAsync(seed);
        await AddAllRequiredDocumentsAsync(lease.Id);
        await _context.Entry(lease).ReloadAsync();

        await _transaction!.CommitAsync();
        await _transaction.DisposeAsync();
        _transaction = null;

        try
        {
            var realGeneration = CreateChargeGenerationService();
            var target = CreateService(
                seed.ReviewerId,
                new FailingChargeGenerationService(realGeneration));
            var interceptor = new TransactionInterceptor(
                _context,
                NullLogger<TransactionInterceptor>.Instance);
            var proxy = new ProxyGenerator().CreateInterfaceProxyWithTarget<ILeaseService>(
                target,
                interceptor.ToInterceptor());

            var approval5 = await ApprovalAsync(lease, seed.ReviewerId);
            await Assert.ThrowsAsync<InvalidOperationException>(() => proxy.ApproveAsync(
                approval5));
            _context.ChangeTracker.Clear();

            var storedLease = await _context.Leases.SingleAsync(item => item.Id == lease.Id);
            Assert.Equal(LeaseStatus.Draft, storedLease.Status);
            Assert.False(await _context.SozlesmeIncelemeGecmisleri.AnyAsync(history =>
                history.LeaseId == lease.Id && history.ActionType == LeaseReviewActionType.Approved));
            Assert.False(await _context.SozlesmeIslemGecmisleri.AnyAsync(activity =>
                activity.LeaseId == lease.Id && activity.ActivityType == LeaseActivityType.Creation));
            Assert.False(await _context.Charges.AnyAsync(charge => charge.LeaseId == lease.Id));
        }
        finally
        {
            await CleanupCommittedSeedAsync(seed);
        }
    }

    [Fact]
    public async Task Extend_EndedLease_ShouldReactivateAndGenerateMissingCharges()
    {
        var seed = await SeedAsync();
        var (lease, oldEnd) = await CreateEndedLeaseAsync(seed);
        var newEnd = DateTime.Today.AddMonths(2);

        await CreateService(seed.ReviewerId).ExtendAsync(ExtendInput(
            lease.Id, newEnd, await ExtensionDecisions.ForLeaseAsync(_context, lease.Id, newEnd)));
        await _context.Entry(lease).ReloadAsync();

        Assert.Equal(LeaseStatus.Active, lease.Status);
        Assert.Equal(newEnd, lease.EndDate);
        Assert.Contains(await _context.Charges
            .Where(charge => charge.LeaseId == lease.Id)
            .Select(charge => charge.PeriodStart)
            .ToListAsync(), start => start > oldEnd);
    }

    [Fact]
    public async Task Extend_EndedLease_ShouldRejectPastEndDate()
    {
        var seed = await SeedAsync();
        var (lease, oldEnd) = await CreateEndedLeaseAsync(seed);

        var ex = await Assert.ThrowsAnyAsync<BusinessException>(() => CreateService(seed.ReviewerId)
            .ExtendAsync(ExtendInput(lease.Id, oldEnd.AddDays(5))));

        Assert.Equal("Lease.ExtendEndedRequiresFutureEnd", ex.Code);
    }

    [Fact]
    public async Task Extend_StandaloneLease_ShouldSucceedWhenUnitAreaChanged()
    {
        var seed = await SeedAsync();
        var (lease, _) = await CreateEndedLeaseAsync(seed);
        var space = await _context.Spaces.SingleAsync(item => item.Id == seed.SpaceId);
        space.Area = 80;
        await _context.SaveChangesAsync();
        _context.ChangeTracker.Clear();
        var newEnd = DateTime.Today.AddMonths(2);

        await CreateService(seed.ReviewerId).ExtendAsync(ExtendInput(
            lease.Id, newEnd, await ExtensionDecisions.ForLeaseAsync(_context, lease.Id, newEnd)));
        _context.ChangeTracker.Clear();

        var reloaded = await _context.Leases.SingleAsync(item => item.Id == lease.Id);
        Assert.Equal(LeaseStatus.Active, reloaded.Status);
        Assert.Equal(newEnd, reloaded.EndDate);
    }

    [Fact]
    public async Task Extend_ShouldRejectOverlapWithLaterActiveLease()
    {
        var seed = await SeedAsync();
        var (lease, oldEnd) = await CreateEndedLeaseAsync(seed);
        _context.Leases.Add(new Lease
        {
            Areas = [Area(seed)],
            TenantId = seed.TenantId,
            Status = LeaseStatus.Active,
            StartDate = oldEnd.AddDays(1),
            EndDate = DateTime.Today.AddYears(1)
        });
        await _context.SaveChangesAsync();

        var ex = await Assert.ThrowsAnyAsync<BusinessException>(() => CreateService(seed.ReviewerId)
            .ExtendAsync(ExtendInput(lease.Id, DateTime.Today.AddMonths(1))));

        Assert.Equal(LeaseErrorCodes.SpaceOccupied, ex.Code);
        await _context.Entry(lease).ReloadAsync();
        Assert.Equal(LeaseStatus.Ended, lease.Status);
    }

    private async Task<(Lease Lease, DateTime OldEnd)> CreateEndedLeaseAsync(ServiceSeed seed)
    {
        var start = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1).AddMonths(-4);
        var end = start.AddMonths(2).AddDays(-1);
        var lease = await CreateDraftAsync(seed, startDate: start, endDate: end);
        await LeaseRateFreezing.FreezeAsync(_context, lease.Id);
        lease.Status = LeaseStatus.Ended;
        await _context.SaveChangesAsync();
        return (lease, end);
    }

    private static ExtendLeaseInput ExtendInput(
        int leaseId, DateTime newEnd, IReadOnlyList<LeaseRateFreezeDecision>? decisions = null)
        => new(leaseId, newEnd, false, 0, null, null, decisions != null, [], decisions);

    private async Task<ServiceSeed> SeedAsync()
    {
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var tenant = new Tenant { TenantCategory = TestTenantCategory.New(), TenantNo = $"SRV-{suffix}", Name = $"Servis Kiracısı {suffix}" };
        var applicant = CreateUser($"app-{suffix}", $"Başvuran {suffix}");
        var reviewer = CreateUser($"rev-{suffix}", $"Onaylayan {suffix}");
        var chargeType = new ChargeType
        {
            Code = $"SRVK_{suffix}",
            Name = $"Servis Kirası {suffix}",
            Behavior = ChargeTypeBehavior.MonthlyFixed
        };
        _context.AddRange(tenant, applicant, reviewer, chargeType);
        await _context.SaveChangesAsync();
        var rentChargeType = await _context.ChargeTypes.SingleAsync(type =>
            type.Code == BorcTipiConsts.Kira);
        rentChargeType.IsActive = true;
        await _context.SaveChangesAsync();
        var space = await SpaceTestSeed.AddRootAsync(_context, $"Servis Birimi {suffix}", 50);
        return new ServiceSeed(
            suffix,
            space.SpaceTypeId,
            space.Id,
            space.Path,
            tenant.Id,
            applicant.Id,
            reviewer.Id,
            chargeType.Id,
            rentChargeType.Id);
    }

    private async Task<Lease> CreateDraftAsync(
        ServiceSeed seed,
        bool isRentFree = false,
        IReadOnlyCollection<LeaseRateOverrideInput>? rates = null,
        DateTime? startDate = null,
        DateTime? endDate = null)
    {
        var service = CreateService(seed.ApplicantId);
        var lease = await service.CreateDraftAsync(new CreateLeaseDraftInput(
            [seed.SpaceId],
            seed.TenantId,
            startDate ?? new DateTime(2026, 9, 1),
            endDate ?? new DateTime(2026, 10, 31),
            DueDateRuleType.FixedDayOfMonth,
            10,
            "Test başvurusu",
            rates ?? Rates(seed),
            seed.ApplicantId,
            isRentFree));
        lease.CreatedBy = seed.ApplicantId;
        await _context.SaveChangesAsync();
        await _context.Entry(lease).ReloadAsync();
        return lease;
    }

    private LeaseService CreateService(
        string actorUserId,
        IChargeGenerationService? chargeGenerationOverride = null,
        bool isSuperAdmin = false,
        PermissionScopeContext? scopeContext = null)
    {
        scopeContext ??= TestScopes.Global();
        var leaseRepository = new LeaseRepository(_context, TestBusinessClock.Create());
        var rateRepository = new LeaseRateRepository(_context);
        var chargeTypeRepository = new ChargeTypeRepository(_context);
        var rateResolver = new RateResolverService(
            rateRepository,
            new SpaceRateResolver(
                new SpaceRepository(_context, TestBusinessClock.Create()),
                new SpaceRateRepository(_context),
                new RateScheduleRepository(_context)),
            leaseRepository,
            new TenantRepository(_context, TestBusinessClock.Create()));
        var batchRateResolver = new BatchRateResolver(
            rateRepository,
            new SpaceRepository(_context, TestBusinessClock.Create()),
            new SpaceRateRepository(_context),
            new RateScheduleRepository(_context),
            leaseRepository);
        var chargeGeneration = new ChargeGenerationService(
            new ChargeRepository(_context),
            chargeTypeRepository,
            new UnitOfWork(_context),
            rateResolver,
            leaseRepository,
            new LeaseRateRepository(_context),
            new SpaceRepository(_context, TestBusinessClock.Create()),
            new TenantRepository(_context, TestBusinessClock.Create()),
            scopeContext, TestBusinessClock.Create(), new ChargeLineItemRepository(_context));
        var currentUser = new TestCurrentUserContext(actorUserId, isSuperAdmin);
        return new LeaseService(
            leaseRepository,
            rateRepository,
            new ChargeLineItemRepository(_context),
            chargeTypeRepository,
            new TenantRepository(_context, TestBusinessClock.Create()),
            chargeGenerationOverride ?? chargeGeneration,
            new UnitOfWork(_context),
            new StatisticsService(
                chargeTypeRepository,
                leaseRepository,
                rateRepository,
                rateResolver,
                batchRateResolver,
                new TestOperationalPolicyProvider(), TestBusinessClock.Create()),
            new LeaseReviewHistoryRepository(_context),
            new DocumentRepository(_context),
            new DocumentTypeRepository(_context),
            new ApplicationUserRepository(_context),
            currentUser,
            new LeaseApplicationRules(
                leaseRepository,
                rateRepository,
                chargeTypeRepository,
                new TenantRepository(_context, TestBusinessClock.Create()),
                chargeGenerationOverride ?? chargeGeneration,
                new DocumentRepository(_context),
                new DocumentTypeRepository(_context),
                new LeaseReviewHistoryRepository(_context),
                scopeContext,
                new SpaceLockRepository(_context),
                new PreAllocationRepository(_context, TestBusinessClock.Create()),
                TestBusinessClock.Create(),
                new LeaseRateFreezeService(
                    leaseRepository,
                    rateRepository,
                    chargeTypeRepository,
                    new TenantRepository(_context, TestBusinessClock.Create()),
                    new SpaceRateResolver(
                        new SpaceRepository(_context, TestBusinessClock.Create()),
                        new SpaceRateRepository(_context),
                        new RateScheduleRepository(_context)),
                    new PaymentStoreRoutingRepository(_context),
                    TestBusinessClock.Create(), new TestOperationalPolicyProvider())),
            new DocumentService(
                new DocumentRepository(_context),
                new DocumentContentRepository(_context),
                new DocumentTypeRepository(_context),
                new TenantRepository(_context, TestBusinessClock.Create()),
                leaseRepository,
                new PaymentAllocationRepository(_context),
                new PaymentTestDocumentAccessPolicy(),
                scopeContext,
                currentUser,
                new UnitOfWork(_context), TestBusinessClock.Create()),
            scopeContext,
            TestBusinessClock.Create(),
            new PreAllocationRepository(_context, TestBusinessClock.Create()),
            new TestOperationalPolicyProvider(),
            new TestLeaseApproverPolicy([]));
    }

    private IChargeGenerationService CreateChargeGenerationService()
    {
        var leaseRepository = new LeaseRepository(_context, TestBusinessClock.Create());
        var rateRepository = new LeaseRateRepository(_context);
        var rateResolver = new RateResolverService(
            rateRepository,
            new SpaceRateResolver(
                new SpaceRepository(_context, TestBusinessClock.Create()),
                new SpaceRateRepository(_context),
                new RateScheduleRepository(_context)),
            leaseRepository,
            new TenantRepository(_context, TestBusinessClock.Create()));
        return new ChargeGenerationService(
            new ChargeRepository(_context),
            new ChargeTypeRepository(_context),
            new UnitOfWork(_context),
            rateResolver,
            leaseRepository,
            new LeaseRateRepository(_context),
            new SpaceRepository(_context, TestBusinessClock.Create()),
            new TenantRepository(_context, TestBusinessClock.Create()),
            TestScopes.Global(), TestBusinessClock.Create(), new ChargeLineItemRepository(_context));
    }

    private async Task AddAllRequiredDocumentsAsync(int leaseId)
    {
        var requiredTypes = await _context.DocumentTypes
            .Where(type => type.TargetEntity == DocumentOwnerType.Lease
                && type.Required
                && type.IsActive)
            .ToListAsync();
        _context.Belgeler.AddRange(requiredTypes.Select(type => new Document
        {
            DocumentTypeId = type.Id,
            OwnerType = DocumentOwnerType.Lease,
            OwnerId = leaseId,
            FileName = $"required-{type.Id}.pdf",
            MimeType = "application/pdf",
            FileSize = 1
        }));
        await _context.SaveChangesAsync();
    }

    private async Task CleanupCommittedSeedAsync(ServiceSeed seed)
    {
        _context.ChangeTracker.Clear();
        var leaseIds = await _context.LeaseAreas.IgnoreQueryFilters()
            .Where(area => area.SpaceId == seed.SpaceId)
            .Select(area => area.LeaseId)
            .ToListAsync();
        await _context.SozlesmeIncelemeGecmisleri.IgnoreQueryFilters()
            .Where(history => leaseIds.Contains(history.LeaseId)).ExecuteDeleteAsync();
        await _context.SozlesmeIslemGecmisleri.IgnoreQueryFilters()
            .Where(activity => leaseIds.Contains(activity.LeaseId))
            .ExecuteDeleteAsync();
        await _context.Charges.IgnoreQueryFilters()
            .Where(charge => charge.SpaceId == seed.SpaceId).ExecuteDeleteAsync();
        await _context.SozlesmeTarifeler.IgnoreQueryFilters()
            .Where(rate => leaseIds.Contains(rate.LeaseId)).ExecuteDeleteAsync();
        await _context.Belgeler.IgnoreQueryFilters()
            .Where(document => document.OwnerType == DocumentOwnerType.Lease
                && leaseIds.Contains(document.OwnerId))
            .ExecuteDeleteAsync();
        await _context.LeaseAreas.IgnoreQueryFilters()
            .Where(area => area.SpaceId == seed.SpaceId).ExecuteDeleteAsync();
        await _context.Leases.IgnoreQueryFilters()
            .Where(lease => leaseIds.Contains(lease.Id)).ExecuteDeleteAsync();
        await _context.Spaces.IgnoreQueryFilters()
            .Where(space => space.Id == seed.SpaceId).ExecuteDeleteAsync();
        var categoryIds = await TestTenantCategory.IdsOfAsync(_context, [seed.TenantId]);
        await _context.Tenants.IgnoreQueryFilters()
            .Where(tenant => tenant.Id == seed.TenantId).ExecuteDeleteAsync();
        await TestTenantCategory.DeleteAsync(_context, categoryIds);
        await _context.ChargeTypes.IgnoreQueryFilters()
            .Where(type => type.Id == seed.ChargeTypeId).ExecuteDeleteAsync();
        await _context.SpaceTypes.IgnoreQueryFilters()
            .Where(type => type.Id == seed.SpaceTypeId).ExecuteDeleteAsync();
        await _context.Users.IgnoreQueryFilters()
            .Where(user => user.Id == seed.ApplicantId || user.Id == seed.ReviewerId)
            .ExecuteDeleteAsync();
    }

    private static ApplicationUser CreateUser(string userName, string displayName) => new()
    {
        Id = Guid.NewGuid().ToString(),
        UserName = userName,
        NormalizedUserName = userName.ToUpperInvariant(),
        AdSoyad = displayName,
        UserType = UserType.Internal
    };

    private static IReadOnlyCollection<LeaseRateOverrideInput> Rates(ServiceSeed seed)
        => [new LeaseRateOverrideInput(seed.RentChargeTypeId, 1000, CalculationMethod.Fixed, 20)];

    private static LeaseArea Area(ServiceSeed seed) => new()
    {
        SpaceId = seed.SpaceId,
        RentedArea = 50,
        SnapshotPath = seed.SpacePath
    };

    private async Task<ApproveLeaseInput> ApprovalAsync(Lease lease, string actorUserId)
        => new(
            lease.Id,
            "Onaylandı",
            lease.RowVersion,
            actorUserId,
            await ApprovalDecisions.ForLeaseAsync(_context, lease.Id));

    private sealed record ServiceSeed(
        string Suffix,
        int SpaceTypeId,
        int SpaceId,
        string SpacePath,
        int TenantId,
        string ApplicantId,
        string ReviewerId,
        int ChargeTypeId,
        int RentChargeTypeId);

    private sealed class FailingChargeGenerationService(IChargeGenerationService inner)
        : IChargeGenerationService
    {
        public Task GenerateForLeaseAsync(GenerateLeaseChargesInput input)
            => throw new InvalidOperationException("Kontrollü tahakkuk hatası");

        public Task RegenerateAsync(RegenerateLeaseChargesInput input)
            => inner.RegenerateAsync(input);

        public Task<RegenerationPreviewDto> GetRegenerationPreviewAsync(int leaseId, DateTime startDate)
            => inner.GetRegenerationPreviewAsync(leaseId, startDate);

        public Task<IReadOnlyList<RetainedChargeDto>> CancelFutureChargesAsync(CancelFutureLeaseChargesInput input)
            => inner.CancelFutureChargesAsync(input);

        public Task RecalculatePendingDueDatesAsync(RecalculateLeaseDueDatesInput input)
            => inner.RecalculatePendingDueDatesAsync(input);

        public Task<IList<ChargeLineItemPreview>> ComposeLineItemsAsync(
            ComposeLeaseLineItemsInput input)
            => inner.ComposeLineItemsAsync(input);

        public Task<IList<ChargeLineItemPreview>> ComposeLineItemsCoreAsync(
            ComposeLeaseLineItemsInput input)
            => inner.ComposeLineItemsCoreAsync(input);
    }

    private sealed class TestCurrentUserContext(string userId, bool isSuperAdmin = false) : ICurrentUserContext
    {
        public string? UserId => userId;
        public UserType? UserType => KiraTakip.Models.Enums.UserType.Internal;
        public int? TenantId => null;
        public bool IsKiraciUser => false;
        public bool IsSuperAdmin => isSuperAdmin;
    }
}
