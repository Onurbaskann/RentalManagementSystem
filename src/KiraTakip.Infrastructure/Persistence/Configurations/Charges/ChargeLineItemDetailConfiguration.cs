using KiraTakip.Models.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace KiraTakip.Data.Configurations.Charges;

internal sealed class ChargeLineItemDetailConfiguration : IEntityTypeConfiguration<ChargeLineItemDetail>
{
    public void Configure(EntityTypeBuilder<ChargeLineItemDetail> entity)
    {
        entity.Property(d => d.CalculationMethod).HasComment(EnumComment.For<CalculationMethod>());
        entity.Property(d => d.UnitValue).HasPrecision(18, 4);
        entity.Property(d => d.Multiplier).HasPrecision(18, 4);
        entity.Property(d => d.KdvRate).HasPrecision(5, 2);
        entity.Property(d => d.Amount).HasPrecision(18, 2);
        entity.Property(d => d.KdvAmount).HasPrecision(18, 2);
        entity.HasOne(d => d.ChargeLineItem)
              .WithMany(k => k.Details)
              .HasForeignKey(d => d.ChargeLineItemId)
              .OnDelete(DeleteBehavior.Cascade);
        entity.HasOne(d => d.LeaseArea)
              .WithMany()
              .HasForeignKey(d => d.LeaseAreaId)
              .OnDelete(DeleteBehavior.Restrict);
        entity.HasOne(d => d.LeaseRate)
              .WithMany()
              .HasForeignKey(d => d.LeaseRateId)
              .OnDelete(DeleteBehavior.Restrict);
        entity.HasIndex(d => new { d.ChargeLineItemId, d.LeaseAreaId })
              .IsUnique()
              .HasDatabaseName("UX_TahakkukKalemDetaylari_KalemAlan")
              .HasFilter("[IsDeleted] = 0");
        entity.ToTable(t =>
        {
            t.HasCheckConstraint("CK_TahakkukKalemDetaylari_Tutarlar_Pozitif", "[Tutar] >= 0 AND [KdvTutari] >= 0");
            t.HasCheckConstraint("CK_TahakkukKalemDetaylari_KdvOrani", "[KdvOrani] BETWEEN 0 AND 100");
        });
    }
}
