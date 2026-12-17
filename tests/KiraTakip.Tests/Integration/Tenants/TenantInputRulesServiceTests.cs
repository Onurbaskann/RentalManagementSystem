using KiraTakip.Data;
using KiraTakip.Domain.Tenants;
using KiraTakip.Infrastructure.Exceptions;
using KiraTakip.Infrastructure.Persistence;
using KiraTakip.Models.Dtos.Tenant;
using KiraTakip.Models.Entities;
using KiraTakip.Models.Enums;
using KiraTakip.Repositories;
using KiraTakip.Repositories.Catalog;
using KiraTakip.Repositories.Documents;
using KiraTakip.Repositories.Leases;
using KiraTakip.Repositories.Payments;
using KiraTakip.Repositories.Tenants;
using KiraTakip.Services.Documents;
using KiraTakip.Services.Tenants;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace KiraTakip.Tests;

[Collection("Database collection")]
public sealed class TenantInputRulesServiceTests : IDisposable
{
    private readonly ApplicationDbContext _context;
    private readonly IDbContextTransaction _transaction;

    public TenantInputRulesServiceTests(DatabaseFixture fixture)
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

    private TenantService CreateService()
    {
        var scope = TestScopes.Global();
        var unitOfWork = new UnitOfWork(_context);
        return new TenantService(
            new TenantRepository(_context, TestBusinessClock.Create()),
            new CategoryRepository(_context),
            unitOfWork,
            new DocumentService(
                new DocumentRepository(_context),
                new DocumentContentRepository(_context),
                new DocumentTypeRepository(_context),
                new TenantRepository(_context, TestBusinessClock.Create()),
                new LeaseRepository(_context, TestBusinessClock.Create()),
                new PaymentAllocationRepository(_context),
                new PaymentTestDocumentAccessPolicy(),
                scope,
                new PaymentTestUserContext(),
                unitOfWork, TestBusinessClock.Create()),
            new SqlServerUniqueConstraintViolationDetector(),
            scope,
            new PaymentTestUserContext(),
            new TestCurrentUserPermissions(),
            TestBusinessClock.Create());
    }

    private sealed record Seed(int CategoryId, int SectorId, int IncompleteTenantId, string IncompleteTenantNo);

    private static string NewTaxNo() => Random.Shared.NextInt64(1_000_000_000, 10_000_000_000).ToString();

    private async Task<Seed> SeedAsync()
    {
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var category = new Category { Type = CategoryType.Tenant, Name = $"Kategori {suffix}", Code = $"KAT_{suffix}", Order = 1 };
        var sector = new Category { Type = CategoryType.Sector, Name = $"Sektör {suffix}", Code = $"SEK_{suffix}", Order = 1 };
        var incomplete = new Tenant
        {
            TenantNo = $"EK-{suffix}",
            Name = $"Eksik Kiracı {suffix}",
            TenantCategory = category,
            Sector = sector
        };
        _context.AddRange(category, sector, incomplete);
        await _context.SaveChangesAsync();
        await _context.DocumentTypes
            .Where(type => type.TargetEntity == DocumentOwnerType.Tenant && type.Required)
            .ExecuteUpdateAsync(set => set.SetProperty(type => type.Required, false));
        return new Seed(category.Id, sector.Id, incomplete.Id, incomplete.TenantNo);
    }

    private static SaveTenantInput ValidCreate(Seed seed) => new(
        null, string.Empty, "Test Kiracı", null, NewTaxNo(), "Test VD", null,
        "5551112233", "test@example.com", "Test adresi", seed.CategoryId, seed.SectorId, []);

    private static SaveTenantInput ValidUpdate(Seed seed) => new(
        seed.IncompleteTenantId, seed.IncompleteTenantNo, "Test Kiracı", null, NewTaxNo(), "Test VD", null,
        "5551112233", "test@example.com", "Test adresi", seed.CategoryId, seed.SectorId, []);

    public static TheoryData<string, string, string, string> Violations => new()
    {
        { "Name", "", "Tenant.NameRequired", "Name" },
        { "Name", "   ", "Tenant.NameRequired", "Name" },
        { "Name", new string('a', TenantInputRules.NameMaxLength + 1), "Tenant.NameTooLong", "Name" },
        { "TaxNo", "", "Tenant.TaxNoRequired", "TaxNo" },
        { "TaxNo", "123456789", "Tenant.TaxNoInvalid", "TaxNo" },
        { "TaxNo", "12345678901", "Tenant.TaxNoInvalid", "TaxNo" },
        { "TaxNo", "12345678AB", "Tenant.TaxNoInvalid", "TaxNo" },
        { "TaxOffice", "", "Tenant.TaxOfficeRequired", "TaxOffice" },
        { "TaxOffice", "  ", "Tenant.TaxOfficeRequired", "TaxOffice" },
        { "Address", "", "Tenant.AddressRequired", "Address" },
        { "Phone", "", "Tenant.PhoneRequired", "Phone" },
        { "Phone", new string('1', TenantInputRules.PhoneMaxLength + 1), "Tenant.PhoneTooLong", "Phone" },
        { "Email", "", "Tenant.EmailRequired", "Email" },
        { "Email", "gecersiz", "Tenant.EmailInvalid", "Email" },
        { "Email", "ab@", "Tenant.EmailInvalid", "Email" },
        { "Email", "x@test.local".PadLeft(TenantInputRules.EmailMaxLength + 1, 'a'), "Tenant.EmailTooLong", "Email" },
        { "TenantNo", new string('N', TenantInputRules.TenantNoMaxLength + 1), "Tenant.TenantNoTooLong", "TenantNo" },
    };

    public static TheoryData<string, string> Boundaries => new()
    {
        { "Name", new string('a', TenantInputRules.NameMaxLength) },
        { "Phone", new string('1', TenantInputRules.PhoneMaxLength) },
        { "Email", "x@test.local".PadLeft(TenantInputRules.EmailMaxLength, 'a') },
    };

    private static SaveTenantInput Apply(SaveTenantInput input, string field, string value) => field switch
    {
        "Name" => input with { Name = value },
        "TaxNo" => input with { TaxNo = value },
        "TaxOffice" => input with { TaxOffice = value },
        "Address" => input with { Address = value },
        "Phone" => input with { Phone = value },
        "Email" => input with { Email = value },
        "TenantNo" => input with { TenantNo = value },
        _ => throw new ArgumentOutOfRangeException(nameof(field))
    };

    private Task<int> CountAsync() => _context.Tenants.IgnoreQueryFilters().CountAsync();

    [Theory]
    [MemberData(nameof(Violations))]
    public async Task Create_RuleViolation_RejectedWithoutWrite(string property, string value, string code, string field)
    {
        var seed = await SeedAsync();
        var before = await CountAsync();

        var exception = await Assert.ThrowsAsync<BusinessValidationException>(
            () => CreateService().SaveAsync(Apply(ValidCreate(seed), property, value)));

        Assert.Equal(code, exception.Code);
        Assert.Equal(field, exception.Field);
        _context.ChangeTracker.Clear();
        Assert.Equal(before, await CountAsync());
    }

    [Theory]
    [MemberData(nameof(Violations))]
    public async Task Update_RuleViolation_RejectedWithoutWrite(string property, string value, string code, string field)
    {
        var seed = await SeedAsync();

        var exception = await Assert.ThrowsAsync<BusinessValidationException>(
            () => CreateService().SaveAsync(Apply(ValidUpdate(seed), property, value)));

        Assert.Equal(code, exception.Code);
        Assert.Equal(field, exception.Field);
        _context.ChangeTracker.Clear();
        var stored = await _context.Tenants.IgnoreQueryFilters().SingleAsync(t => t.Id == seed.IncompleteTenantId);
        Assert.Equal(seed.IncompleteTenantNo, stored.TenantNo);
        Assert.Equal(string.Empty, stored.Phone);
        Assert.Null(stored.Address);
    }

    [Theory]
    [MemberData(nameof(Boundaries))]
    public async Task Create_ValueAtLimit_Accepted(string property, string value)
    {
        var seed = await SeedAsync();
        var before = await CountAsync();

        await CreateService().SaveAsync(Apply(ValidCreate(seed), property, value));

        Assert.Equal(before + 1, await CountAsync());
    }

    [Fact]
    public async Task Create_TenantNoAtLimit_Accepted()
    {
        var seed = await SeedAsync();
        var tenantNo = ("L" + Guid.NewGuid().ToString("N"))[..TenantInputRules.TenantNoMaxLength];

        await CreateService().SaveAsync(ValidCreate(seed) with { TenantNo = tenantNo });

        Assert.True(await _context.Tenants.AnyAsync(t => t.TenantNo == tenantNo));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Create_BlankTenantNo_IsGenerated(string tenantNo)
    {
        var seed = await SeedAsync();

        var created = await CreateService().SaveAsync(ValidCreate(seed) with { TenantNo = tenantNo });

        var stored = await _context.Tenants.SingleAsync(t => t.Id == created.TenantId);
        Assert.False(string.IsNullOrWhiteSpace(stored.TenantNo));
    }

    [Fact]
    public async Task Save_EditBranch_IgnoresDocumentsAndInvitationRequest()
    {
        var seed = await SeedAsync();
        var before = await CountAsync();
        var input = ValidUpdate(seed) with
        {
            InitialInvitationRequested = true,
            Documents = [new TenantDocumentUploadInput(int.MaxValue, "belge.pdf", "application/pdf", [1, 2, 3])]
        };

        var saved = await CreateService().SaveAsync(input);

        Assert.Equal(seed.IncompleteTenantId, saved.TenantId);
        Assert.Equal(before, await CountAsync());
    }

    [Fact]
    public async Task Update_IncompleteTenant_PhoneOnlyChangeRejectedWithMissingFieldError()
    {
        var seed = await SeedAsync();
        var phoneOnly = new SaveTenantInput(
            seed.IncompleteTenantId, seed.IncompleteTenantNo, "Eksik Kiracı", null, null, null, null,
            "5559998877", string.Empty, null, seed.CategoryId, seed.SectorId, []);

        var exception = await Assert.ThrowsAsync<BusinessValidationException>(
            () => CreateService().SaveAsync(phoneOnly));

        Assert.Equal("Tenant.TaxNoRequired", exception.Code);
        Assert.Equal("TaxNo", exception.Field);
        _context.ChangeTracker.Clear();
        var stored = await _context.Tenants.IgnoreQueryFilters().SingleAsync(t => t.Id == seed.IncompleteTenantId);
        Assert.Equal(string.Empty, stored.Phone);
    }

    [Fact]
    public async Task Update_AllRequiredFieldsCompleted_Accepted()
    {
        var seed = await SeedAsync();

        await CreateService().SaveAsync(ValidUpdate(seed));

        _context.ChangeTracker.Clear();
        var stored = await _context.Tenants.IgnoreQueryFilters().SingleAsync(t => t.Id == seed.IncompleteTenantId);
        Assert.Equal("5551112233", stored.Phone);
        Assert.Equal("Test adresi", stored.Address);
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

    private static SaveTenantInput GercekCreate(Seed seed) => ValidCreate(seed) with
    {
        Type = TenantType.Gercek,
        Name = "Test Kişi",
        TaxNo = NewTckn(),
        TaxOffice = null
    };

    [Fact]
    public async Task Create_Gercek_ValidTcknWithoutTaxOffice_AcceptedAndCommercialFieldsCleared()
    {
        var seed = await SeedAsync();

        var created = await CreateService().SaveAsync(GercekCreate(seed) with
        {
            TradeRegistryNo = "TS-1",
            MersisNo = "0123456789012345"
        });

        _context.ChangeTracker.Clear();
        var stored = await _context.Tenants.SingleAsync(t => t.Id == created.TenantId);
        Assert.Equal(TenantType.Gercek, stored.Type);
        Assert.Null(stored.TradeRegistryNo);
        Assert.Null(stored.MersisNo);
        Assert.Null(stored.TaxOffice);
    }

    [Fact]
    public async Task Create_Tuzel_KeepsCommercialFields()
    {
        var seed = await SeedAsync();

        var created = await CreateService().SaveAsync(ValidCreate(seed) with
        {
            TradeRegistryNo = "TS-1",
            MersisNo = "0123456789012345"
        });

        _context.ChangeTracker.Clear();
        var stored = await _context.Tenants.SingleAsync(t => t.Id == created.TenantId);
        Assert.Equal(TenantType.Tuzel, stored.Type);
        Assert.Equal("TS-1", stored.TradeRegistryNo);
        Assert.Equal("0123456789012345", stored.MersisNo);
    }

    [Theory]
    [InlineData("1234567890")]
    [InlineData("10000000147")]
    [InlineData("01234567840")]
    public async Task Create_Gercek_InvalidIdentityNo_Rejected(string taxNo)
    {
        var seed = await SeedAsync();

        var exception = await Assert.ThrowsAsync<BusinessValidationException>(
            () => CreateService().SaveAsync(GercekCreate(seed) with { TaxNo = taxNo }));

        Assert.Equal("Tenant.TaxNoInvalid", exception.Code);
        Assert.Equal("TaxNo", exception.Field);
        Assert.Contains("T.C. Kimlik No", exception.Message);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(99)]
    public async Task Create_UndefinedType_RejectedWithoutWrite(int type)
    {
        var seed = await SeedAsync();
        var before = await CountAsync();

        var exception = await Assert.ThrowsAsync<BusinessValidationException>(
            () => CreateService().SaveAsync(ValidCreate(seed) with { Type = (TenantType)type }));

        Assert.Equal("Tenant.TypeInvalid", exception.Code);
        Assert.Equal("Type", exception.Field);
        _context.ChangeTracker.Clear();
        Assert.Equal(before, await CountAsync());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(99)]
    public async Task Update_UndefinedType_RejectedWithoutChange(int type)
    {
        var seed = await SeedAsync();

        var exception = await Assert.ThrowsAsync<BusinessValidationException>(
            () => CreateService().SaveAsync(ValidUpdate(seed) with { Type = (TenantType)type }));

        Assert.Equal("Tenant.TypeInvalid", exception.Code);
        Assert.Equal("Type", exception.Field);
        _context.ChangeTracker.Clear();
        var stored = await _context.Tenants.IgnoreQueryFilters().SingleAsync(t => t.Id == seed.IncompleteTenantId);
        Assert.Equal(TenantType.Tuzel, stored.Type);
        Assert.Equal(string.Empty, stored.Phone);
    }

    [Fact]
    public async Task Create_Tuzel_ElevenDigitTckn_Rejected()
    {
        var seed = await SeedAsync();

        var exception = await Assert.ThrowsAsync<BusinessValidationException>(
            () => CreateService().SaveAsync(ValidCreate(seed) with { TaxNo = NewTckn() }));

        Assert.Equal("Tenant.TaxNoInvalid", exception.Code);
    }

    [Fact]
    public async Task Create_Gercek_RequiredFieldsStillEnforced()
    {
        var seed = await SeedAsync();

        var exception = await Assert.ThrowsAsync<BusinessValidationException>(
            () => CreateService().SaveAsync(GercekCreate(seed) with { Phone = "" }));

        Assert.Equal("Tenant.PhoneRequired", exception.Code);
    }

    [Fact]
    public async Task Create_Tuzel_TaxOfficeStillRequired()
    {
        var seed = await SeedAsync();

        var exception = await Assert.ThrowsAsync<BusinessValidationException>(
            () => CreateService().SaveAsync(ValidCreate(seed) with { TaxOffice = null }));

        Assert.Equal("Tenant.TaxOfficeRequired", exception.Code);
    }

    [Fact]
    public async Task Create_Gercek_DuplicateTckn_MessageUsesKimlikNo()
    {
        var seed = await SeedAsync();
        var input = GercekCreate(seed);
        await CreateService().SaveAsync(input);

        var exception = await Assert.ThrowsAsync<BusinessValidationException>(
            () => CreateService().SaveAsync(input));

        Assert.Equal("Tenant.TaxNoConflict", exception.Code);
        Assert.Contains("T.C. Kimlik No", exception.Message);
    }

    [Fact]
    public async Task Update_TuzelToGercek_RevalidatesAndClearsCommercialFields()
    {
        var seed = await SeedAsync();
        var toGercek = ValidUpdate(seed) with
        {
            Type = TenantType.Gercek,
            TaxOffice = null,
            TradeRegistryNo = "TS-1",
            MersisNo = "0123456789012345"
        };

        var exception = await Assert.ThrowsAsync<BusinessValidationException>(
            () => CreateService().SaveAsync(toGercek));
        Assert.Equal("Tenant.TaxNoInvalid", exception.Code);
        _context.ChangeTracker.Clear();
        var unchanged = await _context.Tenants.IgnoreQueryFilters().SingleAsync(t => t.Id == seed.IncompleteTenantId);
        Assert.Equal(TenantType.Tuzel, unchanged.Type);

        await CreateService().SaveAsync(toGercek with { TaxNo = NewTckn() });

        _context.ChangeTracker.Clear();
        var stored = await _context.Tenants.IgnoreQueryFilters().SingleAsync(t => t.Id == seed.IncompleteTenantId);
        Assert.Equal(TenantType.Gercek, stored.Type);
        Assert.Null(stored.TradeRegistryNo);
        Assert.Null(stored.MersisNo);
    }

    [Fact]
    public async Task Update_Gercek_WithTaxOffice_KeepsTaxOffice()
    {
        var seed = await SeedAsync();

        await CreateService().SaveAsync(ValidUpdate(seed) with
        {
            Type = TenantType.Gercek,
            TaxNo = NewTckn(),
            TaxOffice = "Bornova VD"
        });

        _context.ChangeTracker.Clear();
        var stored = await _context.Tenants.IgnoreQueryFilters().SingleAsync(t => t.Id == seed.IncompleteTenantId);
        Assert.Equal(TenantType.Gercek, stored.Type);
        Assert.Equal("Bornova VD", stored.TaxOffice);
    }

    [Fact]
    public async Task Update_GercekToTuzel_WithTckn_Rejected()
    {
        var seed = await SeedAsync();
        await CreateService().SaveAsync(ValidUpdate(seed) with
        {
            Type = TenantType.Gercek,
            TaxNo = NewTckn(),
            TaxOffice = null
        });

        var exception = await Assert.ThrowsAsync<BusinessValidationException>(
            () => CreateService().SaveAsync(ValidUpdate(seed) with { TaxNo = NewTckn() }));

        Assert.Equal("Tenant.TaxNoInvalid", exception.Code);
        _context.ChangeTracker.Clear();
        var stored = await _context.Tenants.IgnoreQueryFilters().SingleAsync(t => t.Id == seed.IncompleteTenantId);
        Assert.Equal(TenantType.Gercek, stored.Type);
    }

    [Fact]
    public async Task Update_BlankTenantNo_KeepsExistingNumber()
    {
        var seed = await SeedAsync();

        await CreateService().SaveAsync(ValidUpdate(seed) with { TenantNo = "  " });

        _context.ChangeTracker.Clear();
        var stored = await _context.Tenants.IgnoreQueryFilters().SingleAsync(t => t.Id == seed.IncompleteTenantId);
        Assert.Equal(seed.IncompleteTenantNo, stored.TenantNo);
    }
}
