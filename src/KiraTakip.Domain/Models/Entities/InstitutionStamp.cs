using System.ComponentModel.DataAnnotations.Schema;

namespace KiraTakip.Models.Entities;

// Veritabanının hangi kuruma ait olduğunu tutan tek satır. BaseEntity'den türemez: soft-delete filtresi damgayı gizleyebilirdi.
[Table("KurumDamgasi")]
public class InstitutionStamp
{
    public int Id { get; set; }

    [Column("KurumKodu")]
    public string InstitutionCode { get; set; } = string.Empty;
}
