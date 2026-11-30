using KiraTakip.Models.Dtos;

namespace KiraTakip.Services.Interfaces.Identity;

public interface IPermissionScopeInitializer
{
    string? InitializedUserId { get; }
    void InitializeUser(string userId, UserScopeDto dto);
}
