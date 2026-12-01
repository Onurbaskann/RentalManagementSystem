using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace KiraTakip.Migrations
{
    /// <summary>
    /// Her write endpoint kendi iznini alır: dört izin endpoint adıyla yeniden adlandırılır, kullanıcı
    /// pasifleştirme için User.Edit sahiplerine User.ToggleActive eklenir. Canlıdaki rol ve kullanıcı
    /// izinleri korunur; izin adları burada sabit metindir çünkü migration o anki adları taşır.
    /// </summary>
    public partial class RenameEndpointPermissions : Migration
    {
        private static readonly (string Old, string New)[] Renames =
        [
            ("Internal.PaymentRouting.Create", "Internal.PaymentRouting.Save"),
            ("Internal.PaymentRouting.Edit", "Internal.PaymentRouting.Deactivate"),
            ("Internal.RateSchedule.Create", "Internal.RateSchedule.AddYear"),
            ("Tenant.System.User.Deactivate", "Tenant.System.User.ToggleStatus"),
        ];

        private const string UserEdit = "System.User.Edit";
        private const string UserToggleActive = "System.User.ToggleActive";

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            foreach (var (oldName, newName) in Renames)
                Rename(migrationBuilder, oldName, newName);

            migrationBuilder.Sql($@"
INSERT INTO RolYetkileri (RolId, Permission)
SELECT r.RolId, N'{UserToggleActive}'
FROM RolYetkileri r
WHERE r.Permission = N'{UserEdit}'
  AND NOT EXISTS (SELECT 1 FROM RolYetkileri x WHERE x.RolId = r.RolId AND x.Permission = N'{UserToggleActive}');

INSERT INTO KullaniciYetkileri (CreatedAt, CreatedBy, Aktif, IsDeleted, Permission, UpdatedAt, UpdatedBy, UserId)
SELECT SYSUTCDATETIME(), N'System', k.Aktif, k.IsDeleted, N'{UserToggleActive}', NULL, NULL, k.UserId
FROM KullaniciYetkileri k
WHERE k.Permission = N'{UserEdit}'
  AND NOT EXISTS (SELECT 1 FROM KullaniciYetkileri x WHERE x.UserId = k.UserId AND x.Permission = N'{UserToggleActive}');");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql($@"
DELETE FROM RolYetkileri WHERE Permission = N'{UserToggleActive}';
DELETE FROM KullaniciYetkileri WHERE Permission = N'{UserToggleActive}';");

            foreach (var (oldName, newName) in Renames)
                Rename(migrationBuilder, newName, oldName);
        }

        private static void Rename(MigrationBuilder migrationBuilder, string from, string to)
            => migrationBuilder.Sql($@"
DELETE r FROM RolYetkileri r
WHERE r.Permission = N'{from}'
  AND EXISTS (SELECT 1 FROM RolYetkileri x WHERE x.RolId = r.RolId AND x.Permission = N'{to}');
UPDATE RolYetkileri SET Permission = N'{to}' WHERE Permission = N'{from}';

DELETE k FROM KullaniciYetkileri k
WHERE k.Permission = N'{from}'
  AND EXISTS (SELECT 1 FROM KullaniciYetkileri x WHERE x.UserId = k.UserId AND x.Permission = N'{to}');
UPDATE KullaniciYetkileri SET Permission = N'{to}' WHERE Permission = N'{from}';");
    }
}
