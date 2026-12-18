using EnterpriseAdmin.Api.Modules.Monitoring.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace EnterpriseAdmin.Api.Modules.Monitoring.Persistence;

internal sealed class AlertRuleConfiguration : IEntityTypeConfiguration<AlertRule>
{
    public void Configure(EntityTypeBuilder<AlertRule> entity)
    {
        entity.ToTable("alert_rules");
        entity.HasKey(x => x.Id);

        entity.Property(x => x.RuleKey).HasMaxLength(64).IsRequired();
        entity.Property(x => x.Name).HasMaxLength(120).IsRequired();
        entity.Property(x => x.Description).HasMaxLength(500);
        entity.Property(x => x.Scope).HasMaxLength(64).IsRequired();
        entity.Property(x => x.MetricKey).HasMaxLength(64).IsRequired();
        entity.Property(x => x.ComparisonOperator).HasMaxLength(16).IsRequired();
        entity.Property(x => x.Unit).HasMaxLength(32).IsRequired();
        entity.Property(x => x.Threshold).HasPrecision(18, 4);
        entity.Property(x => x.Severity).HasMaxLength(16).IsRequired();
        entity.Property(x => x.StatusRangeNote).HasMaxLength(300);
        entity.Property(x => x.RowVersion).IsConcurrencyToken();

        entity.HasIndex(x => x.RuleKey).IsUnique();
        entity.HasIndex(x => new { x.IsEnabled, x.MetricKey });
    }
}

internal sealed class AlertIncidentConfiguration : IEntityTypeConfiguration<AlertIncident>
{
    public void Configure(EntityTypeBuilder<AlertIncident> entity)
    {
        entity.ToTable("alert_incidents");
        entity.HasKey(x => x.Id);

        entity.Property(x => x.RuleKey).HasMaxLength(64).IsRequired();
        entity.Property(x => x.RuleName).HasMaxLength(120).IsRequired();
        entity.Property(x => x.Scope).HasMaxLength(64).IsRequired();
        entity.Property(x => x.MetricKey).HasMaxLength(64).IsRequired();
        entity.Property(x => x.Unit).HasMaxLength(32).IsRequired();
        entity.Property(x => x.Severity).HasMaxLength(16).IsRequired();
        entity.Property(x => x.DataSource).HasMaxLength(128).IsRequired();
        entity.Property(x => x.TriggerReason).HasMaxLength(500).IsRequired();
        entity.Property(x => x.TriggerValue).HasPrecision(18, 4);
        entity.Property(x => x.ThresholdSnapshot).HasPrecision(18, 4);
        entity.Property(x => x.ComparisonOperatorSnapshot).HasMaxLength(16).IsRequired();
        entity.Property(x => x.LastObservedValue).HasPrecision(18, 4);
        entity.Property(x => x.AcknowledgedByName).HasMaxLength(100);
        entity.Property(x => x.AcknowledgeNote).HasMaxLength(500);
        entity.Property(x => x.ResolvedReason).HasMaxLength(500);
        entity.Property(x => x.CorrelationTraceId).HasMaxLength(128);
        entity.Property(x => x.RelatedResourceType).HasMaxLength(64);
        entity.Property(x => x.RelatedResourceId).HasMaxLength(128);
        entity.Property(x => x.RelatedJobType).HasMaxLength(64);
        entity.Property(x => x.RowVersion).IsConcurrencyToken();

        entity.HasOne(x => x.Rule)
            .WithMany()
            .HasForeignKey(x => x.RuleId)
            .OnDelete(DeleteBehavior.Restrict);

        // Enforce at most one open (Active=0 or Acknowledged=1) incident per (RuleId, Scope)
        entity.HasIndex(x => new { x.RuleId, x.Scope })
            .IsUnique()
            .HasFilter("\"Status\" <> 2");

        entity.HasIndex(x => new { x.Status, x.TriggeredAtUtc, x.Id });
        entity.HasIndex(x => new { x.RuleKey, x.TriggeredAtUtc });
    }
}
