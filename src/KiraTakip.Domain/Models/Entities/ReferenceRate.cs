using KiraTakip.Models.Enums;
using System.ComponentModel.DataAnnotations.Schema;

namespace KiraTakip.Models.Entities;

[Table("Oranlar")]
public class ReferenceRate : BaseEntity
{
    [Column("OranTuru")]
    public ReferenceRateType RateType { get; set; }

    [Column("Yil")]
    public int? Year { get; set; }

    [Column("Ay")]
    public int? Month { get; set; }

    [Column("Deger")]
    public decimal Value { get; set; }
}
