using KiraTakip.Models.Dtos;
using KiraTakip.Models.Common;
using KiraTakip.Models.Dtos.Lease;
using KiraTakip.Models.Dtos.Reservation;

namespace KiraTakip.Web.Models.ViewModels;

public class TenantUserListViewModel
{
    public PagedResult<TenantUserListItemViewModel> Users { get; set; } = new();
    public List<TenantInvitationListItemViewModel> PendingInvitations { get; set; } = [];
    public TableQuery Query { get; set; } = new();
    public bool CanInvite { get; set; }
    public bool CanEdit { get; set; }
    public bool CanToggleStatus { get; set; }
    public bool CanResendInvite { get; set; }
    public bool CanCancelInvite { get; set; }
}

public class TenantUserListItemViewModel
{
    public string Id { get; set; } = string.Empty;
    public string FullName { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string RoleName { get; set; } = string.Empty;
    public int RoleId { get; set; }
    public bool IsActive { get; set; }
    public bool IsCurrentUser { get; set; }
}

public class TenantInvitationListItemViewModel
{
    public int Id { get; set; }
    public string Email { get; set; } = string.Empty;
    public string? FullName { get; set; }
    public string RoleName { get; set; } = string.Empty;
    public DateTime SentAt { get; set; }
    public DateTime ExpiresAt { get; set; }
}

public class TenantInvitationFormViewModel
{
    public string Email { get; set; } = string.Empty;
    public string? FullName { get; set; }
    public int RoleId { get; set; }
    public List<int> SpaceIds { get; set; } = [];
    public List<RoleOptionViewModel> Roles { get; set; } = [];
    public List<LeaseSpaceOptionDto> Spaces { get; set; } = [];
    public bool CanGrantAllSpaces { get; set; }
    public List<TenantLeaseCoverageDto> LeaseCoverage { get; set; } = [];
}

public class TenantUserEditViewModel
{
    public string Id { get; set; } = string.Empty;
    public string FullName { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public bool IsActive { get; set; }
    public int RoleId { get; set; }
    public bool HasAccessToAllSpaces { get; set; }
    public List<int> SpaceIds { get; set; } = [];
    public List<RoleOptionViewModel> Roles { get; set; } = [];
    public List<LeaseSpaceOptionDto> LeaseSpaces { get; set; } = [];
    public List<ReservationSpaceOptionDto> ReservableSpaces { get; set; } = [];
    public bool CanGrantAllSpaces { get; set; }
    public List<TenantLeaseCoverageDto> LeaseCoverage { get; set; } = [];
}
