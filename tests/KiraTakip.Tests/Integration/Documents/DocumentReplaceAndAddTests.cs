using KiraTakip.Data;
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

// Belge paneli: "Ekle" aynı türdeki belgeleri geçersiz yapmaz, "Güncelle" yalnız seçilen belgeyi değiştirir.
[Collection("Database collection")]
public sealed class DocumentReplaceAndAddTests(DatabaseFixture fixture) : ScopeTestBase(fixture)
{
    private DocumentService Service()
        => new(
            new DocumentRepository(Ctx), new DocumentContentRepository(Ctx), new DocumentTypeRepository(Ctx),
            new TenantRepository(Ctx, TestBusinessClock.Create()), new LeaseRepository(Ctx, TestBusinessClock.Create()),
            new PaymentAllocationRepository(Ctx), new PaymentTestDocumentAccessPolicy(), TestScopes.Global(),
            new PaymentTestUserContext(), new UnitOfWork(Ctx), TestBusinessClock.Create());

    private async Task<(int PaymentId, int OtherPaymentId, DocumentType Type, DocumentType OtherType)> SetupAsync()
    {
        var matrix = await SeedAsync();
        var suffix = Guid.NewGuid().ToString("N")[..8];
        DocumentType Make(string tag) => new()
        {
            Code = $"COK_{tag}_{suffix}",
            Name = $"Çoklu {tag} {suffix}",
            TargetEntity = DocumentOwnerType.Payment,
            AllowedExtensions = "pdf",
            MaxSizeMb = 5,
            IsActive = true
        };
        var type = Make("A");
        var otherType = Make("B");
        Ctx.DocumentTypes.AddRange(type, otherType);
        await Ctx.SaveChangesAsync();
        return (matrix.A1.Payment.Id, matrix.A2.Payment.Id, type, otherType);
    }

    private static UploadDocumentInput Add(int ownerId, DocumentType type, string name, int? replaceId = null) => new(
        DocumentOwnerType.Payment, ownerId, type.Id, name, "application/pdf", [1, 2, 3],
        InvalidateOld: false, ReplaceDocumentId: replaceId);

    private async Task<List<Document>> DocumentsAsync(int ownerId, DocumentType type)
    {
        Ctx.ChangeTracker.Clear();
        return await Ctx.Belgeler
            .Where(item => item.OwnerType == DocumentOwnerType.Payment && item.OwnerId == ownerId
                && item.DocumentTypeId == type.Id && !item.IsDeleted)
            .OrderBy(item => item.Id)
            .ToListAsync();
    }

    [Fact]
    public async Task Add_KeepsExistingDocumentsOfSameTypeValid()
    {
        var (paymentId, _, type, _) = await SetupAsync();

        await Service().UploadAsync(Add(paymentId, type, "ilk.pdf"));
        await Service().UploadAsync(Add(paymentId, type, "ikinci.pdf"));

        var documents = await DocumentsAsync(paymentId, type);
        Assert.Equal(2, documents.Count);
        Assert.All(documents, document => Assert.False(document.IsInvalid));
    }

    [Fact]
    public async Task Replace_InvalidatesOnlySelectedDocument()
    {
        var (paymentId, _, type, _) = await SetupAsync();
        await Service().UploadAsync(Add(paymentId, type, "ilk.pdf"));
        await Service().UploadAsync(Add(paymentId, type, "ikinci.pdf"));
        var before = await DocumentsAsync(paymentId, type);

        await Service().UploadAsync(Add(paymentId, type, "yeni.pdf", replaceId: before[0].Id));

        var after = await DocumentsAsync(paymentId, type);
        Assert.Equal(3, after.Count);
        var replaced = after.Single(item => item.Id == before[0].Id);
        var untouched = after.Single(item => item.Id == before[1].Id);
        var added = after.Single(item => item.FileName == "yeni.pdf");
        Assert.True(replaced.IsInvalid);
        Assert.Equal(added.Id, replaced.ReplacedByDocumentId);
        Assert.NotNull(replaced.InvalidationDate);
        Assert.False(untouched.IsInvalid);
        Assert.False(added.IsInvalid);
    }

    [Fact]
    public async Task Replace_TargetOfOtherOwnerTypeOrInvalid_RejectedWithoutWriting()
    {
        var (paymentId, otherPaymentId, type, otherType) = await SetupAsync();
        await Service().UploadAsync(Add(paymentId, type, "ilk.pdf"));
        await Service().UploadAsync(Add(otherPaymentId, type, "baska-sahip.pdf"));
        await Service().UploadAsync(Add(paymentId, otherType, "baska-tur.pdf"));
        var own = (await DocumentsAsync(paymentId, type)).Single();
        var otherOwner = (await DocumentsAsync(otherPaymentId, type)).Single();
        var otherTypeDocument = (await DocumentsAsync(paymentId, otherType)).Single();
        await Service().UploadAsync(Add(paymentId, type, "degisen.pdf", replaceId: own.Id));
        var before = await Ctx.Belgeler.CountAsync();

        foreach (var targetId in new[] { otherOwner.Id, otherTypeDocument.Id, own.Id, int.MaxValue })
        {
            var exception = await Assert.ThrowsAsync<BusinessException>(
                () => Service().UploadAsync(Add(paymentId, type, "red.pdf", replaceId: targetId)));
            Assert.Equal("Document.ReplaceTargetNotFound", exception.Code);
        }

        Ctx.ChangeTracker.Clear();
        Assert.Equal(before, await Ctx.Belgeler.CountAsync());
        Assert.False((await Ctx.Belgeler.SingleAsync(item => item.Id == otherOwner.Id)).IsInvalid);
        Assert.False((await Ctx.Belgeler.SingleAsync(item => item.Id == otherTypeDocument.Id)).IsInvalid);
    }
}
