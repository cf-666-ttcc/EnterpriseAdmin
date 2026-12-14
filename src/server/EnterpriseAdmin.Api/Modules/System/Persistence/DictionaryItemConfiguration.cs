using EnterpriseAdmin.Api.Modules.System.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace EnterpriseAdmin.Api.Modules.System.Persistence;

internal sealed class DictionaryItemConfiguration : IEntityTypeConfiguration<DictionaryItem>
{
    public void Configure(EntityTypeBuilder<DictionaryItem> entity)
    {
        entity.ToTable("dictionary_items");
        entity.HasKey(i => i.Id);
        entity.Property(i => i.Value).HasMaxLength(64).IsRequired();
        entity.Property(i => i.Label).HasMaxLength(100).IsRequired();
        entity.HasIndex(i => new { i.DictionaryTypeId, i.Value }).IsUnique();
        entity.HasOne(i => i.DictionaryType)
            .WithMany(t => t.Items)
            .HasForeignKey(i => i.DictionaryTypeId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
