using EnterpriseAdmin.Api.Common.Persistence;
using EnterpriseAdmin.Api.Modules.Assets.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace EnterpriseAdmin.Api.Modules.Assets.Persistence;

internal sealed class AssetItemConfiguration : IEntityTypeConfiguration<AssetItem>
{
    public void Configure(EntityTypeBuilder<AssetItem> entity)
    {
        entity.ToTable("assets");
        entity.HasKey(a => a.Id);
        entity.Property(a => a.AssetCode).HasMaxLength(50).IsRequired();
        entity.Property(a => a.Name).HasMaxLength(120).IsRequired();
        entity.Property(a => a.Category).HasMaxLength(60).IsRequired();
        entity.Property(a => a.Notes).HasMaxLength(500);
        entity.Property(a => a.RowVersion).IsConcurrencyToken();
        entity.Property(a => a.IsDeleted).HasDefaultValue(false);
        entity.HasQueryFilter(QueryFilterNames.SoftDelete, a => !a.IsDeleted);
        entity.HasIndex(a => a.AssetCode).IsUnique().HasFilter("\"IsDeleted\" = false");
        entity.HasIndex(a => new { a.DepartmentId, a.IsActive, a.UpdatedAtUtc });
        entity.HasIndex(a => a.OwnerUserId);
        entity.HasOne(a => a.Department)
            .WithMany()
            .HasForeignKey(a => a.DepartmentId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
