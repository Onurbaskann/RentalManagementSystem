using KiraTakip.Models.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace KiraTakip.Data.Configurations.Leases;

internal sealed class LeaseConfiguration : IEntityTypeConfiguration<Lease>
{
    public void Configure(EntityTypeBuilder<Lease> entity)
    {
        entity.HasOne(s => s.LeaseGroup).WithMany(g => g.Leases)
              .HasForeignKey(s => s.LeaseGroupId).OnDelete(DeleteBehavior.Restrict);
        entity.Property(s => s.LeaseNo).HasMaxLength(20);
        entity.HasIndex(s => s.LeaseNo)
              .IsUnique()
              .HasDatabaseName("UX_Sozlesmeler_SozlesmeNo_Silinmemis")
              .HasFilter("[IsDeleted] = 0");
        entity.Property(s => s.Status).HasComment(EnumComment.For<LeaseStatus>());
        entity.Property(s => s.BillingPeriod)
              .HasDefaultValue(BillingPeriod.Monthly)
              .HasComment(EnumComment.For<BillingPeriod>());
        entity.Property(s => s.IsTufeIncreaseEnabled).HasDefaultValue(false);
        entity.Property(s => s.PerformanceBondAmount).HasPrecision(18, 2);
        entity.HasOne(s => s.Tenant)
              .WithMany()
              .OnDelete(DeleteBehavior.Restrict);
        entity.HasIndex(s => s.TenantId)
              .HasDatabaseName("IX_Sozlesmeler_KiraciId_Aktif")
              .HasFilter("[IsDeleted] = 0");
        entity.ToTable(t =>
        {
            t.HasCheckConstraint("CK_Sozlesmeler_TarihSirasi", "[BitisTarihi] > [BaslangicTarihi]");
            t.HasCheckConstraint("CK_Sozlesmeler_OdemeEkSuresiGun", "[OdemeEkSuresiGun] BETWEEN 0 AND 30");
            t.HasCheckConstraint("CK_Sozlesmeler_FaturalamaDonemi", "[FaturalamaDonemi] IN (1,3,12)");
        });
    }
}
