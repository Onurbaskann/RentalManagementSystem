using KiraTakip.Data.Configurations;
using KiraTakip.Models;
using KiraTakip.Models.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace KiraTakip.Data.Configurations.Pricing;

internal sealed class LeaseRateConfiguration : IEntityTypeConfiguration<LeaseRate>
{
    public void Configure(EntityTypeBuilder<LeaseRate> entity)
    {
        entity.Property(r => r.UnitValue).HasPrecision(18, 4);
        entity.Property(r => r.KdvRate).HasPrecision(5, 2);
        entity.Property(r => r.EffectiveFrom).HasColumnType("date");
        entity.Property(r => r.Source).HasComment(EnumComment.For<LeaseRateSource>());
        entity.HasIndex(r => new { r.LeaseAreaId, r.ChargeTypeId, r.EffectiveFrom })
              .IsUnique()
              .HasDatabaseName("UX_SozlesmeTarifeler_AlanBorcGecerlilik")
              .HasFilter("[IsDeleted] = 0");
        entity.ToTable(t =>
        {
            t.HasCheckConstraint("CK_SozlesmeTarifeler_Degerler", "([BirimDeger] IS NULL OR [BirimDeger] >= 0) AND ([KdvOrani] IS NULL OR [KdvOrani] BETWEEN 0 AND 100)");
            t.HasCheckConstraint("CK_SozlesmeTarifeler_GecerlilikAyBasi", "DAY([GecerlilikBaslangici]) = 1");
            t.HasCheckConstraint("CK_SozlesmeTarifeler_Kaynak",
                "([KaynakTipi] = 1 AND [KaynakAlanId] IS NULL AND [KaynakAlanTarifeId] IS NULL AND [KaynakGenelTarifeId] IS NULL AND [HesaplamaYontemi] IS NOT NULL AND [BirimDeger] IS NOT NULL AND [KdvOrani] IS NOT NULL)" +
                " OR ([KaynakTipi] = 2 AND [KaynakAlanId] IS NOT NULL AND [KaynakAlanTarifeId] IS NOT NULL AND [KaynakGenelTarifeId] IS NULL AND [HesaplamaYontemi] IS NOT NULL AND [BirimDeger] IS NOT NULL AND [KdvOrani] IS NOT NULL)" +
                " OR ([KaynakTipi] = 3 AND [KaynakGenelTarifeId] IS NOT NULL AND [KaynakAlanId] IS NULL AND [KaynakAlanTarifeId] IS NULL AND [HesaplamaYontemi] IS NOT NULL AND [BirimDeger] IS NOT NULL AND [KdvOrani] IS NOT NULL)" +
                " OR ([KaynakTipi] = 4 AND [HesaplamaYontemi] IS NULL AND [BirimDeger] IS NULL AND [KdvOrani] IS NULL AND [KaynakAlanId] IS NULL AND [KaynakAlanTarifeId] IS NULL AND [KaynakGenelTarifeId] IS NULL)");
        });
        entity.HasOne(r => r.Lease)
              .WithMany(s => s.LeaseRates)
              .OnDelete(DeleteBehavior.Cascade);
        entity.HasOne(r => r.LeaseArea)
              .WithMany()
              .HasForeignKey(r => r.LeaseAreaId)
              .OnDelete(DeleteBehavior.Restrict);
        entity.HasOne(r => r.ChargeType)
              .WithMany()
              .OnDelete(DeleteBehavior.Restrict);
        entity.HasOne(r => r.TenantCategory)
              .WithMany()
              .HasForeignKey(r => r.TenantCategoryId)
              .OnDelete(DeleteBehavior.Restrict);
        entity.HasOne(r => r.SourceSpace)
              .WithMany()
              .HasForeignKey(r => r.SourceSpaceId)
              .OnDelete(DeleteBehavior.Restrict);
        entity.HasOne(r => r.SourceSpaceRate)
              .WithMany()
              .HasForeignKey(r => r.SourceSpaceRateId)
              .OnDelete(DeleteBehavior.Restrict);
        entity.HasOne(r => r.SourceRateSchedule)
              .WithMany()
              .HasForeignKey(r => r.SourceRateScheduleId)
              .OnDelete(DeleteBehavior.Restrict);
    }
}
