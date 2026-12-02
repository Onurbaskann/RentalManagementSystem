using KiraTakip.Models.Enums;
using System.ComponentModel.DataAnnotations.Schema;

namespace KiraTakip.Models.Entities;

[Table("TahakkukKalemDetaylari")]
public class ChargeLineItemDetail : BaseEntity
{
    [Column("TahakkukKalemId")]
    public int ChargeLineItemId { get; set; }

    [Column("SozlesmeAlanId")]
    public int LeaseAreaId { get; set; }

    [Column("SozlesmeTarifeId")]
    public int? LeaseRateId { get; set; }

    [Column("HesaplamaYontemi")]
    public CalculationMethod CalculationMethod { get; set; }

    [Column("BirimDeger")]
    public decimal UnitValue { get; set; }

    [Column("Carpan")]
    public decimal Multiplier { get; set; }

    [Column("KdvOrani")]
    public decimal KdvRate { get; set; }

    [Column("Tutar")]
    public decimal Amount { get; set; }

    [Column("KdvTutari")]
    public decimal KdvAmount { get; set; }

    public ChargeLineItem ChargeLineItem { get; set; } = null!;
    public LeaseArea LeaseArea { get; set; } = null!;
    public LeaseRate? LeaseRate { get; set; }
}
