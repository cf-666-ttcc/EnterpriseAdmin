using EnterpriseAdmin.Api.Modules.Logging.Domain;
using EnterpriseAdmin.Api.Modules.Logging.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace EnterpriseAdmin.Api.Modules.Logging.Infrastructure.Configurations;

internal sealed class AccessLogConfiguration : IEntityTypeConfiguration<AccessLog>
{
    public void Configure(EntityTypeBuilder<AccessLog> e)
    {
        e.ToTable(LogTableNames.Access);
        e.HasKey(x => new { x.Id, x.CreatedAtUtc });
        e.Property(x => x.TraceId).HasMaxLength(128).IsRequired();
        e.Property(x => x.SpanId).HasMaxLength(64);
        e.Property(x => x.HttpMethod).HasMaxLength(16).IsRequired();
        e.Property(x => x.RequestPath).HasMaxLength(512).IsRequired();
        e.Property(x => x.RouteTemplate).HasMaxLength(256);
        e.Property(x => x.QueryString).HasMaxLength(1000);
        e.Property(x => x.Referer).HasMaxLength(512);
        e.Property(x => x.ActorName).HasMaxLength(100);
        e.Property(x => x.ClientIp).HasMaxLength(64);
        e.Property(x => x.IpLocation).HasMaxLength(128);
        e.Property(x => x.UserAgent).HasMaxLength(512);
        e.Property(x => x.Browser).HasMaxLength(64);
        e.Property(x => x.OperatingSystem).HasMaxLength(64);
        e.Property(x => x.DeviceType).HasMaxLength(32);

        e.HasIndex(x => new { x.CreatedAtUtc, x.Id }).IsDescending().HasDatabaseName("IX_log_access_created_id");
        e.HasIndex(x => new { x.TraceId, x.CreatedAtUtc }).IsDescending(false, true).HasDatabaseName("IX_log_access_trace_created");
        e.HasIndex(x => new { x.ActorId, x.CreatedAtUtc }).IsDescending(false, true).HasDatabaseName("IX_log_access_actor_created");
        e.HasIndex(x => new { x.SessionId, x.CreatedAtUtc }).IsDescending(false, true).HasDatabaseName("IX_log_access_session_created");
        e.HasIndex(x => new { x.ClientIp, x.CreatedAtUtc }).IsDescending(false, true).HasDatabaseName("IX_log_access_ip_created");
        e.HasIndex(x => new { x.StatusCode, x.CreatedAtUtc }).IsDescending(false, true).HasDatabaseName("IX_log_access_status_created");
        e.HasIndex(x => new { x.IsSlow, x.CreatedAtUtc }).IsDescending(false, true).HasDatabaseName("IX_log_access_slow_created");
    }
}

internal sealed class OperationLogConfiguration : IEntityTypeConfiguration<OperationLog>
{
    public void Configure(EntityTypeBuilder<OperationLog> e)
    {
        e.ToTable(LogTableNames.Operations);
        e.HasKey(x => new { x.Id, x.CreatedAtUtc });
        e.Property(x => x.TraceId).HasMaxLength(128).IsRequired();
        e.Property(x => x.SpanId).HasMaxLength(64);
        e.Property(x => x.Action).HasMaxLength(128).IsRequired();
        e.Property(x => x.TitleKey).HasMaxLength(128).IsRequired();
        e.Property(x => x.LocalizedTitle).HasMaxLength(200).IsRequired();
        e.Property(x => x.ModuleKey).HasMaxLength(64).IsRequired();
        e.Property(x => x.ResourceType).HasMaxLength(100).IsRequired();
        e.Property(x => x.ResourceId).HasMaxLength(128);
        e.Property(x => x.HttpMethod).HasMaxLength(16).IsRequired();
        e.Property(x => x.RequestPath).HasMaxLength(512).IsRequired();
        e.Property(x => x.Outcome).HasMaxLength(32).IsRequired();
        e.Property(x => x.FailureCode).HasMaxLength(100);
        e.Property(x => x.RequestSummary).HasMaxLength(2000);
        e.Property(x => x.ActorName).HasMaxLength(100);
        e.Property(x => x.ClientIp).HasMaxLength(64);
        e.Property(x => x.IpLocation).HasMaxLength(128);
        e.Property(x => x.UserAgent).HasMaxLength(512);
        e.Property(x => x.Browser).HasMaxLength(64);
        e.Property(x => x.OperatingSystem).HasMaxLength(64);
        e.Property(x => x.DeviceType).HasMaxLength(32);

        e.HasIndex(x => new { x.CreatedAtUtc, x.Id }).IsDescending().HasDatabaseName("IX_log_operations_created_id");
        e.HasIndex(x => new { x.TraceId, x.CreatedAtUtc }).IsDescending(false, true).HasDatabaseName("IX_log_operations_trace_created");
        e.HasIndex(x => new { x.ActorId, x.CreatedAtUtc }).IsDescending(false, true).HasDatabaseName("IX_log_operations_actor_created");
        e.HasIndex(x => new { x.SessionId, x.CreatedAtUtc }).IsDescending(false, true).HasDatabaseName("IX_log_operations_session_created");
        e.HasIndex(x => new { x.ClientIp, x.CreatedAtUtc }).IsDescending(false, true).HasDatabaseName("IX_log_operations_ip_created");
        e.HasIndex(x => new { x.ModuleKey, x.CreatedAtUtc }).IsDescending(false, true).HasDatabaseName("IX_log_operations_module_created");
        e.HasIndex(x => new { x.Action, x.CreatedAtUtc }).IsDescending(false, true).HasDatabaseName("IX_log_operations_action_created");
    }
}

internal sealed class AuthLogConfiguration : IEntityTypeConfiguration<AuthLog>
{
    public void Configure(EntityTypeBuilder<AuthLog> e)
    {
        e.ToTable(LogTableNames.Auth);
        e.HasKey(x => new { x.Id, x.CreatedAtUtc });
        e.Property(x => x.TraceId).HasMaxLength(128).IsRequired();
        e.Property(x => x.UserName).HasMaxLength(100).IsRequired();
        e.Property(x => x.DisplayName).HasMaxLength(100);
        e.Property(x => x.EventType).HasMaxLength(32).IsRequired();
        e.Property(x => x.FailureCode).HasMaxLength(100);
        e.Property(x => x.Reason).HasMaxLength(500);
        e.Property(x => x.ClientIp).HasMaxLength(64);
        e.Property(x => x.IpLocation).HasMaxLength(128);
        e.Property(x => x.UserAgent).HasMaxLength(512);
        e.Property(x => x.Browser).HasMaxLength(64);
        e.Property(x => x.OperatingSystem).HasMaxLength(64);
        e.Property(x => x.DeviceType).HasMaxLength(32);

        e.HasIndex(x => new { x.CreatedAtUtc, x.Id }).IsDescending().HasDatabaseName("IX_log_auth_created_id");
        e.HasIndex(x => new { x.TraceId, x.CreatedAtUtc }).IsDescending(false, true).HasDatabaseName("IX_log_auth_trace_created");
        e.HasIndex(x => new { x.ActorId, x.CreatedAtUtc }).IsDescending(false, true).HasDatabaseName("IX_log_auth_actor_created");
        e.HasIndex(x => new { x.SessionId, x.CreatedAtUtc }).IsDescending(false, true).HasDatabaseName("IX_log_auth_session_created");
        e.HasIndex(x => new { x.ClientIp, x.CreatedAtUtc }).IsDescending(false, true).HasDatabaseName("IX_log_auth_ip_created");
        e.HasIndex(x => new { x.EventType, x.CreatedAtUtc }).IsDescending(false, true).HasDatabaseName("IX_log_auth_event_created");
    }
}

internal sealed class ExceptionLogConfiguration : IEntityTypeConfiguration<ExceptionLog>
{
    public void Configure(EntityTypeBuilder<ExceptionLog> e)
    {
        e.ToTable(LogTableNames.Exceptions);
        e.HasKey(x => new { x.Id, x.CreatedAtUtc });
        e.Property(x => x.TraceId).HasMaxLength(128).IsRequired();
        e.Property(x => x.SpanId).HasMaxLength(64);
        e.Property(x => x.Source).HasMaxLength(32).IsRequired();
        e.Property(x => x.Severity).HasMaxLength(16).IsRequired();
        e.Property(x => x.HttpMethod).HasMaxLength(16);
        e.Property(x => x.RequestPath).HasMaxLength(512);
        e.Property(x => x.QueryString).HasMaxLength(1000);
        e.Property(x => x.ErrorCode).HasMaxLength(100);
        e.Property(x => x.ExceptionType).HasMaxLength(256).IsRequired();
        e.Property(x => x.Message).HasMaxLength(2000).IsRequired();
        e.Property(x => x.StackTrace).HasMaxLength(8000);
        e.Property(x => x.ActorName).HasMaxLength(100);
        e.Property(x => x.ClientIp).HasMaxLength(64);
        e.Property(x => x.IpLocation).HasMaxLength(128);
        e.Property(x => x.UserAgent).HasMaxLength(512);

        e.HasIndex(x => new { x.CreatedAtUtc, x.Id }).IsDescending().HasDatabaseName("IX_log_exceptions_created_id");
        e.HasIndex(x => new { x.TraceId, x.CreatedAtUtc }).IsDescending(false, true).HasDatabaseName("IX_log_exceptions_trace_created");
        e.HasIndex(x => new { x.ActorId, x.CreatedAtUtc }).IsDescending(false, true).HasDatabaseName("IX_log_exceptions_actor_created");
        e.HasIndex(x => new { x.SessionId, x.CreatedAtUtc }).IsDescending(false, true).HasDatabaseName("IX_log_exceptions_session_created");
        e.HasIndex(x => new { x.ClientIp, x.CreatedAtUtc }).IsDescending(false, true).HasDatabaseName("IX_log_exceptions_ip_created");
        e.HasIndex(x => new { x.Source, x.CreatedAtUtc }).IsDescending(false, true).HasDatabaseName("IX_log_exceptions_source_created");
    }
}

internal sealed class DataChangeLogConfiguration : IEntityTypeConfiguration<DataChangeLog>
{
    public void Configure(EntityTypeBuilder<DataChangeLog> e)
    {
        e.ToTable(LogTableNames.DataChanges);
        e.HasKey(x => new { x.Id, x.CreatedAtUtc });
        e.Property(x => x.TraceId).HasMaxLength(128).IsRequired();
        e.Property(x => x.EntityType).HasMaxLength(128).IsRequired();
        e.Property(x => x.TableName).HasMaxLength(128).IsRequired();
        e.Property(x => x.EntityId).HasMaxLength(128).IsRequired();
        e.Property(x => x.Operation).HasMaxLength(24).IsRequired();
        e.Property(x => x.SummaryJson).HasMaxLength(8000).IsRequired();
        e.Property(x => x.ActorName).HasMaxLength(100);
        e.Property(x => x.ClientIp).HasMaxLength(64);

        e.HasIndex(x => new { x.CreatedAtUtc, x.Id }).IsDescending().HasDatabaseName("IX_log_data_changes_created_id");
        e.HasIndex(x => new { x.TraceId, x.CreatedAtUtc }).IsDescending(false, true).HasDatabaseName("IX_log_data_changes_trace_created");
        e.HasIndex(x => new { x.ActorId, x.CreatedAtUtc }).IsDescending(false, true).HasDatabaseName("IX_log_data_changes_actor_created");
        e.HasIndex(x => new { x.SessionId, x.CreatedAtUtc }).IsDescending(false, true).HasDatabaseName("IX_log_data_changes_session_created");
        e.HasIndex(x => new { x.ClientIp, x.CreatedAtUtc }).IsDescending(false, true).HasDatabaseName("IX_log_data_changes_ip_created");
        e.HasIndex(x => new { x.EntityType, x.EntityId, x.CreatedAtUtc }).IsDescending(false, false, true).HasDatabaseName("IX_log_data_changes_entity_created");
    }
}

internal sealed class FieldChangeLogConfiguration : IEntityTypeConfiguration<FieldChangeLog>
{
    public void Configure(EntityTypeBuilder<FieldChangeLog> e)
    {
        e.ToTable(LogTableNames.FieldChanges);
        e.HasKey(x => new { x.Id, x.CreatedAtUtc });
        e.Property(x => x.TraceId).HasMaxLength(128).IsRequired();
        e.Property(x => x.EntityType).HasMaxLength(128).IsRequired();
        e.Property(x => x.TableName).HasMaxLength(128).IsRequired();
        e.Property(x => x.EntityId).HasMaxLength(128).IsRequired();
        e.Property(x => x.Operation).HasMaxLength(24).IsRequired();
        e.Property(x => x.FieldName).HasMaxLength(128).IsRequired();
        e.Property(x => x.FieldDisplayName).HasMaxLength(128);
        e.Property(x => x.BeforeValue).HasMaxLength(2000);
        e.Property(x => x.AfterValue).HasMaxLength(2000);
        e.Property(x => x.ActorName).HasMaxLength(100);
        e.Property(x => x.ClientIp).HasMaxLength(64);

        e.HasIndex(x => new { x.CreatedAtUtc, x.Id }).IsDescending().HasDatabaseName("IX_log_field_changes_created_id");
        e.HasIndex(x => new { x.ChangeLogId, x.CreatedAtUtc }).IsDescending(false, true).HasDatabaseName("IX_log_field_changes_changelog_created");
        e.HasIndex(x => new { x.EntityType, x.EntityId, x.FieldName, x.CreatedAtUtc })
            .IsDescending(false, false, false, true)
            .HasDatabaseName("IX_log_field_changes_entity_field_created");
        e.HasIndex(x => new { x.TraceId, x.CreatedAtUtc }).IsDescending(false, true).HasDatabaseName("IX_log_field_changes_trace_created");
        e.HasIndex(x => new { x.ActorId, x.CreatedAtUtc }).IsDescending(false, true).HasDatabaseName("IX_log_field_changes_actor_created");
        e.HasIndex(x => new { x.SessionId, x.CreatedAtUtc }).IsDescending(false, true).HasDatabaseName("IX_log_field_changes_session_created");
        e.HasIndex(x => new { x.ClientIp, x.CreatedAtUtc }).IsDescending(false, true).HasDatabaseName("IX_log_field_changes_ip_created");
    }
}

internal sealed class PermissionChangeLogConfiguration : IEntityTypeConfiguration<PermissionChangeLog>
{
    public void Configure(EntityTypeBuilder<PermissionChangeLog> e)
    {
        e.ToTable(LogTableNames.PermissionChanges);
        e.HasKey(x => new { x.Id, x.CreatedAtUtc });
        e.Property(x => x.TraceId).HasMaxLength(128).IsRequired();
        e.Property(x => x.ChangeCategory).HasMaxLength(48).IsRequired();
        e.Property(x => x.Operation).HasMaxLength(24).IsRequired();
        e.Property(x => x.TargetType).HasMaxLength(64).IsRequired();
        e.Property(x => x.TargetId).HasMaxLength(128).IsRequired();
        e.Property(x => x.TargetName).HasMaxLength(160);
        e.Property(x => x.PermissionCode).HasMaxLength(128);
        e.Property(x => x.ScopeBefore).HasMaxLength(500);
        e.Property(x => x.ScopeAfter).HasMaxLength(500);
        e.Property(x => x.BeforeJson).HasMaxLength(4000);
        e.Property(x => x.AfterJson).HasMaxLength(4000);
        e.Property(x => x.ActorName).HasMaxLength(100);
        e.Property(x => x.ClientIp).HasMaxLength(64);

        e.HasIndex(x => new { x.CreatedAtUtc, x.Id }).IsDescending().HasDatabaseName("IX_log_permission_changes_created_id");
        e.HasIndex(x => new { x.TraceId, x.CreatedAtUtc }).IsDescending(false, true).HasDatabaseName("IX_log_permission_changes_trace_created");
        e.HasIndex(x => new { x.ActorId, x.CreatedAtUtc }).IsDescending(false, true).HasDatabaseName("IX_log_permission_changes_actor_created");
        e.HasIndex(x => new { x.SessionId, x.CreatedAtUtc }).IsDescending(false, true).HasDatabaseName("IX_log_permission_changes_session_created");
        e.HasIndex(x => new { x.ClientIp, x.CreatedAtUtc }).IsDescending(false, true).HasDatabaseName("IX_log_permission_changes_ip_created");
        e.HasIndex(x => new { x.TargetType, x.TargetId, x.CreatedAtUtc }).IsDescending(false, false, true).HasDatabaseName("IX_log_permission_changes_target_created");
    }
}

internal sealed class PolicyHitLogConfiguration : IEntityTypeConfiguration<PolicyHitLog>
{
    public void Configure(EntityTypeBuilder<PolicyHitLog> e)
    {
        e.ToTable(LogTableNames.PolicyHits);
        e.HasKey(x => new { x.Id, x.CreatedAtUtc });
        e.Property(x => x.TraceId).HasMaxLength(128).IsRequired();
        e.Property(x => x.PolicyType).HasMaxLength(48).IsRequired();
        e.Property(x => x.PolicyName).HasMaxLength(160).IsRequired();
        e.Property(x => x.RequiredPermissions).HasMaxLength(500);
        e.Property(x => x.MatchedPermission).HasMaxLength(128);
        e.Property(x => x.DataScopeType).HasMaxLength(32);
        e.Property(x => x.Decision).HasMaxLength(16).IsRequired();
        e.Property(x => x.DenyReasonCode).HasMaxLength(100);
        e.Property(x => x.HttpMethod).HasMaxLength(16);
        e.Property(x => x.RequestPath).HasMaxLength(512);
        e.Property(x => x.ResourceType).HasMaxLength(100);
        e.Property(x => x.ResourceId).HasMaxLength(128);
        e.Property(x => x.ActorName).HasMaxLength(100);
        e.Property(x => x.ClientIp).HasMaxLength(64);

        e.HasIndex(x => new { x.CreatedAtUtc, x.Id }).IsDescending().HasDatabaseName("IX_log_policy_hits_created_id");
        e.HasIndex(x => new { x.TraceId, x.CreatedAtUtc }).IsDescending(false, true).HasDatabaseName("IX_log_policy_hits_trace_created");
        e.HasIndex(x => new { x.ActorId, x.CreatedAtUtc }).IsDescending(false, true).HasDatabaseName("IX_log_policy_hits_actor_created");
        e.HasIndex(x => new { x.SessionId, x.CreatedAtUtc }).IsDescending(false, true).HasDatabaseName("IX_log_policy_hits_session_created");
        e.HasIndex(x => new { x.ClientIp, x.CreatedAtUtc }).IsDescending(false, true).HasDatabaseName("IX_log_policy_hits_ip_created");
        e.HasIndex(x => new { x.PolicyType, x.Decision, x.CreatedAtUtc }).IsDescending(false, false, true).HasDatabaseName("IX_log_policy_hits_type_decision_created");
    }
}

internal sealed class OutboundHttpLogConfiguration : IEntityTypeConfiguration<OutboundHttpLog>
{
    public void Configure(EntityTypeBuilder<OutboundHttpLog> e)
    {
        e.ToTable(LogTableNames.OutboundHttp);
        e.HasKey(x => new { x.Id, x.CreatedAtUtc });
        e.Property(x => x.TraceId).HasMaxLength(128).IsRequired();
        e.Property(x => x.SpanId).HasMaxLength(64);
        e.Property(x => x.ClientName).HasMaxLength(100).IsRequired();
        e.Property(x => x.HttpMethod).HasMaxLength(16).IsRequired();
        e.Property(x => x.TargetUrl).HasMaxLength(1000).IsRequired();
        e.Property(x => x.TargetHost).HasMaxLength(256).IsRequired();
        e.Property(x => x.RequestHeadersSummary).HasMaxLength(2000);
        e.Property(x => x.RequestBodySummary).HasMaxLength(8192);
        e.Property(x => x.ResponseBodySummary).HasMaxLength(8192);
        e.Property(x => x.ErrorType).HasMaxLength(160);
        e.Property(x => x.ErrorMessage).HasMaxLength(2000);
        e.Property(x => x.ActorName).HasMaxLength(100);
        e.Property(x => x.ClientIp).HasMaxLength(64);

        e.HasIndex(x => new { x.CreatedAtUtc, x.Id }).IsDescending().HasDatabaseName("IX_log_outbound_http_created_id");
        e.HasIndex(x => new { x.TraceId, x.CreatedAtUtc }).IsDescending(false, true).HasDatabaseName("IX_log_outbound_http_trace_created");
        e.HasIndex(x => new { x.ActorId, x.CreatedAtUtc }).IsDescending(false, true).HasDatabaseName("IX_log_outbound_http_actor_created");
        e.HasIndex(x => new { x.SessionId, x.CreatedAtUtc }).IsDescending(false, true).HasDatabaseName("IX_log_outbound_http_session_created");
        e.HasIndex(x => new { x.ClientIp, x.CreatedAtUtc }).IsDescending(false, true).HasDatabaseName("IX_log_outbound_http_ip_created");
        e.HasIndex(x => new { x.TargetHost, x.StatusCode, x.CreatedAtUtc }).IsDescending(false, false, true).HasDatabaseName("IX_log_outbound_http_host_status_created");
    }
}

internal sealed class SystemEventLogConfiguration : IEntityTypeConfiguration<SystemEventLog>
{
    public void Configure(EntityTypeBuilder<SystemEventLog> e)
    {
        e.ToTable(LogTableNames.SystemEvents);
        e.HasKey(x => new { x.Id, x.CreatedAtUtc });
        e.Property(x => x.TraceId).HasMaxLength(128).IsRequired();
        e.Property(x => x.SpanId).HasMaxLength(64);
        e.Property(x => x.EventCategory).HasMaxLength(32).IsRequired();
        e.Property(x => x.EventName).HasMaxLength(160).IsRequired();
        e.Property(x => x.Direction).HasMaxLength(24).IsRequired();
        e.Property(x => x.Status).HasMaxLength(24).IsRequired();
        e.Property(x => x.Target).HasMaxLength(256);
        e.Property(x => x.Summary).HasMaxLength(2000);
        e.Property(x => x.ErrorCode).HasMaxLength(100);
        e.Property(x => x.ErrorMessage).HasMaxLength(2000);
        e.Property(x => x.ActorName).HasMaxLength(100);
        e.Property(x => x.ClientIp).HasMaxLength(64);

        e.HasIndex(x => new { x.CreatedAtUtc, x.Id }).IsDescending().HasDatabaseName("IX_log_system_events_created_id");
        e.HasIndex(x => new { x.TraceId, x.CreatedAtUtc }).IsDescending(false, true).HasDatabaseName("IX_log_system_events_trace_created");
        e.HasIndex(x => new { x.ActorId, x.CreatedAtUtc }).IsDescending(false, true).HasDatabaseName("IX_log_system_events_actor_created");
        e.HasIndex(x => new { x.SessionId, x.CreatedAtUtc }).IsDescending(false, true).HasDatabaseName("IX_log_system_events_session_created");
        e.HasIndex(x => new { x.ClientIp, x.CreatedAtUtc }).IsDescending(false, true).HasDatabaseName("IX_log_system_events_ip_created");
        e.HasIndex(x => new { x.EventCategory, x.Status, x.CreatedAtUtc }).IsDescending(false, false, true).HasDatabaseName("IX_log_system_events_cat_status_created");
    }
}
