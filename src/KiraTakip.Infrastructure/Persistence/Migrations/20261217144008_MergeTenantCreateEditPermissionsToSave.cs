using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace KiraTakip.Migrations
{
    /// <summary>
    /// Kiracı oluşturma ve düzenleme tek Save izninde birleşir: rolde veya kullanıcıda Create ya da Edit
    /// olanlara Save verilir (çift kayıt oluşmaz), eski kayıtlar silinir. İzin adları burada sabit metindir
    /// çünkü migration o anki adları taşır.
    /// </summary>
    public partial class MergeTenantCreateEditPermissionsToSave : Migration
    {
        private const string Create = "Internal.Tenant.Create";
        private const string Edit = "Internal.Tenant.Edit";
        private const string Save = "Internal.Tenant.Save";

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
            => Replace(migrationBuilder, [Create, Edit], [Save]);

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
            => Replace(migrationBuilder, [Save], [Create, Edit]);

        private static void Replace(MigrationBuilder migrationBuilder, string[] from, string[] to)
        {
            var fromList = string.Join(", ", from.Select(name => $"N'{name}'"));

            foreach (var target in to)
            {
                migrationBuilder.Sql($@"
INSERT INTO RolYetkileri (RolId, Permission)
SELECT DISTINCT r.RolId, N'{target}'
FROM RolYetkileri r
WHERE r.Permission IN ({fromList})
  AND NOT EXISTS (SELECT 1 FROM RolYetkileri x WHERE x.RolId = r.RolId AND x.Permission = N'{target}');

INSERT INTO KullaniciYetkileri (CreatedAt, CreatedBy, Aktif, IsDeleted, Permission, UpdatedAt, UpdatedBy, UserId)
SELECT CONVERT(datetime2, SYSDATETIMEOFFSET() AT TIME ZONE 'Turkey Standard Time'), N'System', CAST(MAX(CAST(k.Aktif AS int)) AS bit), CAST(MIN(CAST(k.IsDeleted AS int)) AS bit), N'{target}', NULL, NULL, k.UserId
FROM KullaniciYetkileri k
WHERE k.Permission IN ({fromList})
  AND NOT EXISTS (SELECT 1 FROM KullaniciYetkileri x WHERE x.UserId = k.UserId AND x.Permission = N'{target}')
GROUP BY k.UserId;");
            }

            var removeList = string.Join(", ", from.Where(name => !to.Contains(name)).Select(name => $"N'{name}'"));
            migrationBuilder.Sql($@"
DELETE FROM RolYetkileri WHERE Permission IN ({removeList});
DELETE FROM KullaniciYetkileri WHERE Permission IN ({removeList});");
        }
    }
}
