using EnterpriseAdmin.Api.Modules.Audit.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace EnterpriseAdmin.Api.Modules.Audit.Persistence;

internal sealed class ExceptionLogConfiguration : IEntityTypeConfiguration<ExceptionLog>
{
    public void Configure(EntityTypeBuilder<ExceptionLog> entity)
    {
        entity.ToTable("exception_logs");
        entity.HasKey(x => x.Id);
        entity.Property(x => x.TraceId).HasMaxLength(128).IsRequired();
        entity.Property(x => x.Source).HasMaxLength(32).IsRequired();
        entity.Property(x => x.Severity).HasMaxLength(16).IsRequired();
        entity.Property(x => x.HttpMethod).HasMaxLength(16);
        entity.Property(x => x.RequestPath).HasMaxLength(512);
        entity.Property(x => x.QueryString).HasMaxLength(1000);
        entity.Property(x => x.ErrorCode).HasMaxLength(100);
        entity.Property(x => x.ExceptionType).HasMaxLength(256).IsRequired();
        entity.Property(x => x.Message).HasMaxLength(2000).IsRequired();
        entity.Property(x => x.StackTrace).HasMaxLength(8000);
        entity.Property(x => x.ActorName).HasMaxLength(100);
        entity.Property(x => x.ClientIp).HasMaxLength(64);
        entity.Property(x => x.UserAgent).HasMaxLength(512);

        entity.HasIndex(x => new { x.CreatedAtUtc, x.Id })
            .IsDescending(true, true)
            .HasDatabaseName("IX_exception_logs_created_id");
        entity.HasIndex(x => x.TraceId)
            .HasDatabaseName("IX_exception_logs_trace_id");
        entity.HasIndex(x => new { x.Source, x.CreatedAtUtc })
            .IsDescending(false, true)
            .HasDatabaseName("IX_exception_logs_source_created");
        entity.HasIndex(x => new { x.StatusCode, x.CreatedAtUtc })
            .IsDescending(false, true)
            .HasDatabaseName("IX_exception_logs_status_created");
        entity.HasIndex(x => new { x.ExceptionType, x.CreatedAtUtc })
            .IsDescending(false, true)
            .HasDatabaseName("IX_exception_logs_type_created");
    }
}

internal sealed class DataDiffLogConfiguration : IEntityTypeConfiguration<DataDiffLog>
{
    public void Configure(EntityTypeBuilder<DataDiffLog> entity)
    {
        entity.ToTable("diff_logs");
        entity.HasKey(x => x.Id);
        entity.Property(x => x.EntityType).HasMaxLength(128).IsRequired();
        entity.Property(x => x.TableName).HasMaxLength(128).IsRequired();
        entity.Property(x => x.EntityId).HasMaxLength(128).IsRequired();
        entity.Property(x => x.Operation).HasMaxLength(16).IsRequired();
        entity.Property(x => x.ChangesJson).HasMaxLength(8000).IsRequired();
        entity.Property(x => x.ActorName).HasMaxLength(100);
        entity.Property(x => x.ClientIp).HasMaxLength(64);
        entity.Property(x => x.TraceId).HasMaxLength(128).IsRequired();

        entity.HasIndex(x => new { x.CreatedAtUtc, x.Id })
            .IsDescending(true, true)
            .HasDatabaseName("IX_diff_logs_created_id");
        entity.HasIndex(x => x.TraceId)
            .HasDatabaseName("IX_diff_logs_trace_id");
        entity.HasIndex(x => new { x.EntityType, x.EntityId, x.CreatedAtUtc })
            .IsDescending(false, false, true)
            .HasDatabaseName("IX_diff_logs_entity_created");
        entity.HasIndex(x => new { x.ActorId, x.CreatedAtUtc })
            .IsDescending(false, true)
            .HasDatabaseName("IX_diff_logs_actor_created");
    }
}

internal sealed class RequestLogConfiguration : IEntityTypeConfiguration<RequestLog>
{
    public void Configure(EntityTypeBuilder<RequestLog> entity)
    {
        entity.ToTable("request_logs");
        entity.HasKey(x => x.Id);
        entity.Property(x => x.TraceId).HasMaxLength(128).IsRequired();
        entity.Property(x => x.HttpMethod).HasMaxLength(16).IsRequired();
        entity.Property(x => x.RequestPath).HasMaxLength(512).IsRequired();
        entity.Property(x => x.RouteTemplate).HasMaxLength(256);
        entity.Property(x => x.QueryString).HasMaxLength(1000);
        entity.Property(x => x.ActorName).HasMaxLength(100);
        entity.Property(x => x.ClientIp).HasMaxLength(64);
        entity.Property(x => x.UserAgent).HasMaxLength(512);
        entity.Property(x => x.Browser).HasMaxLength(64);
        entity.Property(x => x.OperatingSystem).HasMaxLength(64);

        entity.HasIndex(x => new { x.CreatedAtUtc, x.Id })
            .IsDescending(true, true)
            .HasDatabaseName("IX_request_logs_created_id");
        entity.HasIndex(x => x.TraceId)
            .HasDatabaseName("IX_request_logs_trace_id");
        entity.HasIndex(x => new { x.StatusCode, x.CreatedAtUtc })
            .IsDescending(false, true)
            .HasDatabaseName("IX_request_logs_status_created");
        entity.HasIndex(x => new { x.IsSlow, x.CreatedAtUtc })
            .IsDescending(false, true)
            .HasDatabaseName("IX_request_logs_slow_created");
        entity.HasIndex(x => new { x.RouteTemplate, x.CreatedAtUtc })
            .IsDescending(false, true)
            .HasDatabaseName("IX_request_logs_route_created");
    }
}

internal sealed class MessageLogConfiguration : IEntityTypeConfiguration<MessageLog>
{
    public void Configure(EntityTypeBuilder<MessageLog> entity)
    {
        entity.ToTable("message_logs");
        entity.HasKey(x => x.Id);
        entity.Property(x => x.Channel).HasMaxLength(32).IsRequired();
        entity.Property(x => x.Category).HasMaxLength(64).IsRequired();
        entity.Property(x => x.EventKey).HasMaxLength(160);
        entity.Property(x => x.Title).HasMaxLength(300).IsRequired();
        entity.Property(x => x.RecipientName).HasMaxLength(100);
        entity.Property(x => x.RecipientTarget).HasMaxLength(160);
        entity.Property(x => x.Status).HasMaxLength(24).IsRequired();
        entity.Property(x => x.ErrorMessage).HasMaxLength(1000);
        entity.Property(x => x.ReferenceType).HasMaxLength(64);
        entity.Property(x => x.ReferenceId).HasMaxLength(128);
        entity.Property(x => x.TraceId).HasMaxLength(128).IsRequired();

        entity.HasIndex(x => new { x.CreatedAtUtc, x.Id })
            .IsDescending(true, true)
            .HasDatabaseName("IX_message_logs_created_id");
        entity.HasIndex(x => x.TraceId)
            .HasDatabaseName("IX_message_logs_trace_id");
        entity.HasIndex(x => new { x.Channel, x.CreatedAtUtc })
            .IsDescending(false, true)
            .HasDatabaseName("IX_message_logs_channel_created");
        entity.HasIndex(x => new { x.Status, x.CreatedAtUtc })
            .IsDescending(false, true)
            .HasDatabaseName("IX_message_logs_status_created");
        entity.HasIndex(x => new { x.RecipientId, x.CreatedAtUtc })
            .IsDescending(false, true)
            .HasDatabaseName("IX_message_logs_recipient_created");
    }
}

internal sealed class EventLogConfiguration : IEntityTypeConfiguration<AppEventLog>
{
    public void Configure(EntityTypeBuilder<AppEventLog> entity)
    {
        entity.ToTable("event_logs");
        entity.HasKey(x => x.Id);
        entity.Property(x => x.EventType).HasMaxLength(32).IsRequired();
        entity.Property(x => x.EventName).HasMaxLength(160).IsRequired();
        entity.Property(x => x.Direction).HasMaxLength(24).IsRequired();
        entity.Property(x => x.SourceModule).HasMaxLength(64);
        entity.Property(x => x.HandlerName).HasMaxLength(200);
        entity.Property(x => x.Status).HasMaxLength(24).IsRequired();
        entity.Property(x => x.PayloadJson).HasMaxLength(4000);
        entity.Property(x => x.ErrorMessage).HasMaxLength(2000);
        entity.Property(x => x.CorrelationId).HasMaxLength(128);
        entity.Property(x => x.TraceId).HasMaxLength(128).IsRequired();

        entity.HasIndex(x => new { x.CreatedAtUtc, x.Id })
            .IsDescending(true, true)
            .HasDatabaseName("IX_event_logs_created_id");
        entity.HasIndex(x => x.TraceId)
            .HasDatabaseName("IX_event_logs_trace_id");
        entity.HasIndex(x => new { x.EventType, x.CreatedAtUtc })
            .IsDescending(false, true)
            .HasDatabaseName("IX_event_logs_type_created");
        entity.HasIndex(x => new { x.EventName, x.CreatedAtUtc })
            .IsDescending(false, true)
            .HasDatabaseName("IX_event_logs_name_created");
        entity.HasIndex(x => new { x.Status, x.CreatedAtUtc })
            .IsDescending(false, true)
            .HasDatabaseName("IX_event_logs_status_created");
    }
}

internal sealed class FileLogConfiguration : IEntityTypeConfiguration<FileLog>
{
    public void Configure(EntityTypeBuilder<FileLog> entity)
    {
        entity.ToTable("file_logs");
        entity.HasKey(x => x.Id);
        entity.Property(x => x.OriginalFileName).HasMaxLength(260).IsRequired();
        entity.Property(x => x.StorageKey).HasMaxLength(260);
        entity.Property(x => x.ContentType).HasMaxLength(128);
        entity.Property(x => x.Purpose).HasMaxLength(64);
        entity.Property(x => x.Action).HasMaxLength(32).IsRequired();
        entity.Property(x => x.Outcome).HasMaxLength(24).IsRequired();
        entity.Property(x => x.FailureCode).HasMaxLength(100);
        entity.Property(x => x.ActorName).HasMaxLength(100);
        entity.Property(x => x.ClientIp).HasMaxLength(64);
        entity.Property(x => x.UserAgent).HasMaxLength(512);
        entity.Property(x => x.TraceId).HasMaxLength(128).IsRequired();

        entity.HasIndex(x => new { x.CreatedAtUtc, x.Id })
            .IsDescending(true, true)
            .HasDatabaseName("IX_file_logs_created_id");
        entity.HasIndex(x => x.TraceId)
            .HasDatabaseName("IX_file_logs_trace_id");
        entity.HasIndex(x => new { x.FileId, x.CreatedAtUtc })
            .IsDescending(false, true)
            .HasDatabaseName("IX_file_logs_file_created");
        entity.HasIndex(x => new { x.Action, x.CreatedAtUtc })
            .IsDescending(false, true)
            .HasDatabaseName("IX_file_logs_action_created");
        entity.HasIndex(x => new { x.ActorId, x.CreatedAtUtc })
            .IsDescending(false, true)
            .HasDatabaseName("IX_file_logs_actor_created");
    }
}
