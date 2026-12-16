using EnterpriseAdmin.Api.Modules.Jobs.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace EnterpriseAdmin.Api.Modules.Jobs.Persistence;

internal sealed class FileLinkConfiguration : IEntityTypeConfiguration<FileLink>
{
    public void Configure(EntityTypeBuilder<FileLink> entity)
    {
        entity.ToTable("file_links");
        entity.HasKey(l => l.Id);
        entity.Property(l => l.ResourceType).HasMaxLength(64).IsRequired();
        entity.Property(l => l.ResourceId).HasMaxLength(128).IsRequired();
        entity.Property(l => l.Purpose).HasMaxLength(64).IsRequired();
        entity.HasOne(l => l.File)
            .WithMany()
            .HasForeignKey(l => l.FileId)
            .OnDelete(DeleteBehavior.Restrict);
        entity.HasIndex(l => new { l.FileId, l.ResourceType, l.ResourceId, l.Purpose }).IsUnique();
        entity.HasIndex(l => new { l.ResourceType, l.ResourceId, l.Purpose });
    }
}
