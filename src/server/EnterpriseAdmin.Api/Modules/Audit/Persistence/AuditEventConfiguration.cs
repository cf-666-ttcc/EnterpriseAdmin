using EnterpriseAdmin.Api.Modules.Audit.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace EnterpriseAdmin.Api.Modules.Audit.Persistence;

internal sealed class AuditEventConfiguration : IEntityTypeConfiguration<AuditEvent>
{
    public void Configure(EntityTypeBuilder<AuditEvent> entity)
    {
        entity.ToTable("audit_events");
        entity.HasKey(a => a.Id);
        entity.Property(a => a.ActorName).HasMaxLength(100).IsRequired();
        entity.Property(a => a.Action).HasMaxLength(100).IsRequired();
        entity.Property(a => a.ResourceType).HasMaxLength(100).IsRequired();
        entity.Property(a => a.ResourceId).HasMaxLength(100);
        entity.Property(a => a.Outcome).HasMaxLength(32).IsRequired();
        entity.Property(a => a.TraceId).HasMaxLength(128).IsRequired();
        entity.Property(a => a.MetadataJson).HasMaxLength(4000);
        entity.HasIndex(a => new { a.CreatedAtUtc, a.Id });
        entity.HasIndex(a => a.TraceId);
        entity.HasIndex(a => a.Action);
        entity.HasIndex(a => a.ActorId);
        entity.HasIndex(a => new { a.ResourceType, a.ResourceId });
    }
}
