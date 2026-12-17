using KiraTakip.Data.Seeding;
using KiraTakip.Domain.Documents;
using KiraTakip.Models.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace KiraTakip.Data.Configurations.Documents;

internal sealed class DocumentTypeConfiguration : IEntityTypeConfiguration<DocumentType>
{
    public void Configure(EntityTypeBuilder<DocumentType> entity)
    {
        entity.Property(b => b.Code).HasMaxLength(DocumentTypeInputRules.CodeMaxLength).IsRequired();
        entity.HasIndex(b => b.Code).IsUnique();
        entity.Property(b => b.Name).HasMaxLength(DocumentTypeInputRules.NameMaxLength).IsRequired();
        entity.Property(b => b.Description).HasMaxLength(DocumentTypeInputRules.DescriptionMaxLength);
        entity.Property(b => b.AllowedExtensions).HasMaxLength(DocumentTypeInputRules.AllowedExtensionsMaxLength);
        entity.Property(b => b.TargetEntity).HasComment(EnumComment.For<DocumentOwnerType>());
        entity.Property(b => b.ApplicableTenantType)
              .IsRequired()
              .HasDefaultValue(DocumentTenantScope.Hepsi)
              .HasComment(EnumComment.For<DocumentTenantScope>());
        entity.HasOne(b => b.TemplateDocument)
              .WithMany()
              .HasForeignKey(b => b.TemplateDocumentId)
              .OnDelete(DeleteBehavior.SetNull);

        entity.HasData(SystemSeedData.DocumentTypes);
    }
}
