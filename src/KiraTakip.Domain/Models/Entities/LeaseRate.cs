using KiraTakip.Models.Enums;
using System.ComponentModel.DataAnnotations.Schema;

namespace KiraTakip.Models.Entities;

[Table("SozlesmeTarifeler")]
public class LeaseRate : BaseEntity
{
    [Column("SozlesmeId")]
    public int LeaseId { get; set; }

    [Column("SozlesmeAlanId")]
    public int LeaseAreaId { get; set; }

    [Column("BorcTipiId")]
    public int ChargeTypeId { get; set; }

    [Column("GecerlilikBaslangici")]
    public DateTime EffectiveFrom { get; set; }

    [Column("KiraciKategoriId")]
    public int TenantCategoryId { get; set; }

    [Column("KaynakTipi")]
    public LeaseRateSource Source { get; set; } = LeaseRateSource.LeaseSpecific;

    [Column("KaynakAlanId")]
    public int? SourceSpaceId { get; set; }

    [Column("KaynakAlanTarifeId")]
    public int? SourceSpaceRateId { get; set; }

    [Column("KaynakGenelTarifeId")]
    public int? SourceRateScheduleId { get; set; }

    [Column("DondurmaTarihi")]
    public DateTime? FrozenAt { get; set; }

    [Column("HesaplamaYontemi")]
    public CalculationMethod? CalculationMethod { get; set; }

    [Column("BirimDeger")]
    public decimal? UnitValue { get; set; }

    [Column("KdvOrani")]
    public decimal? KdvRate { get; set; }

    public Lease Lease { get; set; } = null!;
    public LeaseArea LeaseArea { get; set; } = null!;
    public ChargeType ChargeType { get; set; } = null!;
    public Category TenantCategory { get; set; } = null!;
    public Space? SourceSpace { get; set; }
    public SpaceRate? SourceSpaceRate { get; set; }
    public RateSchedule? SourceRateSchedule { get; set; }
}
