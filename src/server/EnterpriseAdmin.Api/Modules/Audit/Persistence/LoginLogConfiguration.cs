using EnterpriseAdmin.Api.Modules.Audit.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace EnterpriseAdmin.Api.Modules.Audit.Persistence;

internal sealed class LoginLogConfiguration : IEntityTypeConfiguration<LoginLog>
{
    public void Configure(EntityTypeBuilder<LoginLog> entity)
    {
        entity.ToTable("login_logs");
        entity.HasKey(l => l.Id);
        entity.Property(l => l.UserName).HasMaxLength(100).IsRequired();
        entity.Property(l => l.DisplayName).HasMaxLength(100);
        entity.Property(l => l.EventType).HasMaxLength(32).IsRequired();
        entity.Property(l => l.FailureCode).HasMaxLength(64);
        entity.Property(l => l.ClientIp).HasMaxLength(64);
        entity.Property(l => l.UserAgent).HasMaxLength(512);
        entity.Property(l => l.Browser).HasMaxLength(64);
        entity.Property(l => l.OperatingSystem).HasMaxLength(64);
        entity.Property(l => l.TraceId).HasMaxLength(128).IsRequired();

        entity.HasIndex(l => new { l.CreatedAtUtc, l.Id })
            .IsDescending(true, true)
            .HasDatabaseName("IX_login_logs_created_id");
        entity.HasIndex(l => new { l.UserId, l.CreatedAtUtc })
            .IsDescending(false, true)
            .HasDatabaseName("IX_login_logs_user_created");
        entity.HasIndex(l => new { l.EventType, l.CreatedAtUtc })
            .IsDescending(false, true)
            .HasDatabaseName("IX_login_logs_event_created");
        entity.HasIndex(l => new { l.ClientIp, l.CreatedAtUtc })
            .IsDescending(false, true)
            .HasDatabaseName("IX_login_logs_ip_created");
    }
}
