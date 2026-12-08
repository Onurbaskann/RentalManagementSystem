using System.Globalization;
using KiraTakip.Data;
using KiraTakip.Domain.Common;
using KiraTakip.Helpers;
using KiraTakip.Models.Common;
using KiraTakip.Domain.Spaces;
using KiraTakip.Infrastructure.Exceptions;
using KiraTakip.Models.Dtos;
using KiraTakip.Models.Dtos.Space;
using KiraTakip.Models.Enums;
using KiraTakip.Repositories.Interfaces.Identity;
using KiraTakip.Repositories.Interfaces.Reservations;
using KiraTakip.Repositories.Interfaces.Spaces;
using KiraTakip.Services.Interfaces.Identity;
using KiraTakip.Services.Interfaces.Spaces;
using KiraTakip.Services.Interfaces.Settings;

namespace KiraTakip.Services.Spaces;

public class SpaceService(
    ISpaceRepository spaceRepository,
    ISpaceTypeRepository spaceTypeRepository,
    ISpaceLockRepository lockRepository,
    IUserPermissionScopeRepository scopeRepository,
    IPermissionScopeCacheInvalidator scopeCache,
    IPermissionScopeReader scopeReader,
    IUnitOfWork uow,
    ICurrentUserContext currentUser,
    IBusinessClock clock,
    ISpaceOccupancyService occupancyService,
    IReservationRateOverrideRepository reservationRateRepository) : ISpaceService
{
    private SpaceAccessScope Scope => scopeReader.SpaceScope;

    private const string SpaceNotFound = "Alan bulunamadı.";
    private const string RootCreateForbidden = "Kök alan oluşturmak için tüm alanlara erişim yetkisi gerekir.";
    private const string ForbiddenCode = "Space.Forbidden";
    private const string SystemUserId = "system";
    private const string CodeField = "Code";
    private const string NameField = "Name";
    private const string DescriptionField = "Description";
    private const string AddressField = "Address";
    private const string AddressIncompleteMessage = "Adres girilecekse il, ilçe, mahalle ve açık adres birlikte doldurulmalıdır.";
    private const string AddressIncompleteCode = "Space.AddressIncomplete";
    private const string SpaceTypeField = "SpaceTypeId";

    public Task<List<SpaceTreeRow>> GetRootsAsync() => spaceRepository.GetRootRowsAsync(Scope);

    public async Task<SpaceRootPageDto> GetRootPageAsync(TableQuery query)
    {
        var page = await spaceRepository.GetRootCardPageAsync(Scope, query);
        var occupancy = await GetRootOccupancyAsync(page.Items);
        return new SpaceRootPageDto(
            new PagedResult<SpaceRootCardDto>
            {
                Items = page.Items.Select(r => new SpaceRootCardDto(
                    r.Id, r.Code, r.Name, r.SpaceTypeName, r.Usage, r.Area, r.IsActive, r.City, r.District, r.ChildCount, occupancy[r.Id])).ToList(),
                Total = page.Total,
                Page = page.Page,
                Size = page.Size
            },
            Scope.HasGlobalAccess);
    }

    public Task<bool> CanCreateRootAsync() => Task.FromResult(Scope.HasGlobalAccess);

    private async Task<Dictionary<int, SpaceRootOccupancy>> GetRootOccupancyAsync(IReadOnlyList<SpaceRootCardRow> roots)
    {
        var result = new Dictionary<int, SpaceRootOccupancy>(roots.Count);
        if (roots.Count == 0)
            return result;

        var rootPaths = roots.Select(r => r.Path).ToList();
        var rows = await spaceRepository.GetOccupancyRowsAsync(rootPaths);
        var states = await occupancyService.GetStatesAsync(rootPaths, rows);
        foreach (var root in roots)
        {
            var subtree = rows.Where(r => r.Path.StartsWith(root.Path, StringComparison.Ordinal)).ToList();
            var withRentableDescendant = SpaceOccupancyPolicy.GetIdsWithActiveRentableDescendant(
                subtree.Select(r => (r.Id, r.ParentId, r.Usage, r.IsActive)));
            var leafStates = subtree
                .Where(r => SpaceOccupancyPolicy.IsCountedRentableUnit(r.IsActive, r.Usage, withRentableDescendant.Contains(r.Id)))
                .Select(r => states[r.Id])
                .ToList();
            result[root.Id] = SpaceRootOccupancy.FromLeaves(states[root.Id], leafStates);
        }
        return result;
    }

    public async Task<List<SpaceOccupancyNodeDto>> GetOccupancyNodesAsync()
    {
        var roots = await spaceRepository.GetRootRowsAsync(Scope);
        if (roots.Count == 0)
            return [];

        var rootPaths = await spaceRepository.GetPathsAsync(roots.Select(r => r.Id).ToList());
        var rows = await spaceRepository.GetOccupancyRowsAsync(rootPaths);
        var states = await occupancyService.GetStatesAsync(rootPaths, rows);

        var visibleRootIds = new Dictionary<int, int>(rows.Count);
        var namePaths = new Dictionary<int, string>(rows.Count);
        var result = new List<SpaceOccupancyNodeDto>(rows.Count);
        foreach (var row in rows)
        {
            var hasVisibleParent = row.ParentId is int parentId && visibleRootIds.ContainsKey(parentId);
            var visibleRootId = hasVisibleParent ? visibleRootIds[row.ParentId!.Value] : row.Id;
            visibleRootIds[row.Id] = visibleRootId;
            namePaths[row.Id] = hasVisibleParent ? $"{namePaths[row.ParentId!.Value]} / {row.Name}" : row.Name;
            result.Add(new SpaceOccupancyNodeDto(
                row.Id,
                hasVisibleParent ? row.ParentId : null,
                visibleRootId,
                row.Name,
                namePaths[row.Id],
                row.Usage,
                row.IsActive,
                row.Area,
                states[row.Id]));
        }

        return result;
    }

    private async Task EnsureInScopeAsync(int spaceId)
        => EnsureInScope(Guard.NotFound(await spaceRepository.GetNoTrackingAsync(spaceId), SpaceNotFound));

    public Task<List<SpaceOptionDto>> GetActiveOptionsAsync() => spaceRepository.GetActiveOptionsAsync();

    public async Task<SpaceTreeNodeDto> GetTreeAsync(int spaceId)
    {
        var space = Guard.NotFound(await spaceRepository.GetNoTrackingAsync(spaceId), SpaceNotFound);
        EnsureInScope(space);
        var rows = await spaceRepository.GetTreeRowsAsync(space.Path);
        var states = await occupancyService.GetStatesAsync([space.Path]);
        var nodes = rows.ToDictionary(r => r.Id, r => ToNode(r, states.GetValueOrDefault(r.Id)));
        foreach (var row in rows)
        {
            if (row.Id != spaceId && row.ParentId is int parentId && nodes.TryGetValue(parentId, out var parent))
                parent.Children.Add(nodes[row.Id]);
        }
        return nodes[spaceId];
    }

    public async Task<SpaceDetailDto> GetDetailAsync(int spaceId)
    {
        var s = Guard.NotFound(await spaceRepository.GetNoTrackingAsync(spaceId), SpaceNotFound);
        EnsureInScope(s);
        return new SpaceDetailDto(
            s.Id, s.ParentId, s.SpaceTypeId, s.Code, s.Name, s.SortOrder, s.Description,
            s.Area, s.Usage, s.IsPreAllocatable, s.IsShared, s.IsActive, s.Depth);
    }

    public async Task<SpaceReservationRuleDto?> GetReservationRuleAsync(int spaceId)
    {
        var space = Guard.NotFound(await spaceRepository.GetNoTrackingAsync(spaceId), SpaceNotFound);
        EnsureInScope(space);
        var rule = await reservationRateRepository.GetActiveForSpaceAsync(space.Id, space.Path, includeSelf: true);
        return rule == null
            ? null
            : new SpaceReservationRuleDto(
                rule.PeriodRate, rule.BillingPeriodMinutes, rule.FreeDurationMinutes, rule.KdvRate,
                rule.ChargeType.Name, rule.SpaceId == space.Id ? null : rule.Space.Name,
                rule.SpaceId == space.Id ? rule.Id : null);
    }

    public async Task<List<SpaceDescendantReservationRuleDto>> GetDescendantReservationRulesAsync(int spaceId)
    {
        var space = Guard.NotFound(await spaceRepository.GetNoTrackingAsync(spaceId), SpaceNotFound);
        EnsureInScope(space);
        var rows = await reservationRateRepository.GetDescendantRulesAsync(space.Id, space.Path);
        if (rows.Count == 0)
            return [];

        var names = (await spaceRepository.GetTreeRowsAsync(space.Path)).ToDictionary(r => r.Id, r => r.Name);
        return rows
            .Select(r => new SpaceDescendantReservationRuleDto(
                r.SpaceId, r.Code, r.Name, SpaceTreePolicy.GetRelativeNamePath(r.Path, space.Id, names),
                r.PeriodRate, r.BillingPeriodMinutes, r.FreeDurationMinutes, r.KdvRate, r.ChargeTypeName, r.IsActive))
            .ToList();
    }

    public async Task<SpaceEditLockInfoDto> GetEditLockInfoAsync(int spaceId)
    {
        await EnsureInScopeAsync(spaceId);
        return new SpaceEditLockInfoDto(SpaceChangePolicy.IsAreaLocked(await spaceRepository.GetOpenRecordsAsync(spaceId)));
    }

    public async Task<List<SpaceHistoryDto>> GetHistoryAsync(int spaceId)
    {
        await EnsureInScopeAsync(spaceId);
        return await spaceRepository.GetHistoryAsync(spaceId);
    }

    public Task<SpaceSaveResult> CreateAsync(CreateSpaceInput input)
        => uow.ExecuteInTransactionAsync(_ => CreateCoreAsync(input));

    public Task<SpaceSaveResult> UpdateAsync(UpdateSpaceInput input)
        => uow.ExecuteInTransactionAsync(_ => UpdateCoreAsync(input));

    public async Task<SpaceAddressInput?> GetAddressAsync(int spaceId)
    {
        await EnsureInScopeAsync(spaceId);
        var address = (await spaceRepository.GetLinkedDefinitionsAsync(spaceId)).Address;
        return address == null ? null : new SpaceAddressInput(address.City, address.District, address.Neighborhood, address.Address);
    }

    public Task UpdateAddressAsync(int spaceId, SpaceAddressInput address)
        => uow.ExecuteInTransactionAsync(_ => UpdateAddressCoreAsync(spaceId, address));

    public Task DeactivateAsync(int spaceId)
        => uow.ExecuteInTransactionAsync(_ => DeactivateCoreAsync(spaceId));

    public Task ActivateAsync(int spaceId)
        => uow.ExecuteInTransactionAsync(_ => ActivateCoreAsync(spaceId));

    public Task DeleteAsync(int spaceId)
        => uow.ExecuteInTransactionAsync(_ => DeleteCoreAsync(spaceId));

    public async Task<SpaceDeletePreviewDto> GetDeletePreviewAsync(int spaceId)
    {
        await EnsureInScopeAsync(spaceId);
        var violations = await GetDeleteViolationsAsync(spaceId);
        var links = await spaceRepository.GetLinkedDefinitionsAsync(spaceId);
        return new SpaceDeletePreviewDto(
            violations,
            links.Address != null,
            links.AttributeValues.Select(v => v.AttributeDefinition.Name).ToList(),
            links.Rates.Select(r => $"{r.TenantCategory.Name} / {r.ChargeType.Name}").ToList(),
            links.ReservationRules.Select(r => r.ChargeType.Name).ToList(),
            links.PaymentRoutings.Select(r => $"{r.ChargeType.Name} / {r.Store.Name}").ToList());
    }

    private async Task<SpaceSaveResult> CreateCoreAsync(CreateSpaceInput input)
    {
        Guard.Forbidden(input.ParentId == null && !Scope.HasGlobalAccess, RootCreateForbidden, ForbiddenCode);
        var code = input.Code?.Trim() ?? string.Empty;
        var name = input.Name?.Trim() ?? string.Empty;
        Guard.InvalidField(code.Length > SpaceInputRules.CodeMaxLength, CodeField, $"Kod en fazla {SpaceInputRules.CodeMaxLength} karakter olabilir.");
        Guard.InvalidField(name.Length is 0 or > SpaceInputRules.NameMaxLength, NameField, $"Ad zorunludur ve en fazla {SpaceInputRules.NameMaxLength} karakter olabilir.");
        var codeGenerated = code.Length == 0;
        if (codeGenerated)
            code = CodeSlugger.ToRequiredCode(name, SpaceInputRules.CodeMaxLength, NameField, "Space.NameProducesEmptyCode");
        EnsureDescriptionValid(input.Description);

        var type = Guard.NotFound(await spaceTypeRepository.GetByIdAsync(input.SpaceTypeId), "Alan türü bulunamadı.");
        Guard.InvalidField(!type.IsActive, SpaceTypeField, "Pasif alan türüyle alan eklenemez.", "Space.TypeInactive");

        Space? parent = null;
        if (input.ParentId is int parentId)
        {
            var parentHint = Guard.NotFound(await spaceRepository.GetNoTrackingAsync(parentId), "Üst alan bulunamadı.");
            EnsureInScope(parentHint);
            await lockRepository.AcquireRootLockAsync([SpaceTreePolicy.GetRootId(parentHint.Path)]);

            parent = Guard.NotFound(await spaceRepository.GetByIdAsync(parentId), "Üst alan bulunamadı.");
            Guard.Conflict(!parent.IsActive, "Pasif alanın altına alan eklenemez.", "Space.ParentInactive");
            Guard.Conflict(!SpaceTreePolicy.CanAddChild(parent.Depth),
                $"Alan ağacı en fazla {SpaceTreePolicy.MaxDepth + 1} seviye olabilir.", "Space.MaxDepth");
        }
        Guard.InvalidField(!FieldRules.IsDefinedEnum(input.Usage), nameof(input.Usage),
            "Kullanım türü geçersiz.", "Space.InvalidUsage");
        var newAddress = input.Address;
        EnsureAddressLengths(newAddress);
        if (input.ParentId == null)
        {
            Guard.InvalidField(
                newAddress == null || !IsAddressComplete(newAddress),
                AddressField,
                "Kök alan için adres zorunludur.",
                "Space.AddressRequired");
        }
        else
        {
            Guard.InvalidField(
                newAddress != null && !IsAddressBlank(newAddress) && !IsAddressComplete(newAddress),
                AddressField,
                AddressIncompleteMessage,
                AddressIncompleteCode);
            if (newAddress != null && IsAddressBlank(newAddress))
                newAddress = null;
        }

        var codeExists = await spaceRepository.CodeExistsAsync(input.ParentId, code);
        if (codeGenerated)
            Guard.InvalidField(codeExists, NameField, FieldRules.NameProducesExistingCodeMessage, "Space.NameProducesExistingCode");
        else
            Guard.InvalidField(codeExists, CodeField, "Bu kod aynı üst alan altında zaten kullanılıyor.", "Space.CodeExists");

        var requested = new SpaceState(input.ParentId, input.Usage, input.Area, input.IsPreAllocatable, input.IsShared);
        var hasReservableRelative = parent != null
            && input.Usage == SpaceUsage.Reservable
            && await spaceRepository.AnyReservableAsync(
                SpaceTreePolicy.GetAncestorIds(parent.Path).Append(parent.Id));
        ThrowIfViolations(SpaceChangePolicy.GetUpdateViolations(
            requested with { Usage = SpaceUsage.NotRentable },
            requested,
            SpaceOpenRecords.None,
            hasReservableRelative));

        var space = new Space
        {
            ParentId = input.ParentId,
            SpaceTypeId = type.Id,
            Code = code,
            Name = name,
            SortOrder = input.SortOrder,
            Description = input.Description?.Trim(),
            Area = input.Area,
            Usage = input.Usage,
            IsPreAllocatable = input.IsPreAllocatable,
            IsShared = input.IsShared,
            Depth = parent == null ? 0 : parent.Depth + 1,
            Path = $"/{Guid.NewGuid():N}/"
        };
        await spaceRepository.AddAsync(space);
        await uow.SaveChangesAsync();

        space.Path = SpaceTreePolicy.BuildPath(parent?.Path, space.Id);
        AddHistory(space.Id, SpaceHistoryField.Created, null, space.Name);
        if (newAddress != null)
            spaceRepository.AddAddress(NewAddress(space.Id, newAddress));
        await uow.SaveChangesAsync();

        return new SpaceSaveResult(space.Id, await GetWarningsAsync(space));
    }

    private static void EnsureDescriptionValid(string? description)
        => Guard.InvalidField(
            !SpaceInputRules.IsValidDescription(description),
            DescriptionField,
            $"Açıklama en fazla {SpaceInputRules.DescriptionMaxLength} karakter olabilir.",
            "Space.DescriptionTooLong");

    private async Task<SpaceSaveResult> UpdateCoreAsync(UpdateSpaceInput input)
    {
        var name = input.Name?.Trim() ?? string.Empty;
        Guard.InvalidField(name.Length is 0 or > SpaceInputRules.NameMaxLength, NameField, $"Ad zorunludur ve en fazla {SpaceInputRules.NameMaxLength} karakter olabilir.");
        EnsureDescriptionValid(input.Description);

        var hint = Guard.NotFound(await spaceRepository.GetNoTrackingAsync(input.Id), SpaceNotFound);
        EnsureInScope(hint);
        Guard.InvalidField(!FieldRules.IsDefinedEnum(input.Usage), nameof(input.Usage),
            "Kullanım türü geçersiz.", "Space.InvalidUsage");
        await lockRepository.AcquireRootLockAsync([SpaceTreePolicy.GetRootId(hint.Path)]);
        var space = Guard.NotFound(await spaceRepository.GetByIdAsync(input.Id), "Alan bulunamadı.");

        var typeChanged = space.SpaceTypeId != input.SpaceTypeId;
        var oldType = Guard.NotFound(await spaceTypeRepository.GetByIdAsync(space.SpaceTypeId), "Alan türü bulunamadı.");
        var newType = oldType;
        if (typeChanged)
        {
            newType = Guard.NotFound(await spaceTypeRepository.GetByIdAsync(input.SpaceTypeId), "Alan türü bulunamadı.");
            Guard.InvalidField(!newType.IsActive, SpaceTypeField, "Pasif alan türü seçilemez.", "Space.TypeInactive");
        }

        var current = new SpaceState(space.ParentId, space.Usage, space.Area, space.IsPreAllocatable, space.IsShared);
        var requested = new SpaceState(input.ParentId, input.Usage, input.Area, input.IsPreAllocatable, input.IsShared);
        var hasReservableRelative = input.Usage == SpaceUsage.Reservable
            && space.Usage != SpaceUsage.Reservable
            && (await spaceRepository.AnyReservableAsync(SpaceTreePolicy.GetAncestorIds(space.Path))
                || await spaceRepository.HasReservableDescendantAsync(space.Path));
        ThrowIfViolations(SpaceChangePolicy.GetUpdateViolations(
            current,
            requested,
            await spaceRepository.GetOpenRecordsAsync(space.Id),
            hasReservableRelative));

        if (typeChanged)
            AddHistory(space.Id, SpaceHistoryField.Type, oldType.Name, newType.Name);
        if (space.Name != name)
            AddHistory(space.Id, SpaceHistoryField.Name, space.Name, name);
        if (space.Area != input.Area)
            AddHistory(space.Id, SpaceHistoryField.Area, Format(space.Area), Format(input.Area));
        if (space.Usage != input.Usage)
            AddHistory(space.Id, SpaceHistoryField.Usage, space.Usage.ToString(), input.Usage.ToString());
        if (space.IsPreAllocatable != input.IsPreAllocatable)
            AddHistory(space.Id, SpaceHistoryField.PreAllocatable, Format(space.IsPreAllocatable), Format(input.IsPreAllocatable));
        if (space.IsShared != input.IsShared)
            AddHistory(space.Id, SpaceHistoryField.Shared, Format(space.IsShared), Format(input.IsShared));

        space.SpaceTypeId = newType.Id;
        space.Name = name;
        space.SortOrder = input.SortOrder;
        space.Description = input.Description?.Trim();
        space.Area = input.Area;
        space.Usage = input.Usage;
        space.IsPreAllocatable = input.IsPreAllocatable;
        space.IsShared = input.IsShared;
        await uow.SaveChangesAsync();

        return new SpaceSaveResult(space.Id, await GetWarningsAsync(space));
    }

    private async Task UpdateAddressCoreAsync(int spaceId, SpaceAddressInput input)
    {
        var hint = Guard.NotFound(await spaceRepository.GetNoTrackingAsync(spaceId), SpaceNotFound);
        EnsureInScope(hint);
        EnsureAddressLengths(input);

        var isRoot = hint.ParentId == null;
        var blank = IsAddressBlank(input);
        var complete = IsAddressComplete(input);
        if (isRoot)
            Guard.InvalidField(!complete, AddressField, "Kök alan için adres zorunludur.", "Space.AddressRequired");
        else
            Guard.InvalidField(!blank && !complete, AddressField, AddressIncompleteMessage, AddressIncompleteCode);

        await lockRepository.AcquireRootLockAsync([SpaceTreePolicy.GetRootId(hint.Path)]);

        var address = (await spaceRepository.GetLinkedDefinitionsAsync(spaceId)).Address;
        if (blank)
        {
            if (address != null)
                SoftDelete(address);
        }
        else if (address == null)
        {
            spaceRepository.AddAddress(NewAddress(spaceId, input));
        }
        else
        {
            address.City = input.City.Trim();
            address.District = input.District.Trim();
            address.Neighborhood = input.Neighborhood.Trim();
            address.Address = input.Address.Trim();
        }
        await uow.SaveChangesAsync();
    }

    private static void EnsureAddressLengths(SpaceAddressInput? a)
    {
        if (a == null) return;
        Guard.InvalidField(
            !SpaceAddressInputRules.IsValidCity(a.City),
            nameof(SpaceAddressInput.City),
            $"İl en fazla {SpaceAddressInputRules.CityMaxLength} karakter olabilir.",
            "Space.CityTooLong");
        Guard.InvalidField(
            !SpaceAddressInputRules.IsValidDistrict(a.District),
            nameof(SpaceAddressInput.District),
            $"İlçe en fazla {SpaceAddressInputRules.DistrictMaxLength} karakter olabilir.",
            "Space.DistrictTooLong");
        Guard.InvalidField(
            !SpaceAddressInputRules.IsValidNeighborhood(a.Neighborhood),
            nameof(SpaceAddressInput.Neighborhood),
            $"Mahalle en fazla {SpaceAddressInputRules.NeighborhoodMaxLength} karakter olabilir.",
            "Space.NeighborhoodTooLong");
        Guard.InvalidField(
            !SpaceAddressInputRules.IsValidAddress(a.Address),
            nameof(SpaceAddressInput.Address),
            $"Açık adres en fazla {SpaceAddressInputRules.AddressMaxLength} karakter olabilir.",
            "Space.AddressTooLong");
    }

    private static bool IsAddressBlank(SpaceAddressInput a)
        => string.IsNullOrWhiteSpace(a.City) && string.IsNullOrWhiteSpace(a.District)
            && string.IsNullOrWhiteSpace(a.Neighborhood) && string.IsNullOrWhiteSpace(a.Address);

    private static bool IsAddressComplete(SpaceAddressInput a)
        => !string.IsNullOrWhiteSpace(a.City) && !string.IsNullOrWhiteSpace(a.District)
            && !string.IsNullOrWhiteSpace(a.Neighborhood) && !string.IsNullOrWhiteSpace(a.Address);

    private static SpaceAddress NewAddress(int spaceId, SpaceAddressInput a) => new()
    {
        SpaceId = spaceId,
        City = a.City.Trim(),
        District = a.District.Trim(),
        Neighborhood = a.Neighborhood.Trim(),
        Address = a.Address.Trim()
    };

    private async Task DeactivateCoreAsync(int spaceId)
    {
        var hint = Guard.NotFound(await spaceRepository.GetNoTrackingAsync(spaceId), SpaceNotFound);
        EnsureInScope(hint);
        await lockRepository.AcquireRootLockAsync([SpaceTreePolicy.GetRootId(hint.Path)]);
        var space = Guard.NotFound(await spaceRepository.GetByIdAsync(spaceId), "Alan bulunamadı.");
        Guard.Conflict(!space.IsActive, "Alan zaten pasif.", "Space.AlreadyInactive");

        var openRecords = await spaceRepository.GetOpenRecordsAsync(spaceId);
        ThrowIfConflicts(SpaceChangePolicy.GetDeactivateViolations(openRecords));

        foreach (var item in (await spaceRepository.GetSubtreeForUpdateAsync(space.Path)).Where(s => s.IsActive))
        {
            item.IsActive = false;
            AddHistory(item.Id, SpaceHistoryField.Active, Format(true), Format(false));
        }
        await uow.SaveChangesAsync();
    }

    private async Task ActivateCoreAsync(int spaceId)
    {
        var hint = Guard.NotFound(await spaceRepository.GetNoTrackingAsync(spaceId), SpaceNotFound);
        EnsureInScope(hint);
        await lockRepository.AcquireRootLockAsync([SpaceTreePolicy.GetRootId(hint.Path)]);
        var space = Guard.NotFound(await spaceRepository.GetByIdAsync(spaceId), "Alan bulunamadı.");
        Guard.Conflict(space.IsActive, "Alan zaten aktif.", "Space.AlreadyActive");

        var parentIsActive = true;
        if (space.ParentId is int parentId)
            parentIsActive = (await spaceRepository.GetByIdAsync(parentId))?.IsActive ?? false;
        ThrowIfConflicts(SpaceChangePolicy.GetActivateViolations(space.ParentId.HasValue, parentIsActive));

        space.IsActive = true;
        AddHistory(space.Id, SpaceHistoryField.Active, Format(false), Format(true));
        await uow.SaveChangesAsync();
    }

    private async Task DeleteCoreAsync(int spaceId)
    {
        var hint = Guard.NotFound(await spaceRepository.GetNoTrackingAsync(spaceId), SpaceNotFound);
        EnsureInScope(hint);
        await lockRepository.AcquireRootLockAsync([SpaceTreePolicy.GetRootId(hint.Path)]);
        var space = Guard.NotFound(await spaceRepository.GetByIdAsync(spaceId), "Alan bulunamadı.");

        ThrowIfConflicts(await GetDeleteViolationsAsync(spaceId));

        var links = await spaceRepository.GetLinkedDefinitionsAsync(spaceId);
        if (links.Address != null)
            SoftDelete(links.Address);
        links.AttributeValues.ForEach(SoftDelete);
        links.Rates.ForEach(SoftDelete);
        links.ReservationRules.ForEach(SoftDelete);
        links.PaymentRoutings.ForEach(SoftDelete);
        SoftDelete(space);
        if (space.ParentId is int parentId)
            AddHistory(parentId, SpaceHistoryField.ChildDeleted, $"{space.Code} · {space.Name}", null);
        var affectedUsers = await scopeRepository.RemoveBySpaceAsync(spaceId);
        await uow.SaveChangesAsync();
        scopeCache.InvalidateManyAfterCommit(affectedUsers);
    }

    private async Task<IReadOnlyList<SpaceChangeViolation>> GetDeleteViolationsAsync(int spaceId)
        => SpaceChangePolicy.GetDeleteViolations(
            await spaceRepository.GetOpenRecordsAsync(spaceId),
            await spaceRepository.HasHistoryAsync(spaceId),
            await spaceRepository.HasChildrenAsync(spaceId));

    private async Task<IReadOnlyList<SpaceChangeWarning>> GetWarningsAsync(Space space)
    {
        var warnings = new HashSet<SpaceChangeWarning>();
        warnings.UnionWith(SpaceChangePolicy.GetAreaWarnings(
            space.Area,
            (await spaceRepository.GetChildrenAsync(space.Id)).Select(c => c.Area)));

        if (space.ParentId is int parentId)
        {
            var parent = await spaceRepository.GetNoTrackingAsync(parentId);
            if (parent != null)
                warnings.UnionWith(SpaceChangePolicy.GetAreaWarnings(
                    parent.Area,
                    (await spaceRepository.GetChildrenAsync(parentId)).Select(c => c.Area)));
        }
        return warnings.ToList();
    }

    private void AddHistory(int spaceId, SpaceHistoryField field, string? oldValue, string? newValue)
        => spaceRepository.AddHistory(new SpaceHistory
        {
            SpaceId = spaceId,
            Field = field,
            OldValue = oldValue,
            NewValue = newValue,
            ChangedAt = clock.Now,
            UserId = currentUser.UserId ?? SystemUserId
        });

    private static void ThrowIfViolations(IReadOnlyList<SpaceChangeViolation> violations)
    {
        if (violations.Count == 0) return;
        var first = violations[0];
        throw new BusinessValidationException(
            SpaceViolationMessages.Field(first),
            string.Join(" ", violations.Select(SpaceViolationMessages.Message)),
            SpaceViolationMessages.Code(first));
    }

    private static void ThrowIfConflicts(IReadOnlyList<SpaceChangeViolation> violations)
    {
        if (violations.Count == 0) return;
        Guard.Conflict(
            true,
            string.Join(" ", violations.Select(SpaceViolationMessages.Message)),
            SpaceViolationMessages.Code(violations[0]));
    }

    private void EnsureInScope(Space space)
        => Guard.Forbidden(!scopeReader.IsSpaceInScope(space.Path), "Bu alan için yetkiniz yok.", ForbiddenCode);

    private static void SoftDelete(BaseEntity entity)
    {
        entity.IsDeleted = true;
        entity.IsActive = false;
    }

    private static string Format(decimal value) => value.ToString(CultureInfo.InvariantCulture);

    private static string Format(bool value) => value ? bool.TrueString : bool.FalseString;

    private static SpaceTreeNodeDto ToNode(SpaceTreeRow row, SpaceOccupancyState state) => new()
    {
        Id = row.Id,
        ParentId = row.ParentId,
        Code = row.Code,
        Name = row.Name,
        SpaceTypeName = row.SpaceTypeName,
        Usage = row.Usage,
        Area = row.Area,
        IsActive = row.IsActive,
        Depth = row.Depth,
        OccupancyState = state
    };
}
