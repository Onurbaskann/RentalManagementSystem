using Castle.DynamicProxy;
using KiraTakip.Authorization;
using KiraTakip.Data;
using KiraTakip.Infrastructure.Exceptions;
using KiraTakip.Infrastructure.Persistence;
using KiraTakip.Infrastructure.Transactions;
using KiraTakip.Models.Dtos;
using KiraTakip.Models.Dtos.Tenant;
using KiraTakip.Models.Entities;
using KiraTakip.Models.Enums;
using KiraTakip.Web.Models.ViewModels;
using KiraTakip.Repositories;
using KiraTakip.Repositories.Catalog;
using KiraTakip.Repositories.Documents;
using KiraTakip.Repositories.Leases;
using KiraTakip.Repositories.Payments;
using KiraTakip.Repositories.Tenants;
using KiraTakip.Services.Documents;
using KiraTakip.Services.Identity;
using KiraTakip.Services.Interfaces.Tenants;
using KiraTakip.Services.Tenants;
using KiraTakip.Web.Validators;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging.Abstractions;

namespace KiraTakip.Tests;

public class TenantValidationTests
{
    [Theory]
    [InlineData("tenantNo", 21, "TenantNo")]
    [InlineData("name", 201, "Name")]
    [InlineData("phone", 31, "Phone")]
    [InlineData("email", 201, "Email")]
    [InlineData("representativeEmail", 257, "InitialRepresentativeEmail")]
    [InlineData("representativeName", 201, "InitialRepresentativeFullName")]
    public void Validator_RejectsValuesExceedingDatabaseLimits(
        string property,
        int length,
        string expectedField)
    {
        var model = ValidModel();
        var value = new string('a', length);

        switch (property)
        {
            case "tenantNo": model.TenantNo = value; break;
            case "name": model.Name = value; break;
            case "phone": model.Phone = value; break;
            case "email": model.Email = $"{value}@test.local"; break;
            case "representativeEmail": model.InitialRepresentativeEmail = $"{value}@test.local"; break;
            case "representativeName": model.InitialRepresentativeFullName = value; break;
        }

        var result = new TenantFormViewModelValidator().Validate(model);

        Assert.Contains(result.Errors, error => error.Field == expectedField);
    }

    [Fact]
    public void Validator_RejectsInvalidTaxAndRepresentativeEmail()
    {
        var model = ValidModel();
        model.TaxNo = "123";
        model.InitialRepresentativeEmail = "gecersiz";

        var result = new TenantFormViewModelValidator().Validate(model);

        Assert.Contains(result.Errors, error => error.Field == nameof(model.TaxNo));
        Assert.Contains(result.Errors, error => error.Field == nameof(model.InitialRepresentativeEmail));
    }

    private static TenantFormViewModel ValidModel()
        => new()
        {
            TenantNo = "KRC-000001",
            Name = "Test Kiracı",
            TaxNo = "1234567890",
            TaxOffice = "Test",
            Phone = "5551112233",
            Email = "test@example.com",
            Address = "Test adresi",
            TenantCategoryId = 1,
            SectorId = 2
        };
}

[Collection("Database collection")]
public class TenantArchitectureTests : IDisposable
{
    private readonly ApplicationDbContext _context;
    private readonly IDbContextTransaction _transaction;

    public TenantArchitectureTests(DatabaseFixture fixture)
    {
        _context = fixture.CreateContext();
        _transaction = _context.Database.BeginTransaction();
    }

    public void Dispose()
    {
        _transaction.Rollback();
        _transaction.Dispose();
        _context.Dispose();
    }

    [Fact]
    public async Task Repository_AppliesDirectSpaceScopeToListAndDetails()
    {
        var seed = await SeedAsync();
        var repository = new TenantRepository(_context, TestBusinessClock.Create());
        var scope = new SpaceAccessScope(false, [seed.FirstSpacePath]);

        var list = await repository.GetListAsync(scope);
        var visible = await repository.GetDetailsAsync(seed.FirstTenantId, scope);
        var hidden = await repository.GetDetailsAsync(seed.SecondTenantId, scope);

        Assert.Contains(list, tenant => tenant.Id == seed.FirstTenantId);
        Assert.DoesNotContain(list, tenant => tenant.Id == seed.SecondTenantId);
        Assert.NotNull(visible);
        Assert.Null(hidden);
    }

    [Fact]
    public async Task Update_ChangesTenantNoWithoutReactivatingInactiveTenant()
    {
        var seed = await SeedAsync();
        var service = CreateService(TestScopes.For(seed.FirstSpacePath));
        var newTenantNo = $"NEW-{Guid.NewGuid():N}"[..20];

        await service.SaveAsync(new SaveTenantInput(
            seed.FirstTenantId,
            newTenantNo,
            "Güncellenen Kiracı",
            null,
            seed.FirstTaxNo,
            "Test VD",
            null,
            "5551112233",
            "updated@test.local",
            "Adres",
            seed.TenantCategoryId,
            seed.SectorId,
            []));

        var tenant = await _context.Tenants
            .IgnoreQueryFilters()
            .SingleAsync(item => item.Id == seed.FirstTenantId);
        Assert.Equal(newTenantNo, tenant.TenantNo);
        Assert.False(tenant.IsActive);
    }

    [Fact]
    public async Task Update_RejectsForeignScopeAndDuplicateTaxNumber()
    {
        var seed = await SeedAsync();
        var service = CreateService(TestScopes.For(seed.FirstSpacePath));

        var scopeException = await Assert.ThrowsAsync<BusinessException>(() =>
            service.SaveAsync(BuildUpdateInput(
                seed.SecondTenantId,
                seed.FirstTaxNo,
                seed)));
        var taxException = await Assert.ThrowsAsync<BusinessValidationException>(() =>
            service.SaveAsync(BuildUpdateInput(
                seed.FirstTenantId,
                seed.SecondTaxNo,
                seed)));

        Assert.Equal(ErrorType.NotFound, scopeException.ErrorType);
        Assert.Equal(nameof(SaveTenantInput.TaxNo), taxException.Field);
    }

    [Fact]
    public async Task Update_RejectsCategoryWithWrongType()
    {
        var seed = await SeedAsync();
        var service = CreateService(TestScopes.For(seed.FirstSpacePath));
        var input = BuildUpdateInput(
            seed.FirstTenantId,
            seed.FirstTaxNo,
            seed) with
        {
            TenantCategoryId = seed.SectorId
        };

        var exception = await Assert.ThrowsAsync<BusinessValidationException>(
            () => service.SaveAsync(input));

        Assert.Equal(nameof(SaveTenantInput.TenantCategoryId), exception.Field);
    }

    [Fact]
    public async Task Delete_SoftDeletesTenantWithNoHistory()
    {
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var category = new Category { Type = CategoryType.Tenant, Name = $"Kategori {suffix}", Code = $"KAT_{suffix}", Order = 1 };
        var tenant = new Tenant { TenantNo = $"BARE-{suffix}", Name = $"Boş Kiracı {suffix}", TenantCategory = category };
        _context.AddRange(category, tenant);
        await _context.SaveChangesAsync();
        var service = CreateService();

        await service.DeleteAsync(tenant.Id);

        var deleted = await _context.Tenants.IgnoreQueryFilters().SingleAsync(item => item.Id == tenant.Id);
        Assert.True(deleted.IsDeleted);
        Assert.False(deleted.IsActive);
        Assert.False(await _context.Tenants.AnyAsync(item => item.Id == tenant.Id));
    }

    [Fact]
    public async Task Delete_RejectsTenantWithLeaseHistory()
    {
        var seed = await SeedAsync();
        var service = CreateService();

        var exception = await Assert.ThrowsAsync<BusinessException>(
            () => service.DeleteAsync(seed.FirstTenantId));

        Assert.Equal("Tenant.HasHistory", exception.Code);
        Assert.False(await _context.Tenants
            .IgnoreQueryFilters()
            .Where(item => item.Id == seed.FirstTenantId)
            .Select(item => item.IsDeleted)
            .SingleAsync());
    }

    [Fact]
    public async Task Delete_ThrowsNotFound_WhenTenantOutOfScope()
    {
        var seed = await SeedAsync();
        var service = CreateService(TestScopes.For(seed.FirstSpacePath));

        var exception = await Assert.ThrowsAsync<BusinessException>(() => service.DeleteAsync(
            seed.SecondTenantId));

        Assert.Equal(ErrorType.NotFound, exception.ErrorType);
    }

    [Fact]
    public async Task Delete_AllowsReusingTenantNoAfterwards()
    {
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var category = new Category { Type = CategoryType.Tenant, Name = $"Kategori {suffix}", Code = $"KAT_{suffix}", Order = 1 };
        var tenantNo = $"REUSE-{suffix}";
        var tenant = new Tenant { TenantNo = tenantNo, Name = $"Yanlış Kiracı {suffix}", TenantCategory = category };
        _context.AddRange(category, tenant);
        await _context.SaveChangesAsync();
        var repository = new TenantRepository(_context, TestBusinessClock.Create());
        var service = CreateService();

        await service.DeleteAsync(tenant.Id);

        Assert.False(await repository.TenantNoExistsAsync(tenantNo));
    }

    private TenantService CreateService(PermissionScopeContext? scopeContext = null)
    {
        var scope = scopeContext ?? TestScopes.Global();
        var unitOfWork = new UnitOfWork(_context);
        return new TenantService(
            new TenantRepository(_context, TestBusinessClock.Create()),
            new CategoryRepository(_context),
            unitOfWork,
            CreateDocumentService(unitOfWork, scope),
            new SqlServerUniqueConstraintViolationDetector(),
            scope,
            new PaymentTestUserContext(),
            new TestCurrentUserPermissions(),
            TestBusinessClock.Create());
    }

    private DocumentService CreateDocumentService(IUnitOfWork unitOfWork, PermissionScopeContext scope)
        => new(
            new DocumentRepository(_context),
            new DocumentContentRepository(_context),
            new DocumentTypeRepository(_context),
            new TenantRepository(_context, TestBusinessClock.Create()),
            new LeaseRepository(_context, TestBusinessClock.Create()),
            new PaymentAllocationRepository(_context),
            new PaymentTestDocumentAccessPolicy(),
            scope,
            new PaymentTestUserContext(),
            unitOfWork, TestBusinessClock.Create());

    private async Task<TenantSeed> SeedAsync()
    {
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var firstTaxNo = Random.Shared.NextInt64(1_000_000_000, 10_000_000_000).ToString();
        string secondTaxNo;
        do
        {
            secondTaxNo = Random.Shared.NextInt64(1_000_000_000, 10_000_000_000).ToString();
        } while (secondTaxNo == firstTaxNo);
        var category = new Category
        {
            Type = CategoryType.Tenant,
            Name = $"Kategori {suffix}",
            Code = $"KAT_{suffix}",
            Order = 1
        };
        var sector = new Category
        {
            Type = CategoryType.Sector,
            Name = $"Sektör {suffix}",
            Code = $"SEK_{suffix}",
            Order = 1
        };
        var tenant1 = new Tenant
        {
            TenantNo = $"T1-{suffix}",
            Name = $"Kiracı 1 {suffix}",
            TaxNo = firstTaxNo,
            TenantCategory = category,
            Sector = sector,
            IsActive = false
        };
        var tenant2 = new Tenant
        {
            TenantNo = $"T2-{suffix}",
            Name = $"Kiracı 2 {suffix}",
            TaxNo = secondTaxNo,
            TenantCategory = category,
            Sector = sector
        };

        _context.AddRange(category, sector, tenant1, tenant2);
        await _context.SaveChangesAsync();

        var space1 = await SpaceTestSeed.AddRootAsync(_context, $"Alan 1 {suffix}", 10);
        var space2 = await SpaceTestSeed.AddRootAsync(_context, $"Alan 2 {suffix}", 10);

        var lease1 = new Lease
        {
            LeaseNo = $"TEST-{Guid.NewGuid():N}"[..20],
            TenantId = tenant1.Id,
            StartDate = new DateTime(2026, 1, 1),
            EndDate = new DateTime(2026, 12, 31),
            Status = LeaseStatus.Active
        };
        var lease2 = new Lease
        {
            LeaseNo = $"TEST-{Guid.NewGuid():N}"[..20],
            TenantId = tenant2.Id,
            StartDate = new DateTime(2026, 1, 1),
            EndDate = new DateTime(2026, 12, 31),
            Status = LeaseStatus.Active
        };
        _context.Leases.AddRange(lease1, lease2);
        await _context.SaveChangesAsync();

        _context.LeaseAreas.AddRange(
            new LeaseArea
            {
                LeaseId = lease1.Id,
                SpaceId = space1.Id,
                RentedArea = space1.Area,
                SnapshotCode = space1.Code,
                SnapshotName = space1.Name,
                SnapshotPath = space1.Path,
                SnapshotArea = space1.Area
            },
            new LeaseArea
            {
                LeaseId = lease2.Id,
                SpaceId = space2.Id,
                RentedArea = space2.Area,
                SnapshotCode = space2.Code,
                SnapshotName = space2.Name,
                SnapshotPath = space2.Path,
                SnapshotArea = space2.Area
            });
        await _context.SaveChangesAsync();

        return new TenantSeed(
            tenant1.Id,
            tenant2.Id,
            space1.Path,
            category.Id,
            sector.Id,
            firstTaxNo,
            secondTaxNo);
    }

    private static SaveTenantInput BuildUpdateInput(
        int tenantId,
        string taxNo,
        TenantSeed seed)
        => new(
            tenantId,
            $"UPD-{Guid.NewGuid():N}"[..20],
            "Güncel Kiracı",
            null,
            taxNo,
            "Test VD",
            null,
            "5551112233",
            "updated@test.local",
            "Adres",
            seed.TenantCategoryId,
            seed.SectorId,
            []);

    private sealed record TenantSeed(
        int FirstTenantId,
        int SecondTenantId,
        string FirstSpacePath,
        int TenantCategoryId,
        int SectorId,
        string FirstTaxNo,
        string SecondTaxNo);
}

[Collection("Database collection")]
public class TenantTransactionTests
{
    private readonly DatabaseFixture _fixture;

    public TenantTransactionTests(DatabaseFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public async Task Create_RejectsInitialInvitationWithoutPermissionBeforeCreatingTenant()
    {
        await using var context = _fixture.CreateContext();
        var category = await context.Kategoriler
            .FirstAsync(item => item.Type == CategoryType.Tenant && item.IsActive);
        var unitOfWork = new UnitOfWork(context);
        var service = new TenantService(
            new TenantRepository(context, TestBusinessClock.Create()),
            new CategoryRepository(context),
            unitOfWork,
            new DocumentService(
                new DocumentRepository(context),
                new DocumentContentRepository(context),
                new DocumentTypeRepository(context),
                new TenantRepository(context, TestBusinessClock.Create()),
                new LeaseRepository(context, TestBusinessClock.Create()),
                new PaymentAllocationRepository(context),
                new PaymentTestDocumentAccessPolicy(),
                TestScopes.Global(),
                new PaymentTestUserContext(),
                unitOfWork, TestBusinessClock.Create()),
            new SqlServerUniqueConstraintViolationDetector(),
            TestScopes.Global(),
            new PaymentTestUserContext(),
            new TestCurrentUserPermissions(),
            TestBusinessClock.Create());

        var suffix = Guid.NewGuid().ToString("N")[..8];
        var tenantNo = $"IV-{suffix}";

        var exception = await Assert.ThrowsAsync<BusinessValidationException>(() => service.SaveAsync(
            new SaveTenantInput(
                null,
                tenantNo,
                $"Davet Kiracı {suffix}",
                null,
                null,
                null,
                null,
                "5551112233",
                $"davet-{suffix}@test.local",
                null,
                category.Id,
                null,
                [],
                InitialInvitationRequested: true)));

        Assert.Equal("InitialRepresentativeEmail", exception.Field);
        context.ChangeTracker.Clear();
        Assert.False(await context.Tenants
            .IgnoreQueryFilters()
            .AnyAsync(tenant => tenant.TenantNo == tenantNo));
    }

    [Fact]
    public async Task Create_InitialInvitationPermissionComesFromPermissionReader()
    {
        await using var context = _fixture.CreateContext();
        var category = await context.Kategoriler
            .FirstAsync(item => item.Type == CategoryType.Tenant && item.IsActive);
        var unitOfWork = new UnitOfWork(context);
        var service = new TenantService(
            new TenantRepository(context, TestBusinessClock.Create()),
            new CategoryRepository(context),
            unitOfWork,
            new DocumentService(
                new DocumentRepository(context),
                new DocumentContentRepository(context),
                new DocumentTypeRepository(context),
                new TenantRepository(context, TestBusinessClock.Create()),
                new LeaseRepository(context, TestBusinessClock.Create()),
                new PaymentAllocationRepository(context),
                new PaymentTestDocumentAccessPolicy(),
                TestScopes.Global(),
                new PaymentTestUserContext(),
                unitOfWork, TestBusinessClock.Create()),
            new SqlServerUniqueConstraintViolationDetector(),
            TestScopes.Global(),
            new PaymentTestUserContext(),
            new TestCurrentUserPermissions(PermissionCatalog.Tenant.InviteInitialRepresentative),
            TestBusinessClock.Create());

        var suffix = Guid.NewGuid().ToString("N")[..8];
        var tenantNo = $"IP-{suffix}";

        var exception = await Record.ExceptionAsync(() => service.SaveAsync(
            new SaveTenantInput(
                null,
                tenantNo,
                $"Davet İzinli Kiracı {suffix}",
                null,
                null,
                null,
                null,
                "5551112233",
                $"davet-izinli-{suffix}@test.local",
                null,
                category.Id,
                null,
                [new TenantDocumentUploadInput(int.MaxValue, "belge.pdf", "application/pdf", [1, 2, 3])],
                InitialInvitationRequested: true)));

        Assert.NotNull(exception);
        Assert.False(exception is BusinessValidationException { Field: "InitialRepresentativeEmail" });
        context.ChangeTracker.Clear();
        Assert.False(await context.Tenants
            .IgnoreQueryFilters()
            .AnyAsync(tenant => tenant.TenantNo == tenantNo));
    }

    [Fact]
    public async Task Create_RollsBackTenantWhenDocumentUploadFails()
    {
        await using var context = _fixture.CreateContext();
        var category = await context.Kategoriler
            .FirstAsync(item => item.Type == CategoryType.Tenant && item.IsActive);
        var sector = await context.Kategoriler
            .FirstAsync(item => item.Type == CategoryType.Sector && item.IsActive);
        var requiredTypes = await context.DocumentTypes
            .Where(item => item.TargetEntity == DocumentOwnerType.Tenant
                && item.Required
                && item.IsActive)
            .ToListAsync();
        Assert.NotEmpty(requiredTypes);

        var unitOfWork = new UnitOfWork(context);
        var target = new TenantService(
            new TenantRepository(context, TestBusinessClock.Create()),
            new CategoryRepository(context),
            unitOfWork,
            new DocumentService(
                new DocumentRepository(context),
                new DocumentContentRepository(context),
                new DocumentTypeRepository(context),
                new TenantRepository(context, TestBusinessClock.Create()),
                new LeaseRepository(context, TestBusinessClock.Create()),
                new PaymentAllocationRepository(context),
                new PaymentTestDocumentAccessPolicy(),
                TestScopes.Global(),
                new PaymentTestUserContext(),
                unitOfWork, TestBusinessClock.Create()),
            new SqlServerUniqueConstraintViolationDetector(),
            TestScopes.Global(),
            new PaymentTestUserContext(),
            new TestCurrentUserPermissions(),
            TestBusinessClock.Create());
        var interceptor = new TransactionInterceptor(
            context,
            NullLogger<TransactionInterceptor>.Instance);
        var service = new ProxyGenerator().CreateInterfaceProxyWithTarget<ITenantService>(
            target,
            interceptor.ToInterceptor());

        var suffix = Guid.NewGuid().ToString("N")[..8];
        var tenantNo = $"RB-{suffix}";
        var documents = requiredTypes
            .Select(type => new TenantDocumentUploadInput(
                type.Id,
                "gecersiz.not-allowed",
                "application/octet-stream",
                [1, 2, 3]))
            .ToList();

        await Assert.ThrowsAsync<BusinessException>(() => service.SaveAsync(
            new SaveTenantInput(
                null,
                tenantNo,
                $"Rollback Kiracı {suffix}",
                null,
                $"{Random.Shared.Next(100000000, 999999999)}0",
                "Test VD",
                null,
                "5551112233",
                $"rollback-{suffix}@test.local",
                "Adres",
                category.Id,
                sector.Id,
                documents)));

        context.ChangeTracker.Clear();
        Assert.False(await context.Tenants
            .IgnoreQueryFilters()
            .AnyAsync(tenant => tenant.TenantNo == tenantNo));
    }

    [Theory]
    [InlineData("foreign")]
    [InlineData("duplicate")]
    public async Task Create_RejectsUnknownOrDuplicateDocumentTypeBeforeCreatingTenant(string scenario)
    {
        await using var context = _fixture.CreateContext();
        var category = await context.Kategoriler
            .FirstAsync(item => item.Type == CategoryType.Tenant && item.IsActive);
        var sector = await context.Kategoriler
            .FirstAsync(item => item.Type == CategoryType.Sector && item.IsActive);
        var requiredTypeIds = await context.DocumentTypes
            .Where(item => item.TargetEntity == DocumentOwnerType.Tenant && item.Required && item.IsActive)
            .Select(item => item.Id)
            .ToListAsync();
        Assert.NotEmpty(requiredTypeIds);
        var leaseTypeId = await context.DocumentTypes
            .Where(item => item.TargetEntity == DocumentOwnerType.Lease)
            .Select(item => (int?)item.Id)
            .FirstOrDefaultAsync() ?? int.MaxValue;
        var offendingTypeId = scenario == "foreign" ? leaseTypeId : requiredTypeIds[0];

        var unitOfWork = new UnitOfWork(context);
        var service = new TenantService(
            new TenantRepository(context, TestBusinessClock.Create()),
            new CategoryRepository(context),
            unitOfWork,
            new DocumentService(
                new DocumentRepository(context),
                new DocumentContentRepository(context),
                new DocumentTypeRepository(context),
                new TenantRepository(context, TestBusinessClock.Create()),
                new LeaseRepository(context, TestBusinessClock.Create()),
                new PaymentAllocationRepository(context),
                new PaymentTestDocumentAccessPolicy(),
                TestScopes.Global(),
                new PaymentTestUserContext(),
                unitOfWork, TestBusinessClock.Create()),
            new SqlServerUniqueConstraintViolationDetector(),
            TestScopes.Global(),
            new PaymentTestUserContext(),
            new TestCurrentUserPermissions(),
            TestBusinessClock.Create());

        var suffix = Guid.NewGuid().ToString("N")[..8];
        var tenantNo = $"DT-{suffix}";
        var documents = requiredTypeIds
            .Append(offendingTypeId)
            .Select(typeId => new TenantDocumentUploadInput(typeId, "belge.pdf", "application/pdf", [1, 2, 3]))
            .ToList();

        var exception = await Assert.ThrowsAsync<BusinessValidationException>(() => service.SaveAsync(
            new SaveTenantInput(
                null,
                tenantNo,
                $"Belge Türü Kiracı {suffix}",
                null,
                $"{Random.Shared.Next(100000000, 999999999)}0",
                "Test VD",
                null,
                "5551112233",
                $"belge-turu-{suffix}@test.local",
                "Adres",
                category.Id,
                sector.Id,
                documents)));

        Assert.Equal($"dosya_{offendingTypeId}", exception.Field);
        Assert.Equal(scenario == "foreign" ? "Tenant.InvalidDocumentType" : "Tenant.DuplicateDocumentType", exception.Code);
        context.ChangeTracker.Clear();
        Assert.False(await context.Tenants.IgnoreQueryFilters().AnyAsync(tenant => tenant.TenantNo == tenantNo));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Create_PersonTenant_LegalOnlyDocumentType_IsNotRequiredAndNotAccepted(bool sendLegalOnlyDocument)
    {
        await using var context = _fixture.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync();
        var category = await context.Kategoriler
            .FirstAsync(item => item.Type == CategoryType.Tenant && item.IsActive);
        var sector = await context.Kategoriler
            .FirstAsync(item => item.Type == CategoryType.Sector && item.IsActive);
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var legalOnly = new DocumentType
        {
            Code = $"K4T_{suffix}",
            Name = $"K4 Tüzel {suffix}",
            TargetEntity = DocumentOwnerType.Tenant,
            ApplicableTenantType = DocumentTenantScope.Tuzel,
            Required = true,
            AllowedExtensions = "pdf",
            MaxSizeMb = 5,
            IsActive = true
        };
        context.DocumentTypes.Add(legalOnly);
        await context.SaveChangesAsync();
        var applicableRequiredIds = await context.DocumentTypes
            .Where(item => item.TargetEntity == DocumentOwnerType.Tenant && item.Required && item.IsActive
                && item.ApplicableTenantType != DocumentTenantScope.Tuzel)
            .Select(item => item.Id)
            .ToListAsync();
        var documentTypeIds = sendLegalOnlyDocument
            ? applicableRequiredIds.Append(legalOnly.Id)
            : applicableRequiredIds;
        var documents = documentTypeIds
            .Select(typeId => new TenantDocumentUploadInput(typeId, "belge.pdf", "application/pdf", [1, 2, 3]))
            .ToList();

        var unitOfWork = new UnitOfWork(context);
        var service = new TenantService(
            new TenantRepository(context, TestBusinessClock.Create()),
            new CategoryRepository(context),
            unitOfWork,
            new DocumentService(
                new DocumentRepository(context),
                new DocumentContentRepository(context),
                new DocumentTypeRepository(context),
                new TenantRepository(context, TestBusinessClock.Create()),
                new LeaseRepository(context, TestBusinessClock.Create()),
                new PaymentAllocationRepository(context),
                new PaymentTestDocumentAccessPolicy(),
                TestScopes.Global(),
                new PaymentTestUserContext(),
                unitOfWork, TestBusinessClock.Create()),
            new SqlServerUniqueConstraintViolationDetector(),
            TestScopes.Global(),
            new PaymentTestUserContext(),
            new TestCurrentUserPermissions(),
            TestBusinessClock.Create());
        var tenantNo = $"K4-{suffix}";
        var input = new SaveTenantInput(
            null,
            tenantNo,
            $"Gerçek Kiracı {suffix}",
            null,
            NewTckn(),
            null,
            null,
            "5551112233",
            $"gercek-{suffix}@test.local",
            "Adres",
            category.Id,
            sector.Id,
            documents,
            Type: TenantType.Gercek);

        try
        {
            if (sendLegalOnlyDocument)
            {
                var exception = await Assert.ThrowsAsync<BusinessValidationException>(() => service.SaveAsync(input));
                Assert.Equal("Tenant.InvalidDocumentType", exception.Code);
                Assert.Equal($"dosya_{legalOnly.Id}", exception.Field);
            }
            else
            {
                await service.SaveAsync(input);
                context.ChangeTracker.Clear();
                Assert.True(await context.Tenants.IgnoreQueryFilters().AnyAsync(tenant => tenant.TenantNo == tenantNo));
            }
        }
        finally
        {
            await transaction.RollbackAsync();
        }
    }

    private static string NewTckn()
    {
        var digits = new int[11];
        digits[0] = Random.Shared.Next(1, 10);
        for (var i = 1; i < 9; i++)
            digits[i] = Random.Shared.Next(0, 10);
        var odd = digits[0] + digits[2] + digits[4] + digits[6] + digits[8];
        var even = digits[1] + digits[3] + digits[5] + digits[7];
        digits[9] = (((odd * 7 - even) % 10) + 10) % 10;
        digits[10] = digits.Take(10).Sum() % 10;
        return string.Concat(digits);
    }
}
