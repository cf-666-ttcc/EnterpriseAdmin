using EnterpriseAdmin.Api.Modules.Auth.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace EnterpriseAdmin.Api.Modules.Auth.Persistence;

internal sealed class UserSessionConfiguration : IEntityTypeConfiguration<UserSession>
{
    public void Configure(EntityTypeBuilder<UserSession> entity)
    {
        entity.ToTable("user_sessions");
        entity.HasKey(s => s.Id);
        entity.Property(s => s.ClientIp).HasMaxLength(64);
        entity.Property(s => s.LastSeenIp).HasMaxLength(64);
        entity.Property(s => s.UserAgent).HasMaxLength(512);
        entity.Property(s => s.DeviceSummary).HasMaxLength(128).IsRequired();
        entity.Property(s => s.RevokeReason).HasMaxLength(64);

        entity.HasOne(s => s.User)
            .WithMany()
            .HasForeignKey(s => s.UserId)
            .OnDelete(DeleteBehavior.Cascade);

        entity.HasIndex(s => new { s.UserId, s.RevokedAtUtc, s.AbsoluteExpiresAtUtc })
            .HasDatabaseName("IX_user_sessions_user_revoked_expires");
        entity.HasIndex(s => new { s.RevokedAtUtc, s.LastSeenAtUtc })
            .IsDescending(false, true)
            .HasDatabaseName("IX_user_sessions_revoked_last_seen");
        entity.HasIndex(s => s.CreatedAtUtc)
            .HasDatabaseName("IX_user_sessions_created_at");
    }
}
