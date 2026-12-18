using KiraTakip.Models.Entities;
using KiraTakip.Models.Enums;
using Microsoft.AspNetCore.Identity;

namespace KiraTakip.ExcelAktarim;

public static class DesisActorConstants
{
    public const string UserName = "desis-aktarim";
    public const string Email = "desis-aktarim@kiratakip.local";
    public const string DisplayName = "DESİS Aktarım";
}

/// <summary>
/// Aktarımı yapan kullanıcının gerçek Id'sini taşır. Id bootstrap'tan sonra atanır; atanmadan okunursa hata verir.
/// </summary>
public sealed class ToolActor
{
    private string? _id;

    public bool IsSet => _id != null;

    public string Id => _id
        ?? throw new InvalidOperationException("Aktarım kullanıcısı henüz hazırlanmadı (DesisToolSetup.PrepareAsync çağrılmalı).");

    public void Set(string id)
    {
        if (string.IsNullOrWhiteSpace(id))
            throw new ArgumentException("Kullanıcı Id'si boş olamaz.", nameof(id));
        if (_id != null && _id != id)
            throw new InvalidOperationException("Aktarım kullanıcısı zaten farklı bir Id ile atanmış.");
        _id = id;
    }
}

public sealed class DesisActorBootstrap(UserManager<ApplicationUser> userManager, ToolActor actor)
{
    public async Task<string> EnsureAsync()
    {
        var user = await userManager.FindByNameAsync(DesisActorConstants.UserName);
        if (user == null)
        {
            var id = Guid.NewGuid().ToString();
            actor.Set(id);
            user = new ApplicationUser
            {
                Id = id,
                UserName = DesisActorConstants.UserName,
                Email = DesisActorConstants.Email,
                AdSoyad = DesisActorConstants.DisplayName,
                EmailConfirmed = true,
                IsActive = true,
                UserType = UserType.Internal,
                HasAccessToAllSpaces = true
            };
            Ensure(await userManager.CreateAsync(user), "oluşturulamadı");
            return user.Id;
        }

        if (user.UserType != UserType.Internal)
            throw new InvalidOperationException("DESİS Aktarım kullanıcısı iç kullanıcı olmalıdır.");

        actor.Set(user.Id);

        if (!user.IsActive || !user.HasAccessToAllSpaces)
        {
            user.IsActive = true;
            user.HasAccessToAllSpaces = true;
            Ensure(await userManager.UpdateAsync(user), "güncellenemedi");
        }

        return user.Id;
    }

    private static void Ensure(IdentityResult result, string action)
    {
        if (!result.Succeeded)
            throw new InvalidOperationException(
                $"DESİS Aktarım kullanıcısı {action}: {string.Join(", ", result.Errors.Select(e => e.Description))}");
    }
}
