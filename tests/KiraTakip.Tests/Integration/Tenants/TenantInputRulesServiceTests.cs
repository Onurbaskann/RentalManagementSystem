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

    private static CreateTenantInput ValidCreate(Seed seed) => new(
        string.Empty, "Test Kiracı", null, NewTaxNo(), "Test VD", null,
        "5551112233", "test@example.com", "Test adresi", seed.CategoryId, seed.SectorId, []);

    private static UpdateTenantInput ValidUpdate(Seed seed) => new(
        seed.IncompleteTenantId, seed.IncompleteTenantNo, "Test Kiracı", null, NewTaxNo(), "Test VD", null,
        "5551112233", "test@example.com", "Test adresi", seed.CategoryId, seed.SectorId);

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

    private static CreateTenantInput Apply(CreateTenantInput input, string field, string value) => field switch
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

    private static UpdateTenantInput Apply(UpdateTenantInput input, string field, string value) => field switch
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
            () => CreateService().CreateAsync(Apply(ValidCreate(seed), property, value)));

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
            () => CreateService().UpdateAsync(Apply(ValidUpdate(seed), property, value)));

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

        await CreateService().CreateAsync(Apply(ValidCreate(seed), property, value));

        Assert.Equal(before + 1, await CountAsync());
    }

    [Fact]
    public async Task Create_TenantNoAtLimit_Accepted()
    {
        var seed = await SeedAsync();
        var tenantNo = ("L" + Guid.NewGuid().ToString("N"))[..TenantInputRules.TenantNoMaxLength];

        await CreateService().CreateAsync(ValidCreate(seed) with { TenantNo = tenantNo });

        Assert.True(await _context.Tenants.AnyAsync(t => t.TenantNo == tenantNo));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Create_BlankTenantNo_IsGenerated(string tenantNo)
    {
        var seed = await SeedAsync();

        var created = await CreateService().CreateAsync(ValidCreate(seed) with { TenantNo = tenantNo });

        var stored = await _context.Tenants.SingleAsync(t => t.Id == created.TenantId);
        Assert.False(string.IsNullOrWhiteSpace(stored.TenantNo));
    }

    [Fact]
    public async Task Update_IncompleteTenant_PhoneOnlyChangeRejectedWithMissingFieldError()
    {
        var seed = await SeedAsync();
        var phoneOnly = new UpdateTenantInput(
            seed.IncompleteTenantId, seed.IncompleteTenantNo, "Eksik Kiracı", null, null, null, null,
            "5559998877", string.Empty, null, seed.CategoryId, seed.SectorId);

        var exception = await Assert.ThrowsAsync<BusinessValidationException>(
            () => CreateService().UpdateAsync(phoneOnly));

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

        await CreateService().UpdateAsync(ValidUpdate(seed));

        _context.ChangeTracker.Clear();
        var stored = await _context.Tenants.IgnoreQueryFilters().SingleAsync(t => t.Id == seed.IncompleteTenantId);
        Assert.Equal("5551112233", stored.Phone);
        Assert.Equal("Test adresi", stored.Address);
    }

    [Fact]
    public async Task Update_BlankTenantNo_KeepsExistingNumber()
    {
        var seed = await SeedAsync();

        await CreateService().UpdateAsync(ValidUpdate(seed) with { TenantNo = "  " });

        _context.ChangeTracker.Clear();
        var stored = await _context.Tenants.IgnoreQueryFilters().SingleAsync(t => t.Id == seed.IncompleteTenantId);
        Assert.Equal(seed.IncompleteTenantNo, stored.TenantNo);
    }
}
