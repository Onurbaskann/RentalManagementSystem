using KiraTakip.Models.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace KiraTakip.Data.Configurations.Spaces;

internal sealed class PreAllocationConfiguration : IEntityTypeConfiguration<PreAllocation>
{
    public void Configure(EntityTypeBuilder<PreAllocation> entity)
    {
        entity.Property(p => p.StatusReason).HasMaxLength(500);
        entity.Property(p => p.StatusChangedBy).HasMaxLength(450);
        entity.Property(p => p.Status).HasComment(EnumComment.For<PreAllocationStatus>());

        entity.HasIndex(p => new { p.SpaceId, p.Status, p.StartDate, p.EndDate })
              .HasDatabaseName("IX_OnTahsisler_Alan_Durum_Tarih")
              .HasFilter("[IsDeleted] = 0");
        entity.HasIndex(p => new { p.TenantId, p.Status })
              .HasDatabaseName("IX_OnTahsisler_Kiraci_Durum")
              .HasFilter("[IsDeleted] = 0");

        entity.ToTable(t =>
        {
            t.HasCheckConstraint("CK_OnTahsisler_Sira", "[BaslangicTarihi] <= [BitisTarihi]");
            t.HasCheckConstraint("CK_OnTahsisler_Sozlesme", "[Durum] <> 2 OR [SozlesmeId] IS NOT NULL");
        });

        entity.HasOne(p => p.Space)
              .WithMany()
              .HasForeignKey(p => p.SpaceId)
              .OnDelete(DeleteBehavior.Restrict);
        entity.HasOne(p => p.Tenant)
              .WithMany()
              .HasForeignKey(p => p.TenantId)
              .OnDelete(DeleteBehavior.Restrict);
        entity.HasOne(p => p.Lease)
              .WithMany()
              .HasForeignKey(p => p.LeaseId)
              .OnDelete(DeleteBehavior.Restrict);
    }
}
