using KiraTakip.Models.Dtos.Document;
using KiraTakip.Models.Dtos.DocumentType;
using KiraTakip.Models.Dtos;
using KiraTakip.Models.Entities;
using KiraTakip.Models.Common;
using KiraTakip.Models.Enums;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace KiraTakip.Web.Models.ViewModels;

public class TenantIndexViewModel
{
    public PagedResult<TenantListItemDto> Tenants { get; set; } = new();
    public TableQuery Query { get; set; } = new();
    public bool CanCreate { get; set; }
    public bool CanEdit { get; set; }
}

public class TenantFormViewModel
{
    public int? Id { get; set; }
    public bool IsEdit => Id.HasValue;
    public TenantType Type { get; set; } = TenantType.Tuzel;
    public string TenantNo { get; set; } = string.Empty;
    public string? Name { get; set; }
    public string? TradeRegistryNo { get; set; }
    public string? TaxNo { get; set; }
    public string? TaxOffice { get; set; }
    public string? MersisNo { get; set; }
    public string Phone { get; set; } = string.Empty;

    public string Email { get; set; } = string.Empty;

    public string? Address { get; set; }
    public int? TenantCategoryId { get; set; }
    public int? SectorId { get; set; }

    public string? InitialRepresentativeEmail { get; set; }

    public string? InitialRepresentativeFullName { get; set; }
    [BindNever]
    public bool CanInviteInitialRepresentative { get; set; }
    public List<CategoryListItemDto> TenantCategories { get; set; } = [];
    public List<CategoryListItemDto> Sectors { get; set; } = [];
    public List<DocumentTypeDto> DocumentTypes { get; set; } = [];
}

public class TenantDetailsViewModel
{
    public TenantDetailsDto Tenant { get; set; } = null!;
    public List<LeaseListItemDto> Leases { get; set; } = [];
    public Dictionary<int, decimal?> DepositAmounts { get; set; } = [];
    public List<DocumentDto> Documents { get; set; } = [];
    public List<DocumentTypeDto> DocumentTypes { get; set; } = [];
}
