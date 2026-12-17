using EnterpriseAdmin.Api.Modules.System.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace EnterpriseAdmin.Api.Modules.System.Persistence;

internal sealed class SettingRevisionConfiguration : IEntityTypeConfiguration<SettingRevision>
{
    public void Configure(EntityTypeBuilder<SettingRevision> entity)
    {
        entity.ToTable("setting_revisions");
        entity.HasKey(r => r.Id);
        entity.Property(r => r.Group).HasMaxLength(64).IsRequired();
        entity.Property(r => r.VersionNumber).IsRequired();
        entity.Property(r => r.ValuesJson).HasColumnType("jsonb").IsRequired();
        entity.Property(r => r.DiffJson).HasColumnType("jsonb").IsRequired();
        entity.Property(r => r.Reason).HasMaxLength(500).IsRequired();
        entity.Property(r => r.ActorName).HasMaxLength(100).IsRequired();
        entity.Property(r => r.TraceId).HasMaxLength(128);

        // Hard DB-level optimistic concurrency guarantee per setting group.
        entity.HasIndex(r => new { r.Group, r.VersionNumber }).IsUnique();
        entity.HasIndex(r => new { r.Group, r.CreatedAtUtc, r.Id });
        entity.HasIndex(r => new { r.CreatedAtUtc, r.Id });
    }
}
