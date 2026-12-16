using EnterpriseAdmin.Api.Modules.Organization.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace EnterpriseAdmin.Api.Modules.Organization.Persistence;

internal sealed class UserAssignmentHistoryConfiguration : IEntityTypeConfiguration<UserAssignmentHistory>
{
    public void Configure(EntityTypeBuilder<UserAssignmentHistory> entity)
    {
        entity.ToTable("user_assignment_history");
        entity.HasKey(h => h.Id);
        entity.Property(h => h.FromDepartmentName).HasMaxLength(100);
        entity.Property(h => h.ToDepartmentName).HasMaxLength(100);
        entity.Property(h => h.FromPositionName).HasMaxLength(100);
        entity.Property(h => h.ToPositionName).HasMaxLength(100);
        entity.Property(h => h.Reason).HasMaxLength(500);
        entity.Property(h => h.OperatorName).HasMaxLength(100).IsRequired();
        entity.HasIndex(h => new { h.UserId, h.CreatedAtUtc });
        entity.HasIndex(h => h.BatchId);
    }
}
