using EnterpriseAdmin.Api.Modules.Permissions.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace EnterpriseAdmin.Api.Modules.Permissions.Persistence;

internal sealed class MenuItemConfiguration : IEntityTypeConfiguration<MenuItem>
{
    public void Configure(EntityTypeBuilder<MenuItem> entity)
    {
        entity.ToTable("menus");
        entity.HasKey(m => m.Id);
        entity.Property(m => m.Code).HasMaxLength(100).IsRequired();
        entity.Property(m => m.Title).HasMaxLength(100).IsRequired();
        entity.Property(m => m.Path).HasMaxLength(200);
        entity.Property(m => m.ComponentKey).HasMaxLength(100);
        entity.Property(m => m.Icon).HasMaxLength(64);
        entity.Property(m => m.PermissionCode).HasMaxLength(100);
        entity.Property(m => m.RowVersion).IsConcurrencyToken();
        entity.HasIndex(m => m.Code).IsUnique();
        entity.HasIndex(m => new { m.ParentId, m.SortOrder });
        entity.HasIndex(m => m.PermissionCode);
        entity.HasIndex(m => m.IsActive);
        entity.HasOne(m => m.Parent)
            .WithMany(m => m.Children)
            .HasForeignKey(m => m.ParentId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
