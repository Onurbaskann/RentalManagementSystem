using System.Globalization;
using System.Security.Cryptography;
using KiraTakip.Data;
using KiraTakip.Domain.Charges;
using KiraTakip.Infrastructure.Exceptions;
using KiraTakip.Models.Constants;
using KiraTakip.Models.Dtos;
using KiraTakip.Models.Dtos.Lease;
using KiraTakip.Models.Dtos.ManualCharge;
using KiraTakip.Models.Dtos.Payment;
using KiraTakip.Models.Dtos.Pricing;
using KiraTakip.Models.Dtos.Sector;
using KiraTakip.Models.Dtos.Space;
using KiraTakip.Models.Dtos.Tenant;
using KiraTakip.Models.Dtos.TenantCategory;
using KiraTakip.Models.Entities;
using KiraTakip.Models.Enums;
using KiraTakip.Services.Interfaces.Charges;
using KiraTakip.Services.Interfaces.Documents;
using UploadDocumentInput = KiraTakip.Models.Dtos.Document.UploadDocumentInput;
using KiraTakip.Services.Interfaces.Identity;
using KiraTakip.Services.Interfaces.Leases;
using KiraTakip.Services.Interfaces.Payments;
using KiraTakip.Services.Interfaces.Pricing;
using KiraTakip.Services.Interfaces.Settings;
using KiraTakip.Services.Interfaces.Spaces;
using KiraTakip.Services.Interfaces.Tenants;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;
using DocumentTypeCreateInput = KiraTakip.Models.Dtos.DocumentType.CreateInput;
using ChargeTypeCreateInput = KiraTakip.Models.Dtos.ChargeType.CreateInput;
using ToggleChargeTypeStatusInput = KiraTakip.Models.Dtos.ChargeType.ToggleChargeTypeStatusInput;
using DocumentTypeEditInput = KiraTakip.Models.Dtos.DocumentType.EditInput;

namespace KiraTakip.ExcelAktarim.Desis;

public sealed record DesisPackage(string Workbook, string BaseDirectory)
{
    public static DesisPackage Resolve(string input)
    {
        if (File.Exists(input))
        {
            var full = Path.GetFullPath(input);
            return new DesisPackage(full, Path.GetDirectoryName(full)!);
        }

        if (!Directory.Exists(input))
            throw new InvalidOperationException("--in yolu bulunamadı.");

        var directory = Path.GetFullPath(input);
        var files = Find(directory, SearchOption.TopDirectoryOnly);
        if (files.Count == 0) files = Find(directory, SearchOption.AllDirectories);
        if (files.Count != 1)
            throw new InvalidOperationException($"Paket klasöründe tam bir .xlsx dosyası beklenir; bulunan: {files.Count}.");

        return new DesisPackage(files[0], directory);
    }

    private static List<string> Find(string directory, SearchOption option)
        => Directory.GetFiles(directory, "*.xlsx", option)
            .Where(f => !Path.GetFileName(f).StartsWith("~$", StringComparison.Ordinal))
            .ToList();
}

internal sealed class DesisLeaseRejectedException(string reason) : Exception(reason);

internal sealed class DesisLeaseAttempt
{
    public int? LeaseId { get; set; }
    public string? Rejection { get; set; }
    public List<DesisMapping> Mappings { get; } = [];
    public List<DesisUnapprovedPayment> Unapproved { get; } = [];
    public List<DesisUnloadedDocument> Unloaded { get; } = [];
    public List<DesisReportLine> Differences { get; } = [];
    public List<DesisReportLine> Notes { get; } = [];

    public void Reset()
    {
        LeaseId = null;
        Rejection = null;
        Mappings.Clear();
        Unapproved.Clear();
        Unloaded.Clear();
        Differences.Clear();
        Notes.Clear();
    }
}

internal sealed class DesisLineCapacity(int id, decimal remaining)
{
    public int Id { get; } = id;
    public decimal Remaining { get; set; } = remaining;
}

public sealed class DesisImporter
{
    private const string Savepoint = "desis_kayit";

    private readonly IServiceProvider _sp;
    private readonly ApplicationDbContext _ctx;
    private readonly string _actorId;
    private readonly DesisWorkbook _wb;
    private readonly string _baseDirectory;
    private readonly DesisCommandOptions _options;
    private readonly CancellationToken _ct;
    private readonly DesisRunResult _result = new();

    private readonly Dictionary<string, int> _spaceIdByKey = new(StringComparer.Ordinal);
    private readonly Dictionary<int, int> _tenantIdByContract = [];
    private readonly Dictionary<int, int> _leaseIdByContract = [];
    private readonly List<DesisReportLine> _foundationErrors = [];

    private readonly Dictionary<int, DesisPaymentRow> _paymentsById;
    private readonly Dictionary<int, DesisChargeRow> _chargesById;
    private readonly ILookup<int, DesisAllocationRow> _allocationsByContract;
    private readonly ILookup<int, DesisAttachmentRow> _attachmentsByContract;

    private int _documentTypeId;
    private int _rentChargeTypeId;

    private DesisImporter(
        IServiceProvider sp, string actorId, DesisWorkbook workbook, string baseDirectory,
        DesisCommandOptions options, CancellationToken ct)
    {
        _sp = sp;
        _ctx = sp.GetRequiredService<ApplicationDbContext>();
        _actorId = actorId;
        _wb = workbook;
        _baseDirectory = baseDirectory;
        _options = options;
        _ct = ct;

        _paymentsById = workbook.Payments.Where(p => p.RecordId is not null)
            .GroupBy(p => p.RecordId!.Value).ToDictionary(g => g.Key, g => g.First());
        _chargesById = workbook.Charges.Where(c => c.RecordId is not null)
            .GroupBy(c => c.RecordId!.Value).ToDictionary(g => g.Key, g => g.First());
        _allocationsByContract = workbook.Allocations.Where(a => a.ContractId is not null)
            .ToLookup(a => a.ContractId!.Value);
        _attachmentsByContract = workbook.Attachments.Where(a => a.ContractId is not null)
            .ToLookup(a => a.ContractId!.Value);
    }

    public static async Task<int> RunAsync(IServiceProvider root, DesisCommandOptions options, CancellationToken ct = default)
    {
        var package = DesisPackage.Resolve(options.In);

        if (!options.IsRetry)
        {
            using var checkScope = root.CreateScope();
            var checkCtx = checkScope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var error = DesisImportRules.EmptyDatabaseError(
                await checkCtx.Spaces.IgnoreQueryFilters().CountAsync(ct),
                await checkCtx.Tenants.IgnoreQueryFilters().CountAsync(ct),
                await checkCtx.Leases.IgnoreQueryFilters().CountAsync(ct));
            if (error is not null)
            {
                Console.Error.WriteLine(error);
                return 1;
            }
        }

        var workbook = DesisReader.Read(package.Workbook);
        await DesisToolSetup.PrepareAsync(root, ct);

        using var scope = root.CreateScope();
        var actorId = root.GetRequiredService<ToolActor>().Id;
        var importer = new DesisImporter(scope.ServiceProvider, actorId, workbook, package.BaseDirectory, options, ct);
        return await importer.ExecuteAsync();
    }

    private async Task<int> ExecuteAsync()
    {
        _sp.GetRequiredService<IPermissionScopeInitializer>()
            .InitializeUser(_actorId, new UserScopeDto { GlobalAccess = true });

        _rentChargeTypeId = await ReadRentChargeTypeIdAsync();

        var today = _sp.GetRequiredService<IBusinessClock>().Today;
        var catalog = DesisCatalogPlanner.Build(_wb.Places, _wb.CpiRates);
        var spaces = DesisSpacePlanner.Build(_wb.Places);
        var tenants = DesisTenantPlanner.Build(_wb.Tenants);
        var leases = DesisLeasePlanner.Build(
            _wb.Contracts, _wb.Places, spaces, tenants, _wb.RentChanges, _wb.CpiRates, today, _wb.Charges);

        var planned = new List<DesisReportLine>();
        planned.AddRange(catalog.Report);
        planned.AddRange(spaces.Report);
        planned.AddRange(tenants.Report);
        planned.AddRange(leases.Report);
        planned.AddRange(DesisImportRules.OrphanRentChanges(_wb.RentChanges, _wb.Contracts));
        planned.AddRange(DesisImportRules.TenderReport(_wb.Places));

        if (_options.IsRetry)
        {
            if (!LoadPreviousRun()) return 1;
            _documentTypeId = (await FindDocumentTypeAsync(DesisConstants.DocumentTypeName))?.Id
                ?? throw new InvalidOperationException($"Belge türü bulunamadı: {DesisConstants.DocumentTypeName}.");
            var subjects = _options.OnlyContracts!
                .Select(id => $"Sözleşme {id.ToString(CultureInfo.InvariantCulture)}").ToHashSet(StringComparer.Ordinal);
            planned = planned.Where(l => subjects.Contains(l.Subject)).ToList();
        }
        else if (!await BuildFoundationAsync(catalog, spaces, tenants))
        {
            _result.PlannerReport.AddRange(planned);
            _result.PlannerReport.AddRange(_foundationErrors);
            Console.Error.WriteLine("Katalog, alan veya kiracı aktarımı hata verdi; hiçbir şey yazılmadı (ayrıntı: reddedilenler.csv).");
            return FinishReports(3);
        }

        _result.PlannerReport.AddRange(planned);
        PersistMappings();

        try
        {
            if (_options.IsRetry) await SetDocumentTypeRequiredAsync(false);
            await ImportLeasesAsync(leases);
            await ExpireLeasesAsync();
        }
        finally
        {
            try
            {
                await SetDocumentTypeRequiredAsync(true);
            }
            finally
            {
                FinishReports(0);
            }
        }

        return _result.RejectedLeases.Count == 0 ? 0 : 3;
    }

    private bool LoadPreviousRun()
    {
        var path = Path.Combine(_options.Out, DesisReportWriter.MappingFile);
        if (!File.Exists(path))
        {
            Console.Error.WriteLine($"{DesisCommand.OptionOnly} için önceki eşleme dosyası bulunamadı: {DesisReportWriter.MappingFile}.");
            return false;
        }

        var previous = DesisImportRules.ParseMappings(File.ReadAllText(path));
        var context = DesisRetryContext.FromMappings(previous);
        _result.Mappings.AddRange(previous);
        foreach (var (key, id) in context.SpaceIdByKey) _spaceIdByKey[key] = id;
        foreach (var (contract, id) in context.TenantIdByContract) _tenantIdByContract[contract] = id;
        foreach (var (contract, id) in context.LeaseIdByContract) _leaseIdByContract[contract] = id;
        return true;
    }

    private void PersistMappings()
        => DesisReportWriter.WriteMappingFile(_options.Out, _result.Mappings);

    private int FinishReports(int exitCode)
    {
        var reportDirectory = _options.IsRetry
            ? Path.Combine(_options.Out, DesisConstants.RetryFolder)
            : _options.Out;
        DesisReportWriter.Write(reportDirectory, _result);
        if (_options.IsRetry)
        {
            Directory.CreateDirectory(_options.Out);
            File.Copy(
                Path.Combine(reportDirectory, DesisReportWriter.MappingFile),
                Path.Combine(_options.Out, DesisReportWriter.MappingFile),
                overwrite: true);
        }

        Console.WriteLine(DesisReportWriter.Summary(_result));
        Console.WriteLine($"Raporlar: {Path.GetFullPath(reportDirectory)}");
        return exitCode;
    }

    private async Task<int> ReadRentChargeTypeIdAsync()
    {
        var types = await _ctx.ChargeTypes.AsNoTracking().Select(t => new { t.Id, t.Code }).ToListAsync(_ct);
        var rent = types.FirstOrDefault(t => string.Equals(t.Code, BorcTipiConsts.Kira, StringComparison.OrdinalIgnoreCase));
        return rent?.Id ?? throw new InvalidOperationException("Kira borç tipi bulunamadı.");
    }

    // ---- Katalog, alan, kiracı (tek işlem, Y3) ----

    private async Task<bool> BuildFoundationAsync(DesisCatalogPlan catalog, DesisSpacePlan spaces, DesisTenantPlan tenants)
    {
        var strategy = _ctx.Database.CreateExecutionStrategy();
        var committed = false;

        await strategy.ExecuteAsync(async () =>
        {
            _ctx.ChangeTracker.Clear();
            _foundationErrors.Clear();
            _spaceIdByKey.Clear();
            _tenantIdByContract.Clear();
            var mappings = new List<DesisMapping>();

            await using var transaction = await _ctx.Database.BeginTransactionAsync(_ct);
            try
            {
                await BuildFoundationCoreAsync(transaction, catalog, spaces, tenants, mappings);
                committed = _foundationErrors.Count == 0;
                if (committed)
                {
                    await transaction.CommitAsync(_ct);
                    _result.Mappings.AddRange(mappings);
                }
                else
                {
                    await transaction.RollbackAsync(_ct);
                }
            }
            catch
            {
                await RollbackQuietlyAsync(transaction);
                throw;
            }
        });

        return committed;
    }

    private async Task BuildFoundationCoreAsync(
        IDbContextTransaction transaction, DesisCatalogPlan catalog, DesisSpacePlan spaces, DesisTenantPlan tenants,
        List<DesisMapping> mappings)
    {
        var vatExists = await _ctx.ReferenceRates.IgnoreQueryFilters().AsNoTracking()
            .AnyAsync(r => r.RateType == ReferenceRateType.Kdv && r.Value == catalog.RequiredVatRatePercent && !r.IsDeleted, _ct);
        if (!vatExists)
            throw new InvalidOperationException($"Oranlar'da KDV %{catalog.RequiredVatRatePercent.ToString(CultureInfo.InvariantCulture)} kaydı yok.");

        var categoryId = await EnsureCategoryAsync(
            CategoryType.Tenant, catalog.TenantCategoryCode, catalog.TenantCategoryName,
            order => _sp.GetRequiredService<ITenantCategoryService>().CreateAsync(new CreateTenantCategoryInput(catalog.TenantCategoryName, order, true)));
        var sectorId = await EnsureCategoryAsync(
            CategoryType.Sector, catalog.SectorCode, catalog.SectorName,
            order => _sp.GetRequiredService<ISectorService>().CreateAsync(new CreateSectorInput(catalog.SectorName, order, true)));

        var typeIds = await EnsureSpaceTypesAsync(catalog);
        var attributeIds = await EnsureAttributesAsync(catalog);
        _documentTypeId = await EnsureDocumentTypeAsync(catalog.DocumentType);
        await EnsureCpiRatesAsync(catalog);

        await CreateSpacesAsync(transaction, spaces, typeIds, attributeIds, mappings);
        await CreateTenantsAsync(transaction, tenants, categoryId, sectorId, mappings);
    }

    private async Task<int> EnsureCategoryAsync(CategoryType type, string code, string name, Func<int, Task> create)
    {
        async Task<List<(int Id, string Code, string Name, int Order, bool Usable)>> LoadAsync()
            => (await _ctx.Kategoriler.IgnoreQueryFilters().AsNoTracking().Where(c => c.Type == type)
                .Select(c => new { c.Id, c.Code, c.Name, c.Order, Usable = c.IsActive && !c.IsDeleted })
                .ToListAsync(_ct))
                .Select(c => (c.Id, c.Code, c.Name, c.Order, c.Usable)).ToList();

        bool Matches((int Id, string Code, string Name, int Order, bool Usable) c)
            => ImportRules.TextComparer.Equals(c.Code, code) || ImportRules.TextComparer.Equals(c.Name, name);

        var existing = await LoadAsync();
        var found = existing.Where(Matches).ToList();
        if (found.Count == 0)
        {
            await create(existing.Count == 0 ? 1 : existing.Max(c => c.Order) + 1);
            _ctx.ChangeTracker.Clear();
            found = (await LoadAsync()).Where(Matches).ToList();
        }

        if (found.Count == 0) throw new InvalidOperationException($"Kategori oluşturulamadı: {code}.");
        if (!found[0].Usable) throw new InvalidOperationException($"Kategori '{code}' silinmiş veya pasif.");
        return found[0].Id;
    }

    private async Task<Dictionary<string, int>> EnsureSpaceTypesAsync(DesisCatalogPlan catalog)
    {
        var service = _sp.GetRequiredService<ISpaceTypeService>();
        var existing = await _ctx.SpaceTypes.IgnoreQueryFilters().AsNoTracking()
            .Select(t => new { t.Id, t.Code, t.Name, t.SortOrder, t.IsActive, t.IsDeleted }).ToListAsync(_ct);
        var nextOrder = existing.Count == 0 ? 1 : existing.Max(t => t.SortOrder) + 1;
        var ids = new Dictionary<string, int>(ImportRules.TextComparer);

        foreach (var def in catalog.SpaceTypes)
        {
            var found = existing.FirstOrDefault(t =>
                ImportRules.TextComparer.Equals(t.Code, def.Code) || ImportRules.TextComparer.Equals(t.Name, def.Name));
            if (found is null)
            {
                ids[def.Name] = await service.CreateAsync(new SpaceTypeInput(def.Code, def.Name, nextOrder++, def.DefaultUsage, null));
            }
            else if (found.IsDeleted || !found.IsActive)
            {
                throw new InvalidOperationException($"Alan türü '{def.Code}' silinmiş veya pasif.");
            }
            else
            {
                ids[def.Name] = found.Id;
            }
        }

        return ids;
    }

    private async Task<Dictionary<string, int>> EnsureAttributesAsync(DesisCatalogPlan catalog)
    {
        var service = _sp.GetRequiredService<ISpaceAttributeService>();
        var existing = await _ctx.SpaceAttributeDefinitions.IgnoreQueryFilters().AsNoTracking()
            .Select(a => new { a.Id, a.Code, a.IsActive, a.IsDeleted }).ToListAsync(_ct);
        var ids = new Dictionary<string, int>(StringComparer.Ordinal);

        foreach (var def in catalog.Attributes)
        {
            var found = existing.FirstOrDefault(a => ImportRules.TextComparer.Equals(a.Code, def.Code));
            if (found is null)
            {
                ids[def.Code] = await service.CreateAsync(new SpaceAttributeInput(def.Code, def.Name, def.DataType, null));
            }
            else if (found.IsDeleted || !found.IsActive)
            {
                throw new InvalidOperationException($"Özellik tanımı '{def.Code}' silinmiş veya pasif.");
            }
            else
            {
                ids[def.Code] = found.Id;
            }
        }

        return ids;
    }

    private async Task<int> EnsureDocumentTypeAsync(DesisDocumentTypeDef def)
    {
        var found = await FindDocumentTypeAsync(def.Name);
        if (found is null)
        {
            var max = await _ctx.DocumentTypes.IgnoreQueryFilters().AsNoTracking().Select(t => (int?)t.SortOrder).MaxAsync(_ct) ?? 0;
            await _sp.GetRequiredService<IDocumentTypeService>().CreateAsync(new DocumentTypeCreateInput(
                def.Name, null, DocumentOwnerType.Lease, DocumentTenantScope.Hepsi, def.Required,
                def.Extension, def.MaxBytes / (1024 * 1024), max + 1, true));
            _ctx.ChangeTracker.Clear();
            found = await FindDocumentTypeAsync(def.Name);
        }

        return found?.Id ?? throw new InvalidOperationException($"Belge türü oluşturulamadı: {def.Name}.");
    }

    private async Task<DesisDocumentTypeRow?> FindDocumentTypeAsync(string name)
    {
        var rows = await _ctx.DocumentTypes.IgnoreQueryFilters().AsNoTracking()
            .Where(t => !t.IsDeleted)
            .Select(t => new DesisDocumentTypeRow(
                t.Id, t.Name, t.Description, t.TargetEntity, t.ApplicableTenantType, t.Required, t.AllowedExtensions,
                t.MaxSizeMb, t.SortOrder, t.IsActive))
            .ToListAsync(_ct);
        return rows.FirstOrDefault(t => ImportRules.TextComparer.Equals(t.Name, name));
    }

    private sealed record DesisDocumentTypeRow(
        int Id, string Name, string? Description, DocumentOwnerType Target, DocumentTenantScope Scope, bool Required,
        string Extensions, int MaxSizeMb, int SortOrder, bool IsActive);

    private async Task SetDocumentTypeRequiredAsync(bool required)
    {
        var name = DesisConstants.DocumentTypeName;
        var current = await FindDocumentTypeAsync(name)
            ?? throw new InvalidOperationException($"Belge türü bulunamadı: {name}.");
        if (current.Required == required) return;

        await _sp.GetRequiredService<IDocumentTypeService>().UpdateAsync(new DocumentTypeEditInput(
            current.Id, current.Name, current.Description, current.Target, current.Scope, required,
            current.Extensions, current.MaxSizeMb, current.SortOrder, current.IsActive));
        _ctx.ChangeTracker.Clear();
    }

    private async Task EnsureCpiRatesAsync(DesisCatalogPlan catalog)
    {
        var service = _sp.GetRequiredService<IReferenceRateService>();
        var existing = (await _ctx.ReferenceRates.IgnoreQueryFilters().AsNoTracking()
                .Where(r => r.RateType == ReferenceRateType.TufeOrtalama12 && !r.IsDeleted)
                .Select(r => new { r.Year, r.Month }).ToListAsync(_ct))
            .Select(r => (r.Year, r.Month)).ToHashSet();

        foreach (var rate in catalog.CpiRates)
        {
            if (!rate.IsActive || existing.Contains((rate.Year, rate.Month))) continue;
            await service.SaveAsync(new SaveReferenceRateInput(
                null, ReferenceRateType.TufeOrtalama12, rate.Year, rate.Month, rate.Percent));
        }
    }

    private async Task CreateSpacesAsync(
        IDbContextTransaction transaction, DesisSpacePlan plan, Dictionary<string, int> typeIds,
        Dictionary<string, int> attributeIds, List<DesisMapping> mappings)
    {
        var spaceService = _sp.GetRequiredService<ISpaceService>();
        var attributeService = _sp.GetRequiredService<ISpaceAttributeService>();
        var sortOrder = 1;

        foreach (var node in plan.Spaces)
        {
            var subject = $"Alan {node.Key}";
            int? parentId = null;
            if (node.ParentKey is not null)
            {
                if (!_spaceIdByKey.TryGetValue(node.ParentKey, out var pid))
                {
                    _foundationErrors.Add(new(DesisReportCategory.Rejected, subject, "Üst alan oluşturulamadı; alt alan atlandı."));
                    continue;
                }

                parentId = pid;
            }

            if (!typeIds.TryGetValue(node.TypeName, out var typeId))
            {
                _foundationErrors.Add(new(DesisReportCategory.Rejected, subject, $"Alan türü bulunamadı: {node.TypeName}."));
                continue;
            }

            var address = node.City is null
                ? null
                : new SpaceAddressInput(node.City, DesisConstants.MissingMarker, DesisConstants.MissingMarker, DesisConstants.MissingMarker);
            var input = new CreateSpaceInput(
                parentId, typeId, node.Code, node.Name, sortOrder++, null, node.Area, node.Usage, address);

            var (ok, created) = await GuardedAsync(transaction, subject, () => spaceService.CreateAsync(input));
            if (!ok) continue;

            var spaceId = created!.Id;
            if (node.Attributes.Count > 0)
            {
                var values = new List<SpaceAttributeValueInput>();
                foreach (var (code, value) in node.Attributes)
                {
                    if (attributeIds.TryGetValue(code, out var attributeId))
                        values.Add(new SpaceAttributeValueInput(attributeId, value));
                    else
                        _foundationErrors.Add(new(DesisReportCategory.Rejected, subject, $"Özellik tanımı bulunamadı: {code}."));
                }

                var (valuesOk, _) = await GuardedAsync(transaction, subject, async () =>
                {
                    await attributeService.SaveValuesAsync(new SaveSpaceAttributeValuesInput(spaceId, values));
                    return true;
                });
                if (!valuesOk) continue;
            }

            _spaceIdByKey[node.Key] = spaceId;
            mappings.Add(new DesisMapping(DesisMappingKind.Space, node.Key, spaceId.ToString(CultureInfo.InvariantCulture)));
        }
    }

    private async Task CreateTenantsAsync(
        IDbContextTransaction transaction, DesisTenantPlan plan, int categoryId, int sectorId, List<DesisMapping> mappings)
    {
        var service = _sp.GetRequiredService<ITenantService>();
        var index = 0;

        foreach (var planned in plan.Tenants)
        {
            index++;
            var subject = $"Kiracı (sözleşme {string.Join(",", planned.ContractIds)})";
            var (ok, created) = await GuardedAsync(transaction, subject, async () =>
            {
                var tenantNo = await service.GenerateTenantNoAsync();
                var resolved = DesisTenantPlanner.ResolveInput(planned, tenantNo);
                return await service.SaveAsync(new SaveTenantInput(
                    null, tenantNo, resolved.Name, null, resolved.TaxNo, resolved.TaxOffice, null, resolved.Phone,
                    resolved.Email, resolved.Address, categoryId, sectorId, [],
                    Type: resolved.Kind == DesisTenantKind.Gercek ? TenantType.Gercek : TenantType.Tuzel));
            });
            if (!ok) continue;

            var tenantId = created!.TenantId;
            var idText = tenantId.ToString(CultureInfo.InvariantCulture);
            if (planned.ContractIds.Count == 0)
                mappings.Add(new DesisMapping(DesisMappingKind.Tenant, $"K{index.ToString(CultureInfo.InvariantCulture)}", idText));
            foreach (var contractId in planned.ContractIds)
            {
                _tenantIdByContract[contractId] = tenantId;
                mappings.Add(new DesisMapping(DesisMappingKind.Tenant, contractId.ToString(CultureInfo.InvariantCulture), idText));
            }
        }
    }

    private async Task<(bool Ok, T? Value)> GuardedAsync<T>(IDbContextTransaction transaction, string subject, Func<Task<T>> operation)
    {
        await transaction.CreateSavepointAsync(Savepoint, _ct);
        try
        {
            return (true, await operation());
        }
        catch (BusinessException ex)
        {
            await transaction.RollbackToSavepointAsync(Savepoint, _ct);
            _ctx.ChangeTracker.Clear();
            _foundationErrors.Add(new(DesisReportCategory.Rejected, subject, Describe(ex)));
            return (false, default);
        }
    }

    // ---- Sözleşmeler (her biri kendi işleminde, Y3) ----

    private async Task ImportLeasesAsync(DesisLeasePlan plan)
    {
        var only = _options.OnlyContracts;
        var attempted = new HashSet<int>();
        var toRun = plan.Leases.AsEnumerable();

        if (only is not null)
        {
            toRun = plan.Leases.Where(l => only.Contains(l.ContractId));
            foreach (var id in only)
            {
                if (_leaseIdByContract.ContainsKey(id))
                {
                    _result.PlannerReport.Add(new(DesisReportCategory.Info, ContractSubject(id), "Sözleşme zaten aktarılmış; yeniden denenmedi."));
                }
                else if (plan.Leases.All(l => l.ContractId != id))
                {
                    var reason = plan.Excluded.FirstOrDefault(e => e.ContractId == id)?.Reason ?? "Sözleşme aktarım planında yok.";
                    _result.RejectedLeases.Add(new DesisRejectedLease(id, reason));
                }
            }

            toRun = toRun.Where(l => !_leaseIdByContract.ContainsKey(l.ContractId));
        }

        foreach (var lease in toRun.OrderBy(l => l.ContractId))
        {
            attempted.Add(lease.ContractId);
            var attempt = await TryLeaseAsync(lease);
            _result.Differences.AddRange(attempt.Differences);

            if (attempt.Rejection is { } rejection)
            {
                _result.RejectedLeases.Add(new DesisRejectedLease(lease.ContractId, rejection));
                foreach (var row in _attachmentsByContract[lease.ContractId].Where(DesisImportRules.IsContractLevel))
                    _result.UnloadedDocuments.Add(new DesisUnloadedDocument(
                        lease.ContractId, row.FileName, "Sözleşme reddedildi (G9); belge yüklenmedi (B6)."));
                continue;
            }

            _leaseIdByContract[lease.ContractId] = attempt.LeaseId!.Value;
            _result.Mappings.AddRange(attempt.Mappings);
            PersistMappings();
            _result.UnapprovedPayments.AddRange(attempt.Unapproved);
            _result.UnloadedDocuments.AddRange(attempt.Unloaded);
            _result.PlannerReport.AddRange(attempt.Notes);
        }

        var excluded = plan.Excluded.Select(e => e.ContractId).ToHashSet();
        foreach (var row in _wb.Attachments)
        {
            if (only is not null && (row.ContractId is not { } scoped || !only.Contains(scoped))) continue;
            if (row.ContractId is { } contractId && attempted.Contains(contractId) && DesisImportRules.IsContractLevel(row)) continue;

            _result.UnloadedDocuments.Add(new DesisUnloadedDocument(
                row.ContractId ?? 0, row.FileName,
                DesisImportRules.UnattemptedAttachmentReason(row, row.ContractId is { } c && excluded.Contains(c))));
        }
    }

    private async Task<DesisLeaseAttempt> TryLeaseAsync(DesisPlannedLease lease)
    {
        var attempt = new DesisLeaseAttempt();
        var strategy = _ctx.Database.CreateExecutionStrategy();

        try
        {
            await strategy.ExecuteAsync(async () =>
            {
                attempt.Reset();
                _ctx.ChangeTracker.Clear();
                await using var transaction = await _ctx.Database.BeginTransactionAsync(_ct);
                try
                {
                    await RunLeaseAsync(lease, attempt);
                    await transaction.CommitAsync(_ct);
                }
                catch
                {
                    await RollbackQuietlyAsync(transaction);
                    throw;
                }
            });
        }
        catch (DesisLeaseRejectedException ex)
        {
            attempt.Rejection = ex.Message;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            attempt.Rejection = ex is BusinessException business ? Describe(business) : $"{ex.GetType().Name}: {ex.Message}";
        }

        _ctx.ChangeTracker.Clear();
        return attempt;
    }

    private async Task RunLeaseAsync(DesisPlannedLease lease, DesisLeaseAttempt attempt)
    {
        var contractId = lease.ContractId;
        var spaceIds = lease.SpaceKeys
            .Select(k => _spaceIdByKey.TryGetValue(k, out var id) ? id : throw new DesisLeaseRejectedException("Alan eşlemesi bulunamadı."))
            .ToList();
        if (!_tenantIdByContract.TryGetValue(contractId, out var tenantId))
            throw new DesisLeaseRejectedException("Kiracı eşlemesi bulunamadı.");

        var equalRents = lease.BasePointRents.Distinct().Count() == 1;
        var overrides = new List<LeaseRateOverrideInput>();
        if (equalRents)
            overrides.Add(new LeaseRateOverrideInput(
                _rentChargeTypeId, lease.BasePointRents[0], CalculationMethod.Fixed, lease.VatRatePercent));

        var documents = LoadDocuments(lease, attempt);
        var leaseService = _sp.GetRequiredService<ILeaseService>();
        var leaseId = await leaseService.CreateDraftAsync(new CreateLeaseDraftInput(
            spaceIds, tenantId, lease.StartDate, lease.EndDate, lease.PaymentGraceDays, lease.Description,
            overrides, IsRentFree: false, ShownPreAllocationIds: null, ConfirmPreAllocationRemoval: false,
            Documents: documents.Take(1).ToList(), BilledAreas: null, BillingPeriod: lease.BillingPeriod,
            IsTufeIncreaseEnabled: lease.IsTufeIncreaseEnabled, PerformanceBondAmount: lease.PerformanceBondAmount));

        // Taslak oluşturma her belge türüne tek dosya kabul eder; aynı türdeki diğer dosyalar panelin yolu ile eklenir.
        var documentService = _sp.GetRequiredService<IDocumentService>();
        foreach (var extra in documents.Skip(1))
            await documentService.UploadLeaseDraftDocumentAsync(new UploadDocumentInput(
                DocumentOwnerType.Lease, leaseId, extra.DocumentTypeId, extra.FileName, extra.MimeType, extra.Content,
                InvalidateOld: false));

        var preview = await leaseService.GetApprovalPreviewAsync(new GetLeaseApprovalPreviewInput(leaseId));
        var decisions = new List<LeaseRateFreezeDecision>(DesisApprovalDefaults.CreateDepositDecisions(preview.Plan));
        if (!equalRents)
            decisions.AddRange(PointRentDecisions(lease, preview.Plan, spaceIds));

        var rowVersion = await _ctx.Leases.AsNoTracking().Where(l => l.Id == leaseId)
            .Select(l => l.RowVersion).SingleAsync(_ct);
        await leaseService.ApproveAsync(new ApproveLeaseInput(leaseId, null, rowVersion, decisions));

        await ApplyTufeStepsAsync(lease, leaseId);

        if (lease.Special is { } special)
        {
            // DESİS'te borç/ödeme yok: karşılaştırma tüm dönemleri "DESİS'te yok" diye reddederdi; atlanır (Onur, 2026-12-21).
            if (special.Commission is { } commission)
                await CreateCommissionChargeAsync(lease, commission, leaseId, tenantId, spaceIds);
            attempt.Notes.Add(new(DesisReportCategory.Info, ContractSubject(contractId),
                "Özel düzen: DESİS'te borç/ödeme yok; tüm dönemler için borç oluşturuldu, karşılaştırma ve ödeme aktarımı atlandı."));
        }
        else
        {
            var chargeIdByStart = await CompareChargesAsync(lease, leaseId, attempt);
            await CreatePaymentsAsync(lease, chargeIdByStart, attempt);
        }

        attempt.LeaseId = leaseId;
        attempt.Mappings.Add(new DesisMapping(
            DesisMappingKind.Lease, contractId.ToString(CultureInfo.InvariantCulture), leaseId.ToString(CultureInfo.InvariantCulture)));
    }

    private async Task CreateCommissionChargeAsync(
        DesisPlannedLease lease, DesisCommissionCharge commission, int leaseId, int tenantId, IReadOnlyList<int> spaceIds)
    {
        if (spaceIds.Count != 1)
            throw new DesisLeaseRejectedException("Komisyon bedeli tek alanlı sözleşme için tanımlı; alan sayısı farklı.");

        var chargeTypeId = await EnsureCommissionChargeTypeAsync();
        var period = $"{Fmt(commission.From)} – {Fmt(commission.To)}";
        await _sp.GetRequiredService<IManualChargeService>().CreateAsync(new CreateManualChargeInput(
            tenantId, leaseId, spaceIds[0], chargeTypeId,
            $"Takdir Komisyonu kullanım bedeli ({period})",
            commission.Amount, IsVatApplied: true, lease.VatRatePercent, commission.DueDate,
            $"DESİS aktarımı: DESİS kaydına göre {period} arası ({commission.Days} gün) için Takdir Komisyonunca tespit edilen kullanım bedelidir; kira borçlarından ayrıdır."));
    }

    private async Task<int> EnsureCommissionChargeTypeAsync()
    {
        var existing = await _ctx.ChargeTypes.AsNoTracking()
            .Where(t => t.Name == DesisConstants.CommissionChargeTypeName)
            .Select(t => new { t.Id, t.IsActive, t.Behavior })
            .FirstOrDefaultAsync(_ct);
        if (existing is not null && existing.Behavior != ChargeTypeBehavior.UserManual)
            throw new DesisLeaseRejectedException($"'{DesisConstants.CommissionChargeTypeName}' borç tipi manuel değil.");

        var service = _sp.GetRequiredService<IChargeTypeService>();
        var id = existing?.Id ?? await service.CreateAsync(new ChargeTypeCreateInput(
            DesisConstants.CommissionChargeTypeName, ChargeTypeBehavior.UserManual, await service.GetNextSortOrderAsync()));
        if (existing is not { IsActive: true })
            await service.ToggleStatusAsync(new ToggleChargeTypeStatusInput(id));
        return id;
    }

    private IEnumerable<LeaseRateFreezeDecision> PointRentDecisions(
        DesisPlannedLease lease, LeaseRateFreezePlan plan, IReadOnlyList<int> spaceIds)
    {
        foreach (var line in plan.MissingLines.Where(l => l.ChargeTypeId == _rentChargeTypeId))
        {
            var index = spaceIds.ToList().IndexOf(line.SpaceId);
            if (index < 0)
                throw new DesisLeaseRejectedException("Onay planındaki alan, sözleşme noktalarıyla eşleşmedi.");

            yield return new LeaseRateFreezeDecision(
                line.LeaseAreaId, line.ChargeTypeId, false, CalculationMethod.Fixed,
                lease.BasePointRents[index], lease.VatRatePercent);
        }
    }

    private async Task ApplyTufeStepsAsync(DesisPlannedLease lease, int leaseId)
    {
        var service = _sp.GetRequiredService<ILeaseTufeIncreaseService>();
        foreach (var step in lease.TufeSteps.OrderBy(s => s.Anniversary))
        {
            var preview = await service.GetPreviewAsync(new GetLeaseTufeIncreaseInput(leaseId))
                ?? throw new DesisLeaseRejectedException($"{Fmt(step.Anniversary)} TÜFE artışı sistemde beklemiyor.");
            if (preview.AnniversaryDate.Date != step.Anniversary.Date)
                throw new DesisLeaseRejectedException(
                    $"Sistemde bekleyen TÜFE yıldönümü {Fmt(preview.AnniversaryDate)}; DESİS adımı {Fmt(step.Anniversary)} (aradaki yıl için artış girilmemiş).");

            await service.ApplyAsync(new ApplyLeaseTufeIncreaseInput(leaseId, step.Anniversary, preview.ProtectedSignature));
        }
    }

    private async Task<Dictionary<DateTime, int>> CompareChargesAsync(DesisPlannedLease lease, int leaseId, DesisLeaseAttempt attempt)
    {
        var header = await _ctx.Leases.AsNoTracking().Where(l => l.Id == leaseId)
            .Select(l => new { l.StartDate, l.EndDate, l.BillingPeriod }).SingleAsync(_ct);
        var charges = await _ctx.Charges.AsNoTracking()
            .Where(c => c.LeaseId == leaseId && c.SourceType == ChargeSourceType.Lease
                && !c.IsReplacedByRegeneration && c.Status != ChargeStatus.Cancelled)
            .Select(c => new { c.Id, c.PeriodStart, c.PeriodEnd, c.ExpectedAmount, c.KdvAmount, c.TotalAmount })
            .ToListAsync(_ct);

        var snapshots = charges.Select(c => new SystemChargeSnapshot(
            c.PeriodStart, c.PeriodEnd, c.ExpectedAmount, c.KdvAmount, c.TotalAmount,
            ChargeProrationPolicy.CalculatePeriodMultiplier(c.PeriodStart, header.StartDate, header.EndDate, BillingSchedule.From(header.BillingPeriod, _sp.GetRequiredService<IOperationalPolicyProvider>().Current.AnchoredMonthlyPeriods)) < 1m))
            .ToList();

        var desisCharges = _wb.Charges.Where(c => c.ContractId == lease.ContractId).ToList();
        var comparison = DesisComparator.Compare(lease.ContractId, desisCharges, snapshots, lease.SpaceKeys.Count);
        attempt.Differences.AddRange(comparison.Report);

        if (comparison.IsBlocking)
        {
            var notes = comparison.Differences.Where(d => d.Kind == DesisDifferenceKind.Blocking).Take(3)
                .Select(d => $"{Fmt(d.PeriodStart)}: {d.Note}");
            throw new DesisLeaseRejectedException("Engelleyici tahakkuk farkı (G9): " + string.Join(" | ", notes));
        }

        var map = new Dictionary<DateTime, int>();
        foreach (var c in charges) map[c.PeriodStart.Date] = c.Id;
        return map;
    }

    private async Task CreatePaymentsAsync(DesisPlannedLease lease, Dictionary<DateTime, int> chargeIdByStart, DesisLeaseAttempt attempt)
    {
        var contractId = lease.ContractId;
        var subject = ContractSubject(contractId);
        var payments = _sp.GetRequiredService<IPaymentService>();
        var capacities = new Dictionary<int, List<DesisLineCapacity>>();

        void Skip(string message) => attempt.Differences.Add(new(DesisReportCategory.Difference, subject, message));

        var groups = new List<(int PaymentId, DesisPaymentRow Row, List<DesisAllocationRow> Allocations)>();
        foreach (var group in _allocationsByContract[contractId].GroupBy(a => a.PaymentId))
        {
            if (group.Key is not { } paymentId || !_paymentsById.TryGetValue(paymentId, out var row))
            {
                Skip($"Ödeme dağılımı satırı {string.Join(",", group.Select(a => a.RowNumber))}: tahsilat bulunamadı; aktarılmadı.");
                continue;
            }

            groups.Add((paymentId, row, group.ToList()));
        }

        foreach (var (paymentId, row, allocations) in groups.OrderBy(g => g.Row.PaymentDate ?? DateTime.MaxValue).ThenBy(g => g.PaymentId))
        {
            if (row.PaymentDate is not { } paymentDate)
            {
                Skip($"Tahsilat satırı {row.RowNumber}: ödeme tarihi okunamadı; aktarılmadı.");
                continue;
            }

            var chargeCount = allocations.Select(a => a.ChargeId).Distinct().Count();
            var channel = DesisImportRules.ChannelOf(row.Method);

            foreach (var allocation in allocations.OrderBy(a => a.ChargeId))
            {
                var label = $"{paymentId.ToString(CultureInfo.InvariantCulture)}/{allocation.ChargeId?.ToString(CultureInfo.InvariantCulture)}";
                if (allocation.ChargeId is not { } desisChargeId || !_chargesById.TryGetValue(desisChargeId, out var desisCharge))
                {
                    Skip($"Tahsilat parçası {label}: borç bulunamadı; aktarılmadı.");
                    continue;
                }

                if (!ImportRules.TextComparer.Equals(desisCharge.ChargeType, DesisConstants.ChargeTypeRent))
                {
                    Skip($"Tahsilat parçası {label}: Kira dışı borca dağılıyor (G6); aktarılmadı.");
                    continue;
                }

                if (allocation.Amount is not { } amount || amount <= 0m)
                {
                    Skip($"Tahsilat parçası {label}: tutar okunamadı; aktarılmadı.");
                    continue;
                }

                if (desisCharge.PeriodStart is not { } periodStart || !chargeIdByStart.TryGetValue(periodStart.Date, out var systemChargeId))
                {
                    Skip($"Tahsilat parçası {label}: sistemde karşılık gelen tahakkuk yok; aktarılmadı.");
                    continue;
                }

                var disposition = DesisImportRules.PaymentDisposition(row.Status, desisCharge.Status);
                if (disposition == DesisPaymentDisposition.Skip)
                {
                    Skip($"Tahsilat parçası {label}: durum tanınmıyor ('{row.Status}'); aktarılmadı.");
                    continue;
                }

                var unapproved = disposition == DesisPaymentDisposition.LeaveUnapproved;
                var description = DesisImportRules.PaymentDescription(unapproved, chargeCount);
                var items = await CapacityAsync(capacities, systemChargeId);
                var (parts, leftover) = DesisImportRules.SplitAcrossLineItems(amount, items.Select(i => (i.Id, i.Remaining)).ToList());

                var partIndex = 0;
                foreach (var part in parts)
                {
                    var systemPaymentId = await payments.CreateAsync(new CreatePaymentInput(
                        systemChargeId, paymentDate, part.Amount, channel, PaymentSourceType.Manual, description,
                        _actorId, part.LineItemId));
                    items.First(i => i.Id == part.LineItemId).Remaining -= part.Amount;

                    var desisRef = partIndex == 0 ? label : $"{label}#{(partIndex + 1).ToString(CultureInfo.InvariantCulture)}";
                    partIndex++;
                    if (unapproved)
                        attempt.Unapproved.Add(new DesisUnapprovedPayment(contractId, desisRef, part.Amount, DesisConstants.PaymentUnapprovedReason));
                    else
                        await payments.ApproveAsync(new ApprovePaymentInput(systemPaymentId, _actorId));

                    attempt.Mappings.Add(new DesisMapping(
                        DesisMappingKind.Payment, desisRef, systemPaymentId.ToString(CultureInfo.InvariantCulture)));
                }

                if (leftover > 0m)
                    attempt.Differences.Add(new(
                        DesisReportCategory.Difference, subject,
                        $"Tahsilat parçası {label}: {leftover.ToString("0.00", CultureInfo.InvariantCulture)} TL sistem borcunu aşıyor (G3); aktarılmadı."));
            }
        }
    }

    private async Task<List<DesisLineCapacity>> CapacityAsync(Dictionary<int, List<DesisLineCapacity>> cache, int chargeId)
    {
        if (cache.TryGetValue(chargeId, out var cached)) return cached;

        var items = await _ctx.ChargeLineItems.AsNoTracking().Where(i => i.ChargeId == chargeId).OrderBy(i => i.Id)
            .Select(i => new { i.Id, Remaining = i.TotalAmount - i.PaidAmount }).ToListAsync(_ct);
        var list = items.Select(i => new DesisLineCapacity(i.Id, i.Remaining)).ToList();
        cache[chargeId] = list;
        return list;
    }

    private List<LeaseDraftDocumentUploadInput> LoadDocuments(DesisPlannedLease lease, DesisLeaseAttempt attempt)
    {
        var documents = new List<LeaseDraftDocumentUploadInput>();
        var subject = ContractSubject(lease.ContractId);

        foreach (var row in _attachmentsByContract[lease.ContractId])
        {
            if (!DesisImportRules.IsContractLevel(row))
            {
                attempt.Unloaded.Add(new(lease.ContractId, row.FileName, DesisImportRules.UnattemptedAttachmentReason(row, false)));
                continue;
            }

            var name = DesisImportRules.ResolveDocumentName(row.FileName, lease.ContractId);
            if (!name.IsPdf)
            {
                attempt.Unloaded.Add(new(lease.ContractId, row.FileName, "Uzantı pdf değil; yüklenmedi."));
                continue;
            }

            if (row.Size is { } declared && DesisImportRules.ExceedsDocumentLimit(declared))
            {
                attempt.Unloaded.Add(new(lease.ContractId, row.FileName, "Dosya 5 MB üstü; yüklenmedi (B4)."));
                continue;
            }

            var path = ResolveFilePath(row.ZipPath);
            if (path is null || !File.Exists(path))
            {
                attempt.Unloaded.Add(new(lease.ContractId, row.FileName, "Dosya pakette bulunamadı."));
                continue;
            }

            if (DesisImportRules.ExceedsDocumentLimit(new FileInfo(path).Length))
            {
                attempt.Unloaded.Add(new(lease.ContractId, row.FileName, "Dosya 5 MB üstü; yüklenmedi (B4)."));
                continue;
            }

            var bytes = File.ReadAllBytes(path);
            if (row.Sha256.Length > 0
                && !string.Equals(Convert.ToHexString(SHA256.HashData(bytes)), row.Sha256.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                attempt.Unloaded.Add(new(lease.ContractId, row.FileName, "SHA-256 değeri tutmuyor; yüklenmedi."));
                continue;
            }

            documents.Add(new LeaseDraftDocumentUploadInput(_documentTypeId, name.Name, DesisConstants.DocumentMimeType, bytes));
            foreach (var note in name.Notes)
                attempt.Notes.Add(new(DesisReportCategory.Truncated, subject, $"Belge adı: {note}", DesisReportTopic.Truncated));
        }

        return documents;
    }

    private string? ResolveFilePath(string zipPath)
    {
        if (string.IsNullOrWhiteSpace(zipPath)) return null;

        return DesisImportRules.ResolvePackagePath(_baseDirectory, zipPath);
    }

    // ---- Sona erdirme (S12, Y8) ----

    private async Task ExpireLeasesAsync()
    {
        var service = _sp.GetRequiredService<ILeaseExpirationService>();
        var contractByLease = _leaseIdByContract.ToDictionary(kv => kv.Value, kv => kv.Key);
        var handled = new HashSet<int>();

        while (true)
        {
            var candidates = await service.FindCandidatesAsync(
                new FindLeaseExpirationCandidatesInput(handled.Count + DesisConstants.ExpireBatchSize));
            var pending = candidates.Where(id => !handled.Contains(id)).ToList();
            if (pending.Count == 0) break;

            foreach (var leaseId in pending)
            {
                handled.Add(leaseId);
                try
                {
                    var expired = await service.ExpireAsync(new ExpireLeaseInput(leaseId));
                    if (expired && contractByLease.TryGetValue(leaseId, out var contractId))
                        _result.EndedLeases.Add(new DesisEndedLease(contractId, DesisConstants.ExpiredReason));
                    else if (!expired)
                        _result.PlannerReport.Add(new(
                            DesisReportCategory.Rejected,
                            contractByLease.TryGetValue(leaseId, out var notEnded) ? ContractSubject(notEnded) : "Sözleşme (eşlenmemiş)",
                            "Ended yapılamadı (S12): servis false döndü."));
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    _ctx.ChangeTracker.Clear();
                    var contract = contractByLease.TryGetValue(leaseId, out var c) ? ContractSubject(c) : "Sözleşme (eşlenmemiş)";
                    var reason = ex is BusinessException business ? Describe(business) : $"{ex.GetType().Name}: {ex.Message}";
                    _result.PlannerReport.Add(new(DesisReportCategory.Rejected, contract, $"Ended yapılamadı (S12): {reason}"));
                }
            }
        }
    }

    // ---- Yardımcılar ----

    private static string ContractSubject(int contractId) => $"Sözleşme {contractId.ToString(CultureInfo.InvariantCulture)}";

    private static string Fmt(DateTime date) => date.ToString(DesisConstants.SignDateFormat, CultureInfo.InvariantCulture);

    private static async Task RollbackQuietlyAsync(IDbContextTransaction transaction)
    {
        try
        {
            await transaction.RollbackAsync(CancellationToken.None);
        }
        catch (Exception rollbackError)
        {
            Console.Error.WriteLine($"Geri alma başarısız: {rollbackError.GetType().Name}");
        }
    }

    private static string Describe(BusinessException ex)
    {
        var field = ex is BusinessValidationException v ? $" alan={v.Field}" : string.Empty;
        var code = ex.Code is null ? string.Empty : $" kod={ex.Code}";
        return $"{ex.Message} [{ex.ErrorType}{code}{field}]";
    }
}
