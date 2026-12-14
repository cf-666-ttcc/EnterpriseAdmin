using EnterpriseAdmin.Api.Modules.Organization.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace EnterpriseAdmin.Api.Modules.Organization.Persistence;

internal sealed class DepartmentConfiguration : IEntityTypeConfiguration<Department>
{
    public void Configure(EntityTypeBuilder<Department> entity)
    {
        entity.ToTable("departments");
        entity.HasKey(d => d.Id);
        entity.Property(d => d.Name).HasMaxLength(100).IsRequired();
        entity.Property(d => d.Code).HasMaxLength(50).IsRequired();
        entity.HasIndex(d => d.Code).IsUnique();
        entity.HasOne(d => d.Parent)
            .WithMany(d => d.Children)
            .HasForeignKey(d => d.ParentId)
            .OnDelete(DeleteBehavior.Restrict);
        entity.HasIndex(d => new { d.ParentId, d.SortOrder });
    }
}
