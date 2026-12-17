using EnterpriseAdmin.Api.Modules.Organization.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace EnterpriseAdmin.Api.Modules.Organization.Persistence;

internal sealed class PositionConfiguration : IEntityTypeConfiguration<Position>
{
    public void Configure(EntityTypeBuilder<Position> entity)
    {
        entity.ToTable("positions");
        entity.HasKey(p => p.Id);
        entity.Property(p => p.Code).HasMaxLength(50).IsRequired();
        entity.Property(p => p.Name).HasMaxLength(100).IsRequired();
        entity.Property(p => p.Description).HasMaxLength(300);
        entity.Property(p => p.Category).HasMaxLength(64);
        entity.HasIndex(p => p.Code).IsUnique();
        entity.HasIndex(p => p.Category);
        entity.HasIndex(p => p.CreatedAtUtc);
        entity.HasOne(p => p.Department)
            .WithMany()
            .HasForeignKey(p => p.DepartmentId)
            .OnDelete(DeleteBehavior.Restrict);
        entity.HasIndex(p => new { p.DepartmentId, p.SortOrder });
        entity.HasIndex(p => new { p.DepartmentId, p.IsActive });
    }
}
