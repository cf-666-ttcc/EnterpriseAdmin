using EnterpriseAdmin.Api.Modules.Permissions.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace EnterpriseAdmin.Api.Modules.Permissions.Persistence;

internal sealed class RoleMenuConfiguration : IEntityTypeConfiguration<RoleMenu>
{
    public void Configure(EntityTypeBuilder<RoleMenu> entity)
    {
        entity.ToTable("role_menus");
        entity.HasKey(rm => rm.Id);
        entity.HasIndex(rm => new { rm.RoleId, rm.MenuItemId }).IsUnique();
        entity.HasIndex(rm => rm.MenuItemId);
        entity.HasOne(rm => rm.Role)
            .WithMany(r => r.RoleMenus)
            .HasForeignKey(rm => rm.RoleId)
            .OnDelete(DeleteBehavior.Cascade);
        entity.HasOne(rm => rm.MenuItem)
            .WithMany(m => m.RoleMenus)
            .HasForeignKey(rm => rm.MenuItemId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
