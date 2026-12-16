using EnterpriseAdmin.Api.Modules.Jobs.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace EnterpriseAdmin.Api.Modules.Jobs.Persistence;

internal sealed class StoredFileConfiguration : IEntityTypeConfiguration<StoredFile>
{
    public void Configure(EntityTypeBuilder<StoredFile> entity)
    {
        entity.ToTable("files");
        entity.HasKey(f => f.Id);
        entity.Property(f => f.StorageKey).HasMaxLength(256).IsRequired();
        entity.Property(f => f.OriginalFileName).HasMaxLength(256).IsRequired();
        entity.Property(f => f.ContentType).HasMaxLength(128).IsRequired();
        entity.Property(f => f.Purpose).HasMaxLength(64).HasDefaultValue("general").IsRequired();
        entity.Property(f => f.Status).HasMaxLength(32).IsRequired();
        entity.HasIndex(f => f.StorageKey).IsUnique();
        entity.HasIndex(f => f.OwnerId);
        entity.HasIndex(f => new { f.OwnerId, f.Status, f.CreatedAtUtc });
        entity.HasIndex(f => new { f.Status, f.ExpiresAtUtc });
    }
}
