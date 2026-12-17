using KiraTakip.Data.Configurations;
using KiraTakip.Domain.Tenants;
using KiraTakip.Models;
using KiraTakip.Models.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace KiraTakip.Data.Configurations.Properties;

internal sealed class TenantConfiguration : IEntityTypeConfiguration<Tenant>
{
    public void Configure(EntityTypeBuilder<Tenant> entity)
    {
        entity.Property(k => k.Type)
              .IsRequired()
              .HasDefaultValue(TenantType.Tuzel)
              .HasComment(EnumComment.For<TenantType>());
        entity.Property(k => k.TenantNo).HasMaxLength(TenantInputRules.TenantNoMaxLength);
        entity.HasIndex(k => k.TenantNo)
              .IsUnique()
              .HasDatabaseName("UX_Kiraciler_KiraciNo_Silinmemis")
              .HasFilter("[IsDeleted] = 0");
        entity.Property(k => k.Name).HasMaxLength(TenantInputRules.NameMaxLength);
        entity.Property(k => k.Phone).HasMaxLength(TenantInputRules.PhoneMaxLength);
        entity.Property(k => k.Email).HasMaxLength(TenantInputRules.EmailMaxLength);
        entity.Property(k => k.TaxNo).HasMaxLength(20);
        entity.HasIndex(k => k.TaxNo)
              .IsUnique()
              .HasDatabaseName("UX_Kiraciler_VergiNo")
              .HasFilter("[VergiNo] IS NOT NULL AND [VergiNo] <> '' AND [IsDeleted] = 0");
        entity.HasOne(k => k.TenantCategory)
              .WithMany()
              .IsRequired()
              .OnDelete(DeleteBehavior.Restrict);
        entity.HasOne(k => k.Sector)
              .WithMany()
              .OnDelete(DeleteBehavior.ClientSetNull);
    }
}
