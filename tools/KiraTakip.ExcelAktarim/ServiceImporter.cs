using KiraTakip.Data;
using KiraTakip.Helpers;
using KiraTakip.Infrastructure.Exceptions;
using KiraTakip.Models.Dtos;
using KiraTakip.Models.Entities;
using KiraTakip.Models.Enums;
using KiraTakip.Services.Interfaces.Identity;
using KiraTakip.Services.Interfaces.Spaces;
using KiraTakip.Services.Interfaces.Tenants;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;

namespace KiraTakip.ExcelAktarim;

public sealed record ServiceRejection(string Kind, string Rows, string Subject, string Message);

public sealed record ImportOutcome(
    ApplyCounts Counts,
    IReadOnlyList<ServiceRejection> Rejections,
    int SkippedSpaces,
    bool Committed);

/// <summary>
/// Aktarımı uygulamanın kendi servisleri üzerinden yapar: tek dış transaction, kayıt başına savepoint.
/// Servis iş kuralına takılan kayıt atlanır ve raporlanır; hiç ret yoksa ve commit istenmişse commit edilir.
/// </summary>
public static class ServiceImporter
{
    private const string SavepointName = "aktarim_kayit";

    public static async Task<ImportOutcome> RunAsync(
        IServiceProvider root, ImportPlan plan, bool commitIfClean, CancellationToken ct = default)
    {
        if (plan.Errors.Count > 0)
            throw new InvalidOperationException("Planda hata var; aktarım çalıştırılamaz.");

        using var scope = root.CreateScope();
        var sp = scope.ServiceProvider;

        var actor = root.GetRequiredService<ToolActor>();
        if (!actor.IsSet)
            actor.Set(ImportConstants.AuditUser);

        sp.GetRequiredService<IPermissionScopeInitializer>()
            .InitializeUser(actor.Id, new UserScopeDto { GlobalAccess = true });

        var ctx = sp.GetRequiredService<ApplicationDbContext>();
        var strategy = ctx.Database.CreateExecutionStrategy();

        return await strategy.ExecuteAsync(async () =>
        {
            ctx.ChangeTracker.Clear();
            await using var transaction = await ctx.Database.BeginTransactionAsync(ct);
            try
            {
                var outcome = await ImportAsync(sp, ctx, transaction, plan, ct);
                var commit = commitIfClean && outcome.Rejections.Count == 0;
                if (commit)
                    await transaction.CommitAsync(ct);
                else
                    await transaction.RollbackAsync(ct);
                return outcome with { Committed = commit };
            }
            catch (Exception original)
            {
                try
                {
                    await transaction.RollbackAsync(CancellationToken.None);
                }
                catch (Exception rollbackError)
                {
                    throw new AggregateException("Aktarım hatası; ardından geri alma da başarısız oldu.", original, rollbackError);
                }
                throw;
            }
        });
    }

    private static async Task<ImportOutcome> ImportAsync(
        IServiceProvider sp, ApplicationDbContext ctx, IDbContextTransaction transaction, ImportPlan plan, CancellationToken ct)
    {
        await DomainCleaner.ClearAsync(ctx, ct);
        ctx.ChangeTracker.Clear();

        var (typesCreated, typeIds) = await EnsureSpaceTypesAsync(sp.GetRequiredService<ISpaceTypeService>(), ctx, plan, ct);
        var (categoriesCreated, categoryIds) = await EnsureCategoriesAsync(sp.GetRequiredService<ITenantCategoryService>(), ctx, plan, ct);
        var sectorId = await EnsureMissingSectorAsync(sp.GetRequiredService<ISectorService>(), ctx, plan, ct);

        var rejections = new List<ServiceRejection>();
        var skippedSpaces = await CreateSpacesAsync(
            sp.GetRequiredService<ISpaceService>(), ctx, transaction, plan, typeIds, rejections, ct);
        await CreateTenantsAsync(
            sp.GetRequiredService<ITenantService>(), ctx, transaction, plan, categoryIds, sectorId, rejections, ct);

        var counts = new ApplyCounts(
            await ctx.Spaces.IgnoreQueryFilters().CountAsync(ct),
            await ctx.SpaceAddresses.IgnoreQueryFilters().CountAsync(ct),
            await ctx.SpaceHistories.IgnoreQueryFilters().CountAsync(ct),
            await ctx.Tenants.IgnoreQueryFilters().CountAsync(ct),
            categoriesCreated,
            typesCreated,
            await ctx.Users.IgnoreQueryFilters().CountAsync(u => u.UserType == UserType.Tenant, ct));

        return new ImportOutcome(counts, rejections, skippedSpaces, Committed: false);
    }

    private static async Task<(int Created, Dictionary<SpaceKind, int> Ids)> EnsureSpaceTypesAsync(
        ISpaceTypeService service, ApplicationDbContext ctx, ImportPlan plan, CancellationToken ct)
    {
        var existing = await ctx.SpaceTypes.IgnoreQueryFilters().AsNoTracking().ToListAsync(ct);
        var nextOrder = existing.Count == 0 ? 1 : existing.Max(t => t.SortOrder) + 1;
        var needed = plan.Spaces.All.Select(s => s.Kind).Distinct().ToHashSet();
        var ids = new Dictionary<SpaceKind, int>();
        var created = 0;

        foreach (var def in ImportRules.SpaceTypes.Where(t => needed.Contains(t.Kind)))
        {
            var found = existing.FirstOrDefault(t => ImportRules.TextComparer.Equals(t.Code, def.Code));
            if (found is null)
            {
                ids[def.Kind] = await service.CreateAsync(ServiceInputMapper.ToSpaceTypeInput(def, nextOrder++));
                created++;
            }
            else if (found.IsDeleted || !found.IsActive)
            {
                throw new InvalidOperationException($"Alan türü '{def.Code}' silinmiş veya pasif.");
            }
            else
            {
                ids[def.Kind] = found.Id;
            }
        }

        return (created, ids);
    }

    private static async Task<(int Created, Dictionary<string, int> Ids)> EnsureCategoriesAsync(
        ITenantCategoryService service, ApplicationDbContext ctx, ImportPlan plan, CancellationToken ct)
    {
        var existing = await ctx.Kategoriler.IgnoreQueryFilters().AsNoTracking()
            .Where(c => c.Type == CategoryType.Tenant).ToListAsync(ct);
        var nextOrder = existing.Count == 0 ? 1 : existing.Max(c => c.Order) + 1;
        var ids = new Dictionary<string, int>(StringComparer.Ordinal);
        var created = 0;

        foreach (var def in plan.Tenants.Tenants.Select(t => t.Category).DistinctBy(c => c.Code))
        {
            var found = existing.FirstOrDefault(c => MatchesCategory(c, def));
            if (found is null)
            {
                await service.CreateAsync(ServiceInputMapper.ToCategoryInput(def, nextOrder++));
                found = await ctx.Kategoriler.IgnoreQueryFilters().AsNoTracking()
                    .Where(c => c.Type == CategoryType.Tenant)
                    .FirstAsync(c => c.Code == CodeSlugger.ToCode(def.Name, KiraTakip.Domain.Tenants.TenantCategoryInputRules.CodeMaxLength), ct);
                created++;
            }
            else if (found.IsDeleted || !found.IsActive)
            {
                throw new InvalidOperationException($"Kiracı kategorisi '{def.Code}' silinmiş veya pasif.");
            }

            ids[def.Code] = found.Id;
        }

        return (created, ids);
    }

    private static bool MatchesCategory(Category category, CategoryDef def)
        => ImportRules.TextComparer.Equals(category.Code, def.Code) || ImportRules.TextComparer.Equals(category.Name, def.Name);

    // Servis kiracıda sektörü zorunlu tutar; plan sektör taşımadığı için eksik-veri işaretli tek sektör kullanılır.
    private static async Task<int> EnsureMissingSectorAsync(
        ISectorService service, ApplicationDbContext ctx, ImportPlan plan, CancellationToken ct)
    {
        var code = CodeSlugger.ToCode(ImportConstants.MissingMarker, KiraTakip.Domain.Tenants.SectorInputRules.CodeMaxLength);
        var sectors = await ctx.Kategoriler.IgnoreQueryFilters().AsNoTracking()
            .Where(c => c.Type == CategoryType.Sector).ToListAsync(ct);
        var found = sectors.FirstOrDefault(c =>
            ImportRules.TextComparer.Equals(c.Code, code) || ImportRules.TextComparer.Equals(c.Name, ImportConstants.MissingMarker));

        if (found is null)
        {
            var nextOrder = sectors.Count == 0 ? 1 : sectors.Max(c => c.Order) + 1;
            await service.CreateAsync(ServiceInputMapper.ToMissingSectorInput(nextOrder));
            found = await ctx.Kategoriler.IgnoreQueryFilters().AsNoTracking()
                .Where(c => c.Type == CategoryType.Sector)
                .FirstAsync(c => c.Code == code, ct);
        }
        else if (found.IsDeleted || !found.IsActive)
        {
            throw new InvalidOperationException($"Sektör '{ImportConstants.MissingMarker}' silinmiş veya pasif.");
        }

        return found.Id;
    }

    private static async Task<int> CreateSpacesAsync(
        ISpaceService service, ApplicationDbContext ctx, IDbContextTransaction transaction, ImportPlan plan,
        Dictionary<SpaceKind, int> typeIds, List<ServiceRejection> rejections, CancellationToken ct)
    {
        var ids = new Dictionary<PlannedSpace, int>();
        var rejected = new HashSet<PlannedSpace>();
        var skipped = 0;

        foreach (var node in plan.Spaces.All)
        {
            if (node.Parent is not null && rejected.Contains(node.Parent))
            {
                rejected.Add(node);
                skipped++;
                rejections.Add(new ServiceRejection("ALAN", Row(node), node.FullCode, "Üst alan reddedildi; alt alan atlandı."));
                continue;
            }

            var parentId = node.Parent is null ? (int?)null : ids[node.Parent];
            var input = ServiceInputMapper.ToSpaceInput(node, parentId, typeIds[node.Kind]);

            var (ok, result, message) = await GuardedAsync(ctx, transaction, () => service.CreateAsync(input), ct);
            if (!ok)
            {
                rejected.Add(node);
                skipped++;
                rejections.Add(new ServiceRejection("ALAN", Row(node), node.FullCode, message!));
                continue;
            }

            ids[node] = result!.Id;
        }

        return skipped;
    }

    private static async Task CreateTenantsAsync(
        ITenantService service, ApplicationDbContext ctx, IDbContextTransaction transaction, ImportPlan plan,
        Dictionary<string, int> categoryIds, int sectorId, List<ServiceRejection> rejections, CancellationToken ct)
    {
        foreach (var planned in plan.Tenants.Tenants)
        {
            var (ok, _, message) = await GuardedAsync(ctx, transaction, async () =>
            {
                var tenantNo = await service.GenerateTenantNoAsync();
                var input = ServiceInputMapper.ToTenantInput(planned, tenantNo, categoryIds[planned.Category.Code], sectorId);
                return await service.SaveAsync(input);
            }, ct);

            if (!ok)
                rejections.Add(new ServiceRejection(
                    "KİRACI", string.Join(",", planned.SourceRows), planned.Name, message!));
        }
    }

    private static string Row(PlannedSpace node) => node.SourceRow?.ToString() ?? "-";

    /// <summary>Servis çağrısını savepoint içinde çalıştırır; iş kuralı istisnasında savepoint'e döner ve mesajı verir.</summary>
    private static async Task<(bool Ok, T? Result, string? Message)> GuardedAsync<T>(
        ApplicationDbContext ctx, IDbContextTransaction transaction, Func<Task<T>> operation, CancellationToken ct)
    {
        await transaction.CreateSavepointAsync(SavepointName, ct);
        try
        {
            return (true, await operation(), null);
        }
        catch (BusinessException ex)
        {
            await transaction.RollbackToSavepointAsync(SavepointName, ct);
            ctx.ChangeTracker.Clear();
            return (false, default, Describe(ex));
        }
    }

    private static string Describe(BusinessException ex)
    {
        var field = ex is BusinessValidationException v ? $" alan={v.Field}" : string.Empty;
        var code = ex.Code is null ? string.Empty : $" kod={ex.Code}";
        return $"{ex.Message} [{ex.ErrorType}{code}{field}]";
    }
}
