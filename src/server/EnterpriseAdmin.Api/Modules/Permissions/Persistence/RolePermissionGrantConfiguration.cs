using EnterpriseAdmin.Api.Modules.Permissions.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace EnterpriseAdmin.Api.Modules.Permissions.Persistence;

internal sealed class RolePermissionGrantConfiguration : IEntityTypeConfiguration<RolePermissionGrant>
{
    public void Configure(EntityTypeBuilder<RolePermissionGrant> entity)
    {
        entity.ToTable("role_permission_scopes");
        entity.HasKey(g => g.Id);
        entity.Property(g => g.PermissionCode).HasMaxLength(100).IsRequired();
        entity.Property(g => g.SpecificDepartmentIdsJson).HasMaxLength(4000);
        entity.HasIndex(g => new { g.RoleId, g.PermissionCode }).IsUnique();
        entity.HasIndex(g => g.PermissionCode);
        entity.HasOne(g => g.Role)
            .WithMany(r => r.PermissionGrants)
            .HasForeignKey(g => g.RoleId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
