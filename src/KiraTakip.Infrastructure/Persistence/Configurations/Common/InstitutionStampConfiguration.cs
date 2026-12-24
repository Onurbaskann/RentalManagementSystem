using KiraTakip.Models.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace KiraTakip.Data.Configurations.Common;

internal sealed class InstitutionStampConfiguration : IEntityTypeConfiguration<InstitutionStamp>
{
    public void Configure(EntityTypeBuilder<InstitutionStamp> entity)
    {
        entity.Property(stamp => stamp.Id).ValueGeneratedNever();
        entity.Property(stamp => stamp.InstitutionCode).HasMaxLength(50).IsRequired();
        entity.ToTable(table => table.HasCheckConstraint("CK_KurumDamgasi_TekSatir", "[Id] = 1"));
    }
}
