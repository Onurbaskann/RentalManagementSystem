using KiraTakip.Data.Configurations;
using KiraTakip.Domain.Tenants;
using KiraTakip.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace KiraTakip.Data.Configurations.Catalog;

internal sealed class CategoryConfiguration : IEntityTypeConfiguration<Category>
{
    public void Configure(EntityTypeBuilder<Category> entity)
    {
        entity.Property(k => k.Name).HasMaxLength(CategoryColumnLimits.NameMaxLength);
        entity.Property(k => k.Code).HasMaxLength(CategoryColumnLimits.CodeMaxLength);
        entity.HasIndex(k => new { k.Type, k.Code }).IsUnique();
    }
}
