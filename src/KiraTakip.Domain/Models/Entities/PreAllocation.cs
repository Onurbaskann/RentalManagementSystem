using KiraTakip.Models.Enums;
using System.ComponentModel.DataAnnotations.Schema;

namespace KiraTakip.Models.Entities;

[Table("OnTahsisler")]
public class PreAllocation : BaseEntity
{
    [Column("AlanId")]
    public int SpaceId { get; set; }

    [Column("KiraciId")]
    public int TenantId { get; set; }

    [Column("BaslangicTarihi", TypeName = "date")]
    public DateTime StartDate { get; set; }

    [Column("BitisTarihi", TypeName = "date")]
    public DateTime EndDate { get; set; }

    [Column("TahsisBitis")]
    public DateTime HoldUntil { get; set; }

    [Column("Durum")]
    public PreAllocationStatus Status { get; set; } = PreAllocationStatus.Active;

    [Column("SozlesmeId")]
    public int? LeaseId { get; set; }

    [Column("DurumNedeni")]
    public string? StatusReason { get; set; }

    [Column("DurumTarihi")]
    public DateTime? StatusChangedAt { get; set; }

    [Column("DurumDegistiren")]
    public string? StatusChangedBy { get; set; }

    public Space Space { get; set; } = null!;
    public Tenant Tenant { get; set; } = null!;
    public Lease? Lease { get; set; }
}
