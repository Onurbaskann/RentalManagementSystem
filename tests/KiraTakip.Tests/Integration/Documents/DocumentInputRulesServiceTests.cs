using KiraTakip.Data;
using KiraTakip.Domain.Documents;
using KiraTakip.Infrastructure.Exceptions;
using KiraTakip.Models.Dtos.Document;
using KiraTakip.Models.Entities;
using KiraTakip.Models.Enums;
using KiraTakip.Repositories;
using KiraTakip.Repositories.Documents;
using KiraTakip.Repositories.Leases;
using KiraTakip.Repositories.Payments;
using KiraTakip.Repositories.Tenants;
using KiraTakip.Services.Documents;
using KiraTakip.Tests.Integration.Payments;
using KiraTakip.Tests.Integration.Security;
using Microsoft.EntityFrameworkCore;

namespace KiraTakip.Tests.Integration.Documents;

[Collection("Database collection")]
public sealed class DocumentInputRulesServiceTests(DatabaseFixture fixture) : ScopeTestBase(fixture)
{
    private DocumentService Service()
        => new(
            new DocumentRepository(Ctx), new DocumentContentRepository(Ctx), new DocumentTypeRepository(Ctx),
            new TenantRepository(Ctx, TestBusinessClock.Create()), new LeaseRepository(Ctx, TestBusinessClock.Create()),
            new PaymentAllocationRepository(Ctx), new PaymentTestDocumentAccessPolicy(), TestScopes.Global(),
            new PaymentTestUserContext(), new UnitOfWork(Ctx), TestBusinessClock.Create());

    private async Task<(DocumentType Type, string Extension)> PaymentTypeAsync()
    {
        var type = await Ctx.DocumentTypes
            .Where(item => item.TargetEntity == DocumentOwnerType.Payment && item.IsActive)
            .OrderByDescending(item => item.IsSystem)
            .FirstAsync();
        var extension = type.AllowedExtensions
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .First().TrimStart('.');
        return (type, extension);
    }

    private static UploadDocumentInput Input(int ownerId, DocumentType type, string extension) => new(
        DocumentOwnerType.Payment, ownerId, type.Id, $"dekont.{extension}", "application/pdf", [1, 2, 3]);

    private async Task AssertBothPathsRejectAsync(
        Func<DocumentService, Task> upload, Func<DocumentService, Task> attach, string code, string field)
    {
        var before = await Ctx.Belgeler.CountAsync();
        foreach (var call in new[] { upload, attach })
        {
            var exception = await Assert.ThrowsAsync<BusinessValidationException>(() => call(Service()));
            Assert.Equal(code, exception.Code);
            Assert.Equal(field, exception.Field);
        }

        Ctx.ChangeTracker.Clear();
        Assert.Equal(before, await Ctx.Belgeler.CountAsync());
    }

    private async Task RunRejectionAsync(
        Func<UploadDocumentInput, UploadDocumentInput> change, string code, string field)
    {
        var matrix = await SeedAsync();
        var (type, extension) = await PaymentTypeAsync();
        var input = change(Input(matrix.A1.Payment.Id, type, extension));
        await AssertBothPathsRejectAsync(
            service => service.UploadAsync(input), service => service.AttachToCreatedRecordAsync(input), code, field);
    }

    [Fact]
    public Task EmptyContent_Rejected()
        => RunRejectionAsync(input => input with { Content = [] }, "Document.ContentEmpty", "File");

    [Fact]
    public Task FileNameOverLimit_Rejected()
        => RunRejectionAsync(
            input => input with { FileName = new string('a', DocumentInputRules.FileNameMaxLength - 3) + ".pdf" },
            "Document.FileNameTooLong", "File");

    [Fact]
    public Task MimeTypeOverLimit_Rejected()
        => RunRejectionAsync(
            input => input with { MimeType = new string('m', DocumentInputRules.MimeTypeMaxLength + 1) },
            "Document.MimeTypeTooLong", "File");

    [Fact]
    public Task DescriptionOverLimit_Rejected()
        => RunRejectionAsync(
            input => input with { Description = new string('d', DocumentInputRules.DescriptionMaxLength + 1) },
            "Document.DescriptionTooLong", "Description");

    private async Task<(int All, int Legal, int Person)> AddTenantTypesAsync(bool required)
    {
        var suffix = Guid.NewGuid().ToString("N")[..8];
        DocumentType Make(string tag, DocumentTenantScope scope) => new()
        {
            Code = $"K4_{tag}_{suffix}",
            Name = $"K4 {tag} {suffix}",
            TargetEntity = DocumentOwnerType.Tenant,
            ApplicableTenantType = scope,
            Required = required,
            AllowedExtensions = "pdf",
            MaxSizeMb = 5,
            IsActive = true
        };
        var all = Make("H", DocumentTenantScope.Hepsi);
        var legal = Make("T", DocumentTenantScope.Tuzel);
        var person = Make("G", DocumentTenantScope.Gercek);
        Ctx.DocumentTypes.AddRange(all, legal, person);
        await Ctx.SaveChangesAsync();
        return (all.Id, legal.Id, person.Id);
    }

    [Theory]
    [InlineData(TenantType.Tuzel)]
    [InlineData(TenantType.Gercek)]
    public async Task GetTypes_WithTenantType_ReturnsAllAndMatchingOnly(TenantType tenantType)
    {
        var (all, legal, person) = await AddTenantTypesAsync(required: false);

        var ids = (await Service().GetTypesAsync(new GetDocumentTypesInput(DocumentOwnerType.Tenant, TenantType: tenantType)))
            .Select(type => type.Id).ToHashSet();

        Assert.Contains(all, ids);
        Assert.Equal(tenantType == TenantType.Tuzel, ids.Contains(legal));
        Assert.Equal(tenantType == TenantType.Gercek, ids.Contains(person));
    }

    [Fact]
    public async Task GetTypes_WithoutTenantType_ReturnsAllScopes()
    {
        var (all, legal, person) = await AddTenantTypesAsync(required: false);

        var ids = (await Service().GetTypesAsync(new GetDocumentTypesInput(DocumentOwnerType.Tenant)))
            .Select(type => type.Id).ToHashSet();

        Assert.Contains(all, ids);
        Assert.Contains(legal, ids);
        Assert.Contains(person, ids);
    }

    [Fact]
    public async Task GetTypes_RequiredOnlyForPerson_ExcludesLegalEntityRequiredType()
    {
        var (all, legal, person) = await AddTenantTypesAsync(required: true);

        var ids = (await Service().GetTypesAsync(
                new GetDocumentTypesInput(DocumentOwnerType.Tenant, RequiredOnly: true, TenantType: TenantType.Gercek)))
            .Select(type => type.Id).ToHashSet();

        Assert.Contains(all, ids);
        Assert.Contains(person, ids);
        Assert.DoesNotContain(legal, ids);
    }

    [Theory]
    [InlineData(TenantType.Tuzel)]
    [InlineData(TenantType.Gercek)]
    public async Task Upload_TenantDocumentOfOtherTenantType_Rejected(TenantType tenantType)
    {
        var matrix = await SeedAsync();
        var (all, legal, person) = await AddTenantTypesAsync(required: false);
        matrix.A1.Tenant.Type = tenantType;
        await Ctx.SaveChangesAsync();
        var wrongTypeId = tenantType == TenantType.Tuzel ? person : legal;
        var rightTypeId = tenantType == TenantType.Tuzel ? legal : person;

        UploadDocumentInput Upload(int typeId) => new(
            DocumentOwnerType.Tenant, matrix.A1.Tenant.Id, typeId, "belge.pdf", "application/pdf", [1, 2, 3]);

        foreach (var call in new Func<UploadDocumentInput, Task>[]
                 { Service().UploadAsync, Service().AttachToCreatedRecordAsync })
        {
            var exception = await Assert.ThrowsAsync<BusinessValidationException>(() => call(Upload(wrongTypeId)));
            Assert.Equal("Tenant.InvalidDocumentType", exception.Code);
            Assert.Equal($"dosya_{wrongTypeId}", exception.Field);
        }

        await Service().UploadAsync(Upload(rightTypeId));
        await Service().UploadAsync(Upload(all));
    }

    [Fact]
    public async Task FieldsAtLimit_Accepted()
    {
        var matrix = await SeedAsync();
        var (type, extension) = await PaymentTypeAsync();
        var fileName = new string('a', DocumentInputRules.FileNameMaxLength - extension.Length - 1) + "." + extension;
        Assert.Equal(DocumentInputRules.FileNameMaxLength, fileName.Length);

        await Service().UploadAsync(Input(matrix.A1.Payment.Id, type, extension) with
        {
            FileName = fileName,
            MimeType = new string('m', DocumentInputRules.MimeTypeMaxLength),
            Description = new string('d', DocumentInputRules.DescriptionMaxLength)
        });

        Ctx.ChangeTracker.Clear();
        var stored = await Ctx.Belgeler.SingleAsync(item =>
            item.OwnerType == DocumentOwnerType.Payment && item.OwnerId == matrix.A1.Payment.Id);
        Assert.Equal(fileName, stored.FileName);
    }
}
