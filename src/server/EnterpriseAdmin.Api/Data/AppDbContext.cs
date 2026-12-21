using EnterpriseAdmin.Api.Modules;
using EnterpriseAdmin.Api.Modules.Audit.Entities;
using EnterpriseAdmin.Api.Modules.Auth.Entities;
using EnterpriseAdmin.Api.Modules.Auth.Persistence;
using EnterpriseAdmin.Api.Modules.Jobs.Entities;
using EnterpriseAdmin.Api.Modules.ModuleManagement.Entities;
using EnterpriseAdmin.Api.Modules.Monitoring.Entities;
using EnterpriseAdmin.Api.Modules.Organization.Entities;
using EnterpriseAdmin.Api.Modules.Permissions.Entities;
using EnterpriseAdmin.Api.Modules.System.Entities;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace EnterpriseAdmin.Api.Data;

public sealed partial class AppDbContext : IdentityDbContext<ApplicationUser, ApplicationRole, Guid>
{
    public AppDbContext(DbContextOptions<AppDbContext> options) : base(options)
    {
    }

    public DbSet<Department> Departments => Set<Department>();
    public DbSet<Position> Positions => Set<Position>();
    public DbSet<UserAssignmentHistory> UserAssignmentHistory => Set<UserAssignmentHistory>();
    public DbSet<RolePermissionGrant> RolePermissionGrants => Set<RolePermissionGrant>();
    public DbSet<MenuItem> MenuItems => Set<MenuItem>();
    public DbSet<RoleMenu> RoleMenus => Set<RoleMenu>();
    public DbSet<AuditEvent> AuditEvents => Set<AuditEvent>();
    public DbSet<LoginLog> LoginLogs => Set<LoginLog>();
    public DbSet<ExceptionLog> ExceptionLogs => Set<ExceptionLog>();
    public DbSet<DataDiffLog> DataDiffLogs => Set<DataDiffLog>();
    public DbSet<RequestLog> RequestLogs => Set<RequestLog>();
    public DbSet<MessageLog> MessageLogs => Set<MessageLog>();
    public DbSet<AppEventLog> EventLogs => Set<AppEventLog>();
    public DbSet<FileLog> FileLogs => Set<FileLog>();
    public DbSet<UserSession> UserSessions => Set<UserSession>();
    public DbSet<StoredFile> Files => Set<StoredFile>();
    public DbSet<FileLink> FileLinks => Set<FileLink>();
    public DbSet<BackgroundJob> Jobs => Set<BackgroundJob>();
    public DbSet<JobExecution> JobExecutions => Set<JobExecution>();
    public DbSet<RecurringTask> RecurringTasks => Set<RecurringTask>();
    public DbSet<DictionaryType> DictionaryTypes => Set<DictionaryType>();
    public DbSet<DictionaryItem> DictionaryItems => Set<DictionaryItem>();
    public DbSet<SystemSetting> SystemSettings => Set<SystemSetting>();
    public DbSet<SettingRevision> SettingRevisions => Set<SettingRevision>();
    public DbSet<Notification> Notifications => Set<Notification>();
    public DbSet<ModuleState> ModuleStates => Set<ModuleState>();
    public DbSet<AlertRule> AlertRules => Set<AlertRule>();
    public DbSet<AlertIncident> AlertIncidents => Set<AlertIncident>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);

        builder.Entity<ApplicationUser>(entity =>
        {
            entity.ToTable("users");
            entity.Property(u => u.DisplayName).HasMaxLength(100).IsRequired();
            entity.Property(u => u.AvatarRowVersion).IsConcurrencyToken();
            entity.Property(u => u.MustChangePassword).HasDefaultValue(false);
            entity.HasOne(u => u.Department)
                .WithMany()
                .HasForeignKey(u => u.DepartmentId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(u => u.Position)
                .WithMany()
                .HasForeignKey(u => u.PositionId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasIndex(u => u.DepartmentId);
            entity.HasIndex(u => new { u.DepartmentId, u.IsActive });
            entity.HasIndex(u => u.PositionId);
            entity.HasIndex(u => new { u.PositionId, u.IsActive });
            entity.HasIndex(u => u.IsActive);
        });

        builder.Entity<ApplicationRole>(entity =>
        {
            entity.ToTable("roles");
            entity.Property(r => r.Description).HasMaxLength(300);
            entity.Property(r => r.RowVersion).IsConcurrencyToken();
        });

        builder.Entity<IdentityUserRole<Guid>>().ToTable("user_roles");
        builder.Entity<IdentityUserClaim<Guid>>().ToTable("user_claims");
        builder.Entity<IdentityUserLogin<Guid>>().ToTable("user_logins");
        builder.Entity<IdentityRoleClaim<Guid>>().ToTable("role_claims");
        builder.Entity<IdentityUserToken<Guid>>().ToTable("user_tokens");
        builder.ApplyConfiguration(new UserSessionConfiguration());

        foreach (var module in ModuleCatalog.All)
        {
            ModuleRegistrationCatalog.ConfigureModel(module.Key, builder);
        }
    }
}
