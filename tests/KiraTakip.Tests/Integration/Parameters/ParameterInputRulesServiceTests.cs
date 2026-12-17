using KiraTakip.Data;
using KiraTakip.Domain.Charges;
using KiraTakip.Domain.Documents;
using KiraTakip.Domain.Payments;
using KiraTakip.Domain.Tenants;
using KiraTakip.Helpers;
using KiraTakip.Infrastructure.Exceptions;
using KiraTakip.Infrastructure.Persistence;
using KiraTakip.Models.Constants;
using KiraTakip.Models.Dtos.ChargeType;
using KiraTakip.Models.Dtos.DocumentType;
using ChargeCreate = KiraTakip.Models.Dtos.ChargeType.CreateInput;
using ChargeEdit = KiraTakip.Models.Dtos.ChargeType.EditInput;
using DocCreate = KiraTakip.Models.Dtos.DocumentType.CreateInput;
using DocEdit = KiraTakip.Models.Dtos.DocumentType.EditInput;
using KiraTakip.Models.Dtos.Sector;
using KiraTakip.Models.Dtos.Store;
using KiraTakip.Models.Dtos.TenantCategory;
using KiraTakip.Models.Entities;
using KiraTakip.Models.Enums;
using KiraTakip.Repositories;
using KiraTakip.Repositories.Catalog;
using KiraTakip.Repositories.Charges;
using KiraTakip.Repositories.Documents;
using KiraTakip.Repositories.Payments;
using KiraTakip.Repositories.Reservations;
using KiraTakip.Services.Charges;
using KiraTakip.Services.Documents;
using KiraTakip.Services.Payments;
using KiraTakip.Services.Tenants;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace KiraTakip.Tests.Integration.Parameters;

[Collection("Database collection")]
public sealed class ParameterInputRulesServiceTests : IDisposable
{
    private readonly ApplicationDbContext _context;
    private readonly IDbContextTransaction _transaction;
    private readonly StoreAccountCredentialProtector _protector = new(new EphemeralDataProtectionProvider());

    public ParameterInputRulesServiceTests(DatabaseFixture fixture)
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

    private static string Unique(string prefix = "P") => $"{prefix}{Guid.NewGuid():N}".ToUpperInvariant();

    private static string UniqueOfLength(int length)
    {
        var guid = Guid.NewGuid().ToString("N").ToUpperInvariant();
        return guid + new string('A', length - guid.Length);
    }

    private TenantCategoryService NewCategoryService()
        => new(new CategoryRepository(_context), new UnitOfWork(_context), TestBusinessClock.Create());

    private SectorService NewSectorService()
        => new(new CategoryRepository(_context), new UnitOfWork(_context), TestBusinessClock.Create());

    private ChargeTypeService NewChargeTypeService()
        => new(
            new ChargeTypeRepository(_context),
            new ReservationRateOverrideRepository(_context),
            new PaymentStoreRoutingRepository(_context),
            new UnitOfWork(_context), new TestOperationalPolicyProvider());

    private DocumentTypeService NewDocumentTypeService()
        => new(new DocumentTypeRepository(_context), new UnitOfWork(_context));

    private StoreService NewStoreService()
    {
        var storeRepository = new StoreRepository(_context);
        var accountRepository = new StoreAccountRepository(_context);
        return new StoreService(
            storeRepository,
            accountRepository,
            new StoreBusinessRules(storeRepository, accountRepository),
            _protector,
            new UnitOfWork(_context),
            TestBusinessClock.Create(),
            new SqlServerUniqueConstraintViolationDetector(), new TestOperationalPolicyProvider());
    }

    private async Task AssertRejectsAsync(Func<Task> action, string code, string field, Func<Task<int>> count)
    {
        var before = await count();
        var exception = await Assert.ThrowsAsync<BusinessValidationException>(action);
        Assert.Equal(code, exception.Code);
        Assert.Equal(field, exception.Field);
        _context.ChangeTracker.Clear();
        Assert.Equal(before, await count());
    }

    private Task<int> CategoryCount() => _context.Kategoriler.CountAsync();
    private Task<int> ChargeTypeCount() => _context.ChargeTypes.CountAsync();
    private Task<int> DocumentTypeCount() => _context.DocumentTypes.CountAsync();
    private Task<int> StoreCount() => _context.Stores.CountAsync();

    // ---- Z6: TenantCategory / Sector ----

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task TenantCategory_NameBlank_Rejected(string name)
        => await AssertRejectsAsync(
            () => NewCategoryService().CreateAsync(new CreateTenantCategoryInput(name, 1, true)),
            "TenantCategory.NameRequired", "Name", CategoryCount);

    [Fact]
    public async Task TenantCategory_NameBoundary()
    {
        await NewCategoryService().CreateAsync(
            new CreateTenantCategoryInput(UniqueOfLength(TenantCategoryInputRules.NameMaxLength), 1, true));

        await AssertRejectsAsync(
            () => NewCategoryService().CreateAsync(
                new CreateTenantCategoryInput(UniqueOfLength(TenantCategoryInputRules.NameMaxLength + 1), 1, true)),
            "TenantCategory.NameTooLong", "Name", CategoryCount);
    }

    [Fact]
    public async Task TenantCategory_OrderBoundary()
    {
        await NewCategoryService().CreateAsync(
            new CreateTenantCategoryInput(Unique("K"), TenantCategoryInputRules.OrderMin, true));

        await AssertRejectsAsync(
            () => NewCategoryService().CreateAsync(
                new CreateTenantCategoryInput(Unique("K"), TenantCategoryInputRules.OrderMin - 1, true)),
            "TenantCategory.OrderTooSmall", "Order", CategoryCount);
    }

    [Fact]
    public async Task TenantCategory_Update_RulesApplied_NoWrite()
    {
        var name = Unique("K");
        await NewCategoryService().CreateAsync(new CreateTenantCategoryInput(name, 1, true));
        var entity = await _context.Kategoriler.SingleAsync(c => c.Name == name);
        _context.ChangeTracker.Clear();

        var service = NewCategoryService();
        await Assert.ThrowsAsync<BusinessValidationException>(
            () => service.UpdateAsync(new EditTenantCategoryInput(entity.Id, new string('x', 101), 1, true)));
        var exception = await Assert.ThrowsAsync<BusinessValidationException>(
            () => service.UpdateAsync(new EditTenantCategoryInput(entity.Id, name, 0, true)));
        Assert.Equal("TenantCategory.OrderTooSmall", exception.Code);
        Assert.Equal("Order", exception.Field);

        _context.ChangeTracker.Clear();
        var reloaded = await _context.Kategoriler.SingleAsync(c => c.Id == entity.Id);
        Assert.Equal(name, reloaded.Name);
        Assert.Equal(1, reloaded.Order);
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    public async Task Sector_NameBlank_Rejected(string name)
        => await AssertRejectsAsync(
            () => NewSectorService().CreateAsync(new CreateSectorInput(name, 1, true)),
            "Sector.NameRequired", "Name", CategoryCount);

    [Fact]
    public async Task Sector_NameBoundary()
    {
        await NewSectorService().CreateAsync(
            new CreateSectorInput(UniqueOfLength(SectorInputRules.NameMaxLength), 1, true));

        await AssertRejectsAsync(
            () => NewSectorService().CreateAsync(
                new CreateSectorInput(UniqueOfLength(SectorInputRules.NameMaxLength + 1), 1, true)),
            "Sector.NameTooLong", "Name", CategoryCount);
    }

    [Fact]
    public async Task Sector_NamesTruncatingToSameCode_SecondRejectedWithFieldError()
    {
        var prefix = Guid.NewGuid().ToString("N").ToUpperInvariant() + new string('B', SectorInputRules.CodeMaxLength);
        await NewSectorService().CreateAsync(new CreateSectorInput(prefix + "X", 1, true));

        await AssertRejectsAsync(
            () => NewSectorService().CreateAsync(new CreateSectorInput(prefix + "Y", 1, true)),
            null!, "Name", CategoryCount);
    }

    [Fact]
    public async Task Sector_OrderBoundary()
    {
        await NewSectorService().CreateAsync(new CreateSectorInput(Unique("S"), SectorInputRules.OrderMin, true));

        await AssertRejectsAsync(
            () => NewSectorService().CreateAsync(new CreateSectorInput(Unique("S"), 0, true)),
            "Sector.OrderTooSmall", "Order", CategoryCount);
    }

    // ---- Z7: ChargeType ----

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task ChargeType_NameBlank_Rejected(string name)
        => await AssertRejectsAsync(
            () => NewChargeTypeService().CreateAsync(new ChargeCreate(name, ChargeTypeBehavior.UserManual, 900)),
            "ChargeType.NameRequired", "Name", ChargeTypeCount);

    [Fact]
    public async Task ChargeType_NameBoundary_AndCodeFitsColumn()
    {
        var name = UniqueOfLength(ChargeTypeInputRules.NameMaxLength);
        var id = await NewChargeTypeService().CreateAsync(new ChargeCreate(name, ChargeTypeBehavior.UserManual, 900));
        var entity = await _context.ChargeTypes.SingleAsync(c => c.Id == id);
        Assert.True(entity.Code.Length <= ChargeTypeInputRules.CodeMaxLength);

        await AssertRejectsAsync(
            () => NewChargeTypeService().CreateAsync(new ChargeCreate(
                UniqueOfLength(ChargeTypeInputRules.NameMaxLength + 1), ChargeTypeBehavior.UserManual, 901)),
            "ChargeType.NameTooLong", "Name", ChargeTypeCount);
    }

    [Fact]
    public async Task ChargeType_SortOrderBoundary()
    {
        await NewChargeTypeService().CreateAsync(
            new ChargeCreate(Unique("B"), ChargeTypeBehavior.UserManual, ChargeTypeInputRules.SortOrderMin));

        await AssertRejectsAsync(
            () => NewChargeTypeService().CreateAsync(
                new ChargeCreate(Unique("B"), ChargeTypeBehavior.UserManual, ChargeTypeInputRules.SortOrderMin - 1)),
            "ChargeType.SortOrderTooSmall", "SortOrder", ChargeTypeCount);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(1)]
    public async Task ChargeType_ChangeSortOrder_Boundary(int sortOrder)
    {
        var id = await NewChargeTypeService().CreateAsync(
            new ChargeCreate(Unique("B"), ChargeTypeBehavior.UserManual, 900));

        if (sortOrder >= ChargeTypeInputRules.SortOrderMin)
        {
            await NewChargeTypeService().ChangeSortOrderAsync(new ChangeChargeTypeSortOrderInput(id, sortOrder));
            _context.ChangeTracker.Clear();
            Assert.Equal(sortOrder, (await _context.ChargeTypes.AsNoTracking().SingleAsync(c => c.Id == id)).SortOrder);
            return;
        }

        var exception = await Assert.ThrowsAsync<BusinessValidationException>(
            () => NewChargeTypeService().ChangeSortOrderAsync(new ChangeChargeTypeSortOrderInput(id, sortOrder)));
        Assert.Equal("ChargeType.SortOrderTooSmall", exception.Code);
        Assert.Equal("SortOrder", exception.Field);
        _context.ChangeTracker.Clear();
        Assert.Equal(900, (await _context.ChargeTypes.AsNoTracking().SingleAsync(c => c.Id == id)).SortOrder);
    }

    [Fact]
    public async Task ChargeType_Update_NameRules_NoWrite()
    {
        var name = Unique("B");
        var id = await NewChargeTypeService().CreateAsync(new ChargeCreate(name, ChargeTypeBehavior.UserManual, 902));
        _context.ChangeTracker.Clear();

        var exception = await Assert.ThrowsAsync<BusinessValidationException>(
            () => NewChargeTypeService().UpdateAsync(new ChargeEdit(id, new string('x', 101), ChargeTypeBehavior.UserManual, 902, false)));
        Assert.Equal("ChargeType.NameTooLong", exception.Code);

        _context.ChangeTracker.Clear();
        Assert.Equal(name, (await _context.ChargeTypes.SingleAsync(c => c.Id == id)).Name);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    [InlineData(false, true)]
    public async Task ChargeType_Update_AppliesBehaviorProtection(bool isSystem, bool isUsed)
    {
        var service = NewChargeTypeService();
        var originalName = Unique("B");
        var id = await service.CreateAsync(new ChargeCreate(originalName, ChargeTypeBehavior.ReservationSpecific, 1));
        var entity = await _context.ChargeTypes.SingleAsync(type => type.Id == id);
        var originalCode = entity.Code;
        entity.IsSystem = isSystem;
        entity.IsActive = true;
        if (isUsed)
        {
            var space = await SpaceTestSeed.AddRootAsync(_context, Unique("Alan"));
            _context.RezervasyonTarifeler.Add(new ReservationRateOverride
            {
                SpaceId = space.Id,
                ChargeTypeId = id,
                BillingPeriodMinutes = 60,
                PeriodRate = 10m
            });
        }

        await _context.SaveChangesAsync();
        _context.ChangeTracker.Clear();
        var edit = new ChargeEdit(id, Unique("G"), ChargeTypeBehavior.UserManual, 2, true);

        if (isUsed && !isSystem)
        {
            var exception = await Assert.ThrowsAsync<BusinessException>(() => service.UpdateAsync(edit));
            Assert.Equal(ErrorType.Conflict, exception.ErrorType);
            Assert.Equal("CHARGE_TYPE_BEHAVIOR_CHANGE_FORBIDDEN", exception.Code);
        }
        else
        {
            await service.UpdateAsync(edit);
        }

        var saved = await _context.ChargeTypes.AsNoTracking().SingleAsync(type => type.Id == id);
        if (isUsed && !isSystem)
        {
            Assert.Equal(originalName, saved.Name);
            Assert.Equal(originalCode, saved.Code);
            Assert.Equal(1, saved.SortOrder);
            Assert.Equal(ChargeTypeBehavior.ReservationSpecific, saved.Behavior);
        }
        else
        {
            Assert.Equal(edit.Name, saved.Name);
            Assert.Equal(edit.SortOrder, saved.SortOrder);
            Assert.Equal(isSystem ? ChargeTypeBehavior.ReservationSpecific : edit.Behavior, saved.Behavior);
            if (isSystem)
                Assert.Equal(originalCode, saved.Code);
        }
    }

    [Fact]
    public async Task ChargeType_ChangeSortOrder_MissingRecord_ReturnsNotFoundError()
    {
        var exception = await Assert.ThrowsAsync<BusinessException>(() => NewChargeTypeService()
            .ChangeSortOrderAsync(new ChangeChargeTypeSortOrderInput(int.MaxValue, 2)));

        Assert.Equal(ErrorType.NotFound, exception.ErrorType);
    }

    [Fact]
    public async Task ChargeType_GetById_ReturnsFormFieldsWithoutEntity()
    {
        var service = NewChargeTypeService();
        var name = Unique("B");
        var id = await service.CreateAsync(new ChargeCreate(name, ChargeTypeBehavior.UserManual, 4));

        var dto = await service.GetByIdAsync(new GetChargeTypeByIdInput(id));

        Assert.Equal(new ChargeTypeEditDto(id, name, ChargeTypeBehavior.UserManual, 4, false, false), dto);
        Assert.Null(await service.GetByIdAsync(new GetChargeTypeByIdInput(int.MaxValue)));
    }

    [Fact]
    public async Task ChargeType_Update_MissingRecord_ReturnsNotFoundError()
    {
        var edit = new ChargeEdit(int.MaxValue, Unique("B"), ChargeTypeBehavior.UserManual, 1, true);

        var exception = await Assert.ThrowsAsync<BusinessException>(() => NewChargeTypeService().UpdateAsync(edit));

        Assert.Equal(ErrorType.NotFound, exception.ErrorType);
    }

    // ---- Z8: DocumentType ----

    private static DocCreate DocInput(
        string? name = null,
        string? description = null,
        string extensions = "pdf,png",
        int maxSizeMb = 5,
        int sortOrder = 1,
        DocumentOwnerType target = DocumentOwnerType.Tenant,
        DocumentTenantScope scope = DocumentTenantScope.Hepsi)
        => new DocCreate(name ?? Unique("B"), description, target, scope, false, extensions, maxSizeMb, sortOrder, true);

    [Theory]
    [InlineData(DocumentOwnerType.Lease, DocumentTenantScope.Tuzel)]
    [InlineData(DocumentOwnerType.Payment, DocumentTenantScope.Gercek)]
    public async Task DocumentType_Create_NonTenantTargetWithTenantScope_Rejected(
        DocumentOwnerType target, DocumentTenantScope scope)
    {
        await AssertRejectsAsync(
            () => CreateDocType(NewDocumentTypeService(), DocInput(target: target, scope: scope)),
            "DocumentType.ApplicableTenantTypeInvalid", "ApplicableTenantType", DocumentTypeCount);
    }

    [Fact]
    public async Task DocumentType_Create_TenantTargetWithScope_Saved()
    {
        var input = DocInput(scope: DocumentTenantScope.Gercek);
        await CreateDocType(NewDocumentTypeService(), input);

        var saved = await _context.DocumentTypes.AsNoTracking().SingleAsync(type => type.Name == input.Name);
        Assert.Equal(DocumentTenantScope.Gercek, saved.ApplicableTenantType);
    }

    [Fact]
    public async Task DocumentType_Update_NonTenantTargetWithTenantScope_Rejected()
    {
        var service = NewDocumentTypeService();
        var create = DocInput();
        await service.CreateAsync(create);
        var id = await _context.DocumentTypes.Where(type => type.Name == create.Name).Select(type => type.Id).SingleAsync();
        _context.ChangeTracker.Clear();
        var edit = new DocEdit(id, Unique("D"), null, DocumentOwnerType.Payment, DocumentTenantScope.Tuzel, false, "pdf", 5, 1, true);

        var exception = await Assert.ThrowsAsync<BusinessValidationException>(() => service.UpdateAsync(edit));

        Assert.Equal("ApplicableTenantType", exception.Field);
    }

    private static Task CreateDocType(DocumentTypeService service, DocCreate input)
        => service.CreateAsync(input);

    [Theory]
    [InlineData(true, DocumentOwnerType.Tenant)]
    [InlineData(false, DocumentOwnerType.Payment)]
    public async Task DocumentType_Update_AppliesTargetProtection(bool isSystem, DocumentOwnerType expectedTarget)
    {
        var service = NewDocumentTypeService();
        var create = DocInput();
        await service.CreateAsync(create);
        var entity = await _context.DocumentTypes.SingleAsync(type => type.Name == create.Name);
        entity.IsSystem = isSystem;
        await _context.SaveChangesAsync();
        _context.ChangeTracker.Clear();
        var edit = new DocEdit(entity.Id, Unique("D"), "Yeni açıklama", DocumentOwnerType.Payment, DocumentTenantScope.Hepsi, true, "pdf", 6, 2, true);

        await service.UpdateAsync(edit);

        var saved = await _context.DocumentTypes.AsNoTracking().SingleAsync(type => type.Id == entity.Id);
        Assert.Equal(expectedTarget, saved.TargetEntity);
        Assert.Equal(edit.Name, saved.Name);
        Assert.Equal(edit.Description, saved.Description);
        Assert.True(saved.Required);
        Assert.Equal(edit.SortOrder, saved.SortOrder);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DocumentType_Update_MissingOrDeletedRecord_ReturnsNotFoundError(bool isDeleted)
    {
        var (service, id) = await MissingOrDeletedDocumentTypeAsync(isDeleted);
        var edit = new DocEdit(id, Unique("D"), null, DocumentOwnerType.Payment, DocumentTenantScope.Hepsi, false, "pdf", 5, 1, true);

        var exception = await Assert.ThrowsAsync<BusinessException>(() => service.UpdateAsync(edit));

        Assert.Equal(ErrorType.NotFound, exception.ErrorType);
        Assert.Null(await service.GetByIdAsync(new GetDocumentTypeByIdInput(id)));
        var toggle = await Assert.ThrowsAsync<BusinessException>(() => service.ToggleStatusAsync(new ToggleDocumentTypeStatusInput(id)));
        Assert.Equal(ErrorType.NotFound, toggle.ErrorType);
        var delete = await Assert.ThrowsAsync<BusinessException>(() => service.DeleteAsync(new DeleteDocumentTypeInput(id)));
        Assert.Equal(ErrorType.NotFound, delete.ErrorType);
    }

    private async Task<(DocumentTypeService Service, int Id)> MissingOrDeletedDocumentTypeAsync(bool isDeleted)
    {
        var service = NewDocumentTypeService();
        var id = int.MaxValue;
        if (isDeleted)
        {
            var create = DocInput();
            await service.CreateAsync(create);
            id = await _context.DocumentTypes.Where(type => type.Name == create.Name).Select(type => type.Id).SingleAsync();
            await service.DeleteAsync(new DeleteDocumentTypeInput(id));
            _context.ChangeTracker.Clear();
        }

        return (service, id);
    }

    [Theory]
    [InlineData("", "DocumentType.NameRequired", "Name")]
    [InlineData("  ", "DocumentType.NameRequired", "Name")]
    public async Task DocumentType_NameBlank_Rejected(string name, string code, string field)
        => await AssertRejectsAsync(
            () => CreateDocType(NewDocumentTypeService(), DocInput(name)), code, field, DocumentTypeCount);

    [Fact]
    public async Task DocumentType_NameBoundary()
    {
        await CreateDocType(NewDocumentTypeService(), DocInput(UniqueOfLength(DocumentTypeInputRules.NameMaxLength)));

        await AssertRejectsAsync(
            () => CreateDocType(NewDocumentTypeService(), DocInput(UniqueOfLength(DocumentTypeInputRules.NameMaxLength + 1))),
            "DocumentType.NameTooLong", "Name", DocumentTypeCount);
    }

    [Fact]
    public async Task DocumentType_DescriptionBoundary()
    {
        await CreateDocType(NewDocumentTypeService(),
            DocInput(description: new string('a', DocumentTypeInputRules.DescriptionMaxLength)));

        await AssertRejectsAsync(
            () => CreateDocType(NewDocumentTypeService(),
                DocInput(description: new string('a', DocumentTypeInputRules.DescriptionMaxLength + 1))),
            "DocumentType.DescriptionTooLong", "Description", DocumentTypeCount);
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    public async Task DocumentType_ExtensionsBlank_Rejected(string extensions)
        => await AssertRejectsAsync(
            () => CreateDocType(NewDocumentTypeService(), DocInput(extensions: extensions)),
            "DocumentType.AllowedExtensionsRequired", "AllowedExtensions", DocumentTypeCount);

    [Fact]
    public async Task DocumentType_ExtensionsBoundary()
    {
        var atLimit = string.Join(",", Enumerable.Repeat("pdf", 60)).Substring(0, DocumentTypeInputRules.AllowedExtensionsMaxLength);
        await CreateDocType(NewDocumentTypeService(), DocInput(extensions: atLimit));

        await AssertRejectsAsync(
            () => CreateDocType(NewDocumentTypeService(), DocInput(extensions: atLimit + "x")),
            "DocumentType.AllowedExtensionsTooLong", "AllowedExtensions", DocumentTypeCount);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(101)]
    public async Task DocumentType_MaxSizeOutOfRange_Rejected(int size)
        => await AssertRejectsAsync(
            () => CreateDocType(NewDocumentTypeService(), DocInput(maxSizeMb: size)),
            "DocumentType.MaxSizeMbOutOfRange", "MaxSizeMb", DocumentTypeCount);

    [Theory]
    [InlineData(1)]
    [InlineData(100)]
    public async Task DocumentType_MaxSizeBoundaries_Accepted(int size)
    {
        var before = await DocumentTypeCount();
        await CreateDocType(NewDocumentTypeService(), DocInput(maxSizeMb: size));
        Assert.Equal(before + 1, await DocumentTypeCount());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(10000)]
    public async Task DocumentType_SortOrderOutOfRange_Rejected(int order)
        => await AssertRejectsAsync(
            () => CreateDocType(NewDocumentTypeService(), DocInput(sortOrder: order)),
            "DocumentType.SortOrderOutOfRange", "SortOrder", DocumentTypeCount);

    [Theory]
    [InlineData(1)]
    [InlineData(9999)]
    public async Task DocumentType_SortOrderBoundaries_Accepted(int order)
    {
        var before = await DocumentTypeCount();
        await CreateDocType(NewDocumentTypeService(), DocInput(sortOrder: order));
        Assert.Equal(before + 1, await DocumentTypeCount());
    }

    [Fact]
    public async Task DocumentType_Update_RulesApplied_NoWrite()
    {
        var name = Unique("B");
        await CreateDocType(NewDocumentTypeService(), DocInput(name));
        var entity = await _context.DocumentTypes.SingleAsync(d => d.Name == name);
        _context.ChangeTracker.Clear();

        var exception = await Assert.ThrowsAsync<BusinessValidationException>(
            () => NewDocumentTypeService().UpdateAsync(new DocEdit(
                entity.Id, name, null, DocumentOwnerType.Tenant, DocumentTenantScope.Hepsi, false, "pdf", 101, 1, true)));
        Assert.Equal("DocumentType.MaxSizeMbOutOfRange", exception.Code);

        _context.ChangeTracker.Clear();
        Assert.Equal(5, (await _context.DocumentTypes.SingleAsync(d => d.Id == entity.Id)).MaxSizeMb);
    }

    [Fact]
    public async Task DocumentType_DeleteInput_SoftDeletesOnlyTheRequestedType()
    {
        var service = NewDocumentTypeService();
        var targetInput = DocInput();
        var otherInput = DocInput();
        await service.CreateAsync(targetInput);
        await service.CreateAsync(otherInput);
        var targetId = await _context.DocumentTypes.Where(item => item.Name == targetInput.Name)
            .Select(item => item.Id).SingleAsync();
        var otherId = await _context.DocumentTypes.Where(item => item.Name == otherInput.Name)
            .Select(item => item.Id).SingleAsync();
        _context.ChangeTracker.Clear();

        await service.DeleteAsync(new DeleteDocumentTypeInput(targetId));

        var target = await _context.DocumentTypes.IgnoreQueryFilters().AsNoTracking()
            .SingleAsync(item => item.Id == targetId);
        var other = await _context.DocumentTypes.AsNoTracking().SingleAsync(item => item.Id == otherId);
        Assert.True(target.IsDeleted);
        Assert.False(other.IsDeleted);
    }

    // ---- Z10: Store / StoreAccount ----

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Store_NameBlank_Rejected(string name)
        => await AssertRejectsAsync(
            () => NewStoreService().CreateAsync(new CreateStoreInput(name, null, true)),
            "Store.NameRequired", "Name", StoreCount);

    [Fact]
    public async Task Store_NameBoundary_TrimmedLength()
    {
        await NewStoreService().CreateAsync(new CreateStoreInput(
            "  " + UniqueOfLength(StoreInputRules.NameMaxLength) + "  ", null, true));

        await AssertRejectsAsync(
            () => NewStoreService().CreateAsync(new CreateStoreInput(
                UniqueOfLength(StoreInputRules.NameMaxLength + 1), null, true)),
            "Store.NameTooLong", "Name", StoreCount);
    }

    [Fact]
    public async Task Store_DescriptionBoundary()
    {
        await NewStoreService().CreateAsync(new CreateStoreInput(
            Unique("M"), new string('d', StoreInputRules.DescriptionMaxLength), true));

        await AssertRejectsAsync(
            () => NewStoreService().CreateAsync(new CreateStoreInput(
                Unique("M"), new string('d', StoreInputRules.DescriptionMaxLength + 1), true)),
            "Store.DescriptionTooLong", "Description", StoreCount);
    }

    [Fact]
    public async Task Store_Update_RulesApplied_NoWrite()
    {
        var name = Unique("M");
        var id = await NewStoreService().CreateAsync(new CreateStoreInput(name, null, true));
        _context.ChangeTracker.Clear();

        var exception = await Assert.ThrowsAsync<BusinessValidationException>(
            () => NewStoreService().UpdateAsync(new UpdateStoreInput(
                id, name, new string('d', StoreInputRules.DescriptionMaxLength + 1), true)));
        Assert.Equal("Store.DescriptionTooLong", exception.Code);

        _context.ChangeTracker.Clear();
        Assert.Null((await _context.Stores.SingleAsync(s => s.Id == id)).Description);
    }

    private static CreateStoreAccountVersionInput Account(
        int storeId,
        string merchantId = "merchant-1",
        string merchantUser = "merchant-user",
        string password = "secret")
        => new(storeId, PaymentProviderCodes.Paratika, CurrencyCodes.Try, merchantId, merchantUser, password);

    [Theory]
    [InlineData("", "merchant-user", "secret", "StoreAccount.MerchantIdRequired", "MerchantId")]
    [InlineData("merchant-1", "  ", "secret", "StoreAccount.MerchantUserRequired", "MerchantUser")]
    [InlineData("merchant-1", "merchant-user", "", "StoreAccount.MerchantPasswordRequired", "MerchantPassword")]
    public async Task StoreAccount_RequiredFields_RejectedWithoutWrite(
        string merchantId, string merchantUser, string password, string code, string field)
    {
        var storeId = await NewStoreService().CreateAsync(new CreateStoreInput(Unique("M"), null, true));

        await AssertRejectsAsync(
            () => NewStoreService().ReplaceAccountAsync(Account(storeId, merchantId, merchantUser, password)),
            code, field, () => _context.StoreAccounts.CountAsync());
    }

    [Fact]
    public async Task StoreAccount_LengthBoundaries()
    {
        var storeId = await NewStoreService().CreateAsync(new CreateStoreInput(Unique("M"), null, true));

        await NewStoreService().ReplaceAccountAsync(Account(
            storeId,
            new string('i', StoreInputRules.MerchantIdMaxLength),
            new string('u', StoreInputRules.MerchantUserMaxLength),
            new string('p', StoreInputRules.MerchantPasswordMaxLength)));

        Func<Task<int>> accounts = () => _context.StoreAccounts.CountAsync();
        await AssertRejectsAsync(
            () => NewStoreService().ReplaceAccountAsync(Account(storeId, new string('i', StoreInputRules.MerchantIdMaxLength + 1))),
            "StoreAccount.MerchantIdTooLong", "MerchantId", accounts);
        await AssertRejectsAsync(
            () => NewStoreService().ReplaceAccountAsync(Account(storeId, merchantUser: new string('u', StoreInputRules.MerchantUserMaxLength + 1))),
            "StoreAccount.MerchantUserTooLong", "MerchantUser", accounts);
        await AssertRejectsAsync(
            () => NewStoreService().ReplaceAccountAsync(Account(storeId, password: new string('p', StoreInputRules.MerchantPasswordMaxLength + 1))),
            "StoreAccount.MerchantPasswordTooLong", "MerchantPassword", accounts);
    }

    // ---- F17 ----

    [Fact]
    public async Task ReplaceAccount_InvalidNewAccount_KeepsOldAccountActive_AndWritesNothing()
    {
        var service = NewStoreService();
        var storeId = await service.CreateAsync(new CreateStoreInput(Unique("M"), null, true));
        await service.ReplaceAccountAsync(Account(storeId, "old-merchant"));
        _context.ChangeTracker.Clear();

        var exception = await Assert.ThrowsAsync<BusinessValidationException>(
            () => NewStoreService().ReplaceAccountAsync(Account(storeId, merchantUser: new string('u', 201))));
        Assert.Equal("StoreAccount.MerchantUserTooLong", exception.Code);

        _context.ChangeTracker.Clear();
        var accounts = await _context.StoreAccounts.Where(a => a.StoreId == storeId).ToListAsync();
        var only = Assert.Single(accounts);
        Assert.Equal("old-merchant", only.MerchantId);
        Assert.True(only.IsActive);
        Assert.Null(only.ValidUntil);
    }

    // ---- D1: kod üretimi ----

    private static string LongNameWithSpaceAtBoundary(int codeMax)
    {
        var guid = Guid.NewGuid().ToString("N").ToUpperInvariant();
        return guid + new string('A', codeMax - guid.Length - 1) + " BBBBBBBB";
    }

    [Fact]
    public async Task TenantCategory_LongName_CodeTruncatedToColumnLimit()
    {
        var name = UniqueOfLength(TenantCategoryInputRules.NameMaxLength);
        await NewCategoryService().CreateAsync(new CreateTenantCategoryInput(name, 1, true));

        var saved = await _context.Kategoriler.SingleAsync(c => c.Name == name);
        Assert.Equal(TenantCategoryInputRules.CodeMaxLength, saved.Code.Length);
        Assert.Equal(CodeSlugger.ToCode(name, TenantCategoryInputRules.CodeMaxLength), saved.Code);
    }

    [Fact]
    public async Task TenantCategory_TruncationDropsTrailingUnderscore()
    {
        var name = LongNameWithSpaceAtBoundary(TenantCategoryInputRules.CodeMaxLength + 1);
        await NewCategoryService().CreateAsync(new CreateTenantCategoryInput(name, 1, true));

        var saved = await _context.Kategoriler.SingleAsync(c => c.Name == name);
        Assert.False(saved.Code.EndsWith('_'));
        Assert.True(saved.Code.Length <= TenantCategoryInputRules.CodeMaxLength);
    }

    [Fact]
    public async Task TenantCategory_TruncatedCodeCollision_RejectedAsDuplicateName()
    {
        var prefix = UniqueOfLength(TenantCategoryInputRules.CodeMaxLength);
        await NewCategoryService().CreateAsync(new CreateTenantCategoryInput(prefix + "X", 1, true));

        var exception = await Assert.ThrowsAsync<BusinessValidationException>(
            () => NewCategoryService().CreateAsync(new CreateTenantCategoryInput(prefix + "Y", 1, true)));
        Assert.Equal("Name", exception.Field);
    }

    [Fact]
    public async Task Sector_LongName_CodeTruncated_AndSymbolOnlyNameRejected()
    {
        var name = UniqueOfLength(SectorInputRules.NameMaxLength);
        await NewSectorService().CreateAsync(new CreateSectorInput(name, 1, true));
        var saved = await _context.Kategoriler.SingleAsync(c => c.Name == name);
        Assert.Equal(SectorInputRules.CodeMaxLength, saved.Code.Length);

        await AssertRejectsAsync(
            () => NewSectorService().CreateAsync(new CreateSectorInput("!!! ---", 1, true)),
            "Sector.NameProducesEmptyCode", "Name", CategoryCount);
    }

    [Fact]
    public async Task TenantCategory_SymbolOnlyName_Rejected()
        => await AssertRejectsAsync(
            () => NewCategoryService().CreateAsync(new CreateTenantCategoryInput("*** ???", 1, true)),
            "TenantCategory.NameProducesEmptyCode", "Name", CategoryCount);

    [Fact]
    public async Task ChargeType_SymbolOnlyName_Rejected()
        => await AssertRejectsAsync(
            () => NewChargeTypeService().CreateAsync(new ChargeCreate("@@@", ChargeTypeBehavior.UserManual, 903)),
            "ChargeType.NameProducesEmptyCode", "Name", ChargeTypeCount);

    [Fact]
    public async Task DocumentType_LongName_CodeTruncated_AndSymbolOnlyNameRejected()
    {
        var name = UniqueOfLength(DocumentTypeInputRules.NameMaxLength);
        await CreateDocType(NewDocumentTypeService(), DocInput(name));
        var saved = await _context.DocumentTypes.SingleAsync(d => d.Name == name);
        Assert.Equal(DocumentTypeInputRules.CodeMaxLength, saved.Code.Length);

        await AssertRejectsAsync(
            () => CreateDocType(NewDocumentTypeService(), DocInput("--- !!!")),
            "DocumentType.NameProducesEmptyCode", "Name", DocumentTypeCount);
    }

    [Fact]
    public async Task Store_LongName_CodeTruncated_AndSymbolOnlyNameRejected()
    {
        var name = UniqueOfLength(StoreInputRules.NameMaxLength);
        var id = await NewStoreService().CreateAsync(new CreateStoreInput(name, null, true));
        var saved = await _context.Stores.SingleAsync(s => s.Id == id);
        Assert.Equal(StoreInputRules.CodeMaxLength, saved.Code.Length);
        Assert.Equal(CodeSlugger.ToCode(name, StoreInputRules.CodeMaxLength), saved.Code);

        await AssertRejectsAsync(
            () => NewStoreService().CreateAsync(new CreateStoreInput("... ,,,", null, true)),
            "Store.NameProducesEmptyCode", "Name", StoreCount);
    }
}
