namespace KiraTakip.Web.Models.ViewModels;

public class AdminUserEditViewModel
{
    public string Id { get; set; } = string.Empty;
    public string FullName { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public int RoleId { get; set; }
    public List<AdminUserRoleOptionViewModel> Roles { get; set; } = [];
    public bool IsActive { get; set; }
    public bool IsCurrentUser { get; set; }
    public bool HasAccessToAllSpaces { get; set; }
    public bool CanGrantAllSpaces { get; set; }
    public List<int> SelectedSpaceIds { get; set; } = [];
    public List<AdminUserSpaceOptionViewModel> Spaces { get; set; } = [];
    public int PreservedAssignmentCount { get; set; }
}

public record SpaceScopeTreeViewModel(IReadOnlyList<AdminUserSpaceOptionViewModel> Spaces, int PreservedCount = 0)
{
    public string ConfigJson => System.Text.Json.JsonSerializer.Serialize(
        new
        {
            nodes = Spaces.Select(space => new { id = space.SpaceId, parentId = space.ParentId, text = $"{space.Name} {space.NamePath}" }),
            selected = Spaces.Where(space => space.Selected).Select(space => space.SpaceId)
        },
        new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web));
}

public class AdminUserRoleOptionViewModel
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
}

public class AdminUserSpaceOptionViewModel
{
    public int SpaceId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string NamePath { get; set; } = string.Empty;
    public int? ParentId { get; set; }
    public int Depth { get; set; }
    public bool HasChildren { get; set; }
    public bool Selected { get; set; }
}
