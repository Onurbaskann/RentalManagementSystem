using Castle.DynamicProxy;
using KiraTakip.Data;
using KiraTakip.Infrastructure.Exceptions;
using KiraTakip.Infrastructure.Transactions;
using KiraTakip.Models.Constants;
using KiraTakip.Models.Dtos.Lease;
using KiraTakip.Models.Entities;
using KiraTakip.Models.Enums;
using KiraTakip.Services.Interfaces.Leases;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace KiraTakip.Tests.Integration.SecurityLifecycle;

/// <summary>
/// CreateDraft sırasında belge kaydı hata verirse işlem transaction proxy'si ile geri alınır: taslak, alan satırları,
/// tarife, inceleme geçmişi ve hatadan önce kaydedilmiş belgelerin hiçbiri kalmaz. Gerçek commit/rollback
/// sınandığı için tohum veri commit edilir ve test sonunda silinir.
/// </summary>
[Collection("Database collection")]
public class LeaseDraftDocumentRollbackTests : IAsyncLifetime
{
    private readonly DatabaseFixture _fixture;
    private readonly LifecycleTrash _trash = new();
    private bool? _originalRentChargeTypeActive;

    public LeaseDraftDocumentRollbackTests(DatabaseFixture fixture) => _fixture = fixture;

    public async Task InitializeAsync()
    {
        await _trash.MarkAsync(_fixture);
        await using var ctx = _fixture.CreateContext();
        _originalRentChargeTypeActive = await ctx.ChargeTypes
            .Where(t => t.Code == BorcTipiConsts.Kira)
            .Select(t => (bool?)t.IsActive)
            .SingleOrDefaultAsync();
    }

    public async Task DisposeAsync()
    {
        try
        {
        await using (var ctx = _fixture.CreateContext())
        {
            await ctx.SozlesmeIncelemeGecmisleri.IgnoreQueryFilters()
                .Where(h => _trash.UserIds.Contains(h.ActorUserId)).ExecuteDeleteAsync();
            var leaseIds = await ctx.Leases.IgnoreQueryFilters()
                .Where(l => _trash.TenantIds.Contains(l.TenantId)).Select(l => l.Id).ToListAsync();
            await ctx.DocumentContents.Where(c => ctx.Belgeler.IgnoreQueryFilters()
                .Any(d => d.Id == c.DocumentId && _trash.DocumentTypeIds.Contains(d.DocumentTypeId))).ExecuteDeleteAsync();
            await ctx.Belgeler.IgnoreQueryFilters()
                .Where(d => _trash.DocumentTypeIds.Contains(d.DocumentTypeId)).ExecuteDeleteAsync();
            await ctx.SozlesmeIslemGecmisleri.IgnoreQueryFilters()
                .Where(a => leaseIds.Contains(a.LeaseId)).ExecuteDeleteAsync();
            await ctx.SozlesmeTarifeler.IgnoreQueryFilters()
                .Where(r => leaseIds.Contains(r.LeaseId)).ExecuteDeleteAsync();
            await ctx.LeaseAreas.IgnoreQueryFilters()
                .Where(a => leaseIds.Contains(a.LeaseId)).ExecuteDeleteAsync();
            await ctx.Leases.IgnoreQueryFilters().Where(l => leaseIds.Contains(l.Id)).ExecuteDeleteAsync();
            if (_originalRentChargeTypeActive == false)
            {
                await ctx.ChargeTypes.Where(t => t.Code == BorcTipiConsts.Kira)
                    .ExecuteUpdateAsync(s => s.SetProperty(t => t.IsActive, false));
            }
        }
        }
        finally
        {
            await _trash.CleanupAsync(_fixture);
        }
    }

    [Fact]
    public async Task CreateDraft_SecondDocumentFails_RollsBackDraftAndEarlierDocuments()
    {
        await using var ctx = _fixture.CreateContext();
        var harness = new LeaseServiceTestHarness(ctx);
        var seed = await harness.SeedAsync();
        _trash.UserIds.AddRange([seed.ApplicantId, seed.ReviewerId]);
        _trash.TenantIds.Add(seed.TenantId);
        _trash.SpaceIds.Add(seed.SpaceId);
        _trash.SpaceTypeIds.Add(await ctx.Spaces.Where(s => s.Id == seed.SpaceId).Select(s => s.SpaceTypeId).SingleAsync());
        var suffix = LifecycleData.NewSuffix();
        var documentType = new DocumentType
        {
            Code = $"LCDOC_{suffix}",
            Name = $"Yaşam Döngüsü Belgesi {suffix}",
            TargetEntity = DocumentOwnerType.Lease,
            Required = false,
            AllowedExtensions = "pdf",
            MaxSizeMb = 5,
            IsActive = true
        };
        ctx.DocumentTypes.Add(documentType);
        await ctx.SaveChangesAsync();
        _trash.DocumentTypeIds.Add(documentType.Id);

        var service = new ProxyGenerator().CreateInterfaceProxyWithTarget<ILeaseService>(
            harness.CreateService(seed.ApplicantId),
            new TransactionInterceptor(ctx, NullLogger<TransactionInterceptor>.Instance).ToInterceptor());
        var input = new CreateLeaseDraftInput(
            [seed.SpaceId],
            seed.TenantId,
            new DateTime(2026, 1, 1),
            new DateTime(2026, 12, 31),
            DueDateRuleType.FixedDayOfMonth,
            10,
            "Belge hatası testi",
            harness.Rates(seed),
            seed.ApplicantId,
            Documents:
            [
                new LeaseDraftDocumentUploadInput(documentType.Id, "birinci.pdf", "application/pdf", [1, 2, 3]),
                new LeaseDraftDocumentUploadInput(documentType.Id, "ikinci.exe", "application/octet-stream", [4, 5, 6])
            ]);

        var exception = await Assert.ThrowsAsync<BusinessException>(() => service.CreateDraftAsync(input));

        Assert.Equal("Document.UnsupportedExtension", exception.Code);
        Assert.Null(ctx.Database.CurrentTransaction);
        await using var verify = _fixture.CreateContext();
        Assert.False(await verify.Leases.IgnoreQueryFilters().AnyAsync(l => l.TenantId == seed.TenantId));
        Assert.False(await verify.LeaseAreas.IgnoreQueryFilters().AnyAsync(a => a.SpaceId == seed.SpaceId));
        Assert.False(await verify.Belgeler.IgnoreQueryFilters().AnyAsync(d => d.DocumentTypeId == documentType.Id));
        Assert.False(await verify.SozlesmeIncelemeGecmisleri.IgnoreQueryFilters()
            .AnyAsync(h => h.ActorUserId == seed.ApplicantId));
    }
}
