using KiraTakip.Models.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace KiraTakip.Data.Configurations.Pricing;

internal sealed class ReferenceRateConfiguration : IEntityTypeConfiguration<ReferenceRate>
{
    public void Configure(EntityTypeBuilder<ReferenceRate> entity)
    {
        entity.Property(r => r.RateType).HasComment(EnumComment.For<ReferenceRateType>());
        entity.Property(r => r.Year).HasComment("TÜFE oranının yılı; KDV için boş.");
        entity.Property(r => r.Month).HasComment("TÜFE oranının ayı (1-12); KDV için boş.");
        entity.Property(r => r.Value).HasPrecision(9, 4).HasComment("Oran değeri; KDV için yüzde (0-100).");
        entity.HasIndex(r => new { r.RateType, r.Year, r.Month })
              .IsUnique()
              .HasDatabaseName("UX_Oranlar_Tur_Yil_Ay")
              .HasFilter("[IsDeleted] = 0");
        entity.HasIndex(r => r.RateType)
              .IsUnique()
              .HasDatabaseName("UX_Oranlar_Kdv")
              .HasFilter("[OranTuru] = 1 AND [IsDeleted] = 0");
        entity.ToTable(t =>
        {
            t.HasCheckConstraint("CK_Oranlar_Kdv", "[OranTuru] <> 1 OR ([Yil] IS NULL AND [Ay] IS NULL AND [Deger] >= 0 AND [Deger] <= 100)");
            t.HasCheckConstraint("CK_Oranlar_Tufe", "[OranTuru] <> 2 OR ([Yil] IS NOT NULL AND [Ay] IS NOT NULL AND [Ay] >= 1 AND [Ay] <= 12)");
        });
    }
}
