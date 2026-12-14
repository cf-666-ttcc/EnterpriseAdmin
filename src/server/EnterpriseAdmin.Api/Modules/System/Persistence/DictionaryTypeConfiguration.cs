using EnterpriseAdmin.Api.Modules.System.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace EnterpriseAdmin.Api.Modules.System.Persistence;

internal sealed class DictionaryTypeConfiguration : IEntityTypeConfiguration<DictionaryType>
{
    public void Configure(EntityTypeBuilder<DictionaryType> entity)
    {
        entity.ToTable("dictionary_types");
        entity.HasKey(d => d.Id);
        entity.Property(d => d.Code).HasMaxLength(64).IsRequired();
        entity.Property(d => d.Name).HasMaxLength(100).IsRequired();
        entity.Property(d => d.Description).HasMaxLength(300);
        entity.HasIndex(d => d.Code).IsUnique();
    }
}
