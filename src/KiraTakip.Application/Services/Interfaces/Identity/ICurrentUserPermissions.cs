namespace KiraTakip.Services.Interfaces.Identity;

/// <summary>
/// Geçerli oturum kullanıcısının bir izne sahip olup olmadığını ekranla aynı yetki kaynağından
/// (rol izinleri, kullanıcı izinleri, süper yönetici) söyler. Servisler izin bilgisini DTO'dan değil buradan okur.
/// </summary>
public interface ICurrentUserPermissions
{
    Task<bool> HasPermissionAsync(string permission, CancellationToken cancellationToken = default);
}
