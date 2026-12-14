using EnterpriseAdmin.Api.Modules.Assets.Entities;
using EnterpriseAdmin.Api.Modules.Audit.Entities;
using EnterpriseAdmin.Api.Modules.Expenses.Entities;
using EnterpriseAdmin.Api.Modules.Jobs.Entities;
using EnterpriseAdmin.Api.Modules.Organization.Entities;
using EnterpriseAdmin.Api.Modules.Permissions.Entities;
using EnterpriseAdmin.Api.Modules.System.Entities;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace EnterpriseAdmin.Api.Data;

public sealed class AppDbContext : IdentityDbContext<ApplicationUser, ApplicationRole, Guid>
{
    public AppDbContext(DbContextOptions<AppDbContext> options) : base(options)
    {
    }

    public DbSet<Department> Departments => Set<Department>();
    public DbSet<RolePermissionGrant> RolePermissionGrants => Set<RolePermissionGrant>();
    public DbSet<MenuItem> MenuItems => Set<MenuItem>();
    public DbSet<RoleMenu> RoleMenus => Set<RoleMenu>();
    public DbSet<ExpenseRequest> ExpenseRequests => Set<ExpenseRequest>();
    public DbSet<ExpenseAction> ExpenseActions => Set<ExpenseAction>();
    public DbSet<AuditEvent> AuditEvents => Set<AuditEvent>();
    public DbSet<StoredFile> Files => Set<StoredFile>();
    public DbSet<BackgroundJob> Jobs => Set<BackgroundJob>();
    public DbSet<DictionaryType> DictionaryTypes => Set<DictionaryType>();
    public DbSet<DictionaryItem> DictionaryItems => Set<DictionaryItem>();
    public DbSet<SystemSetting> SystemSettings => Set<SystemSetting>();
    public DbSet<Notification> Notifications => Set<Notification>();
    public DbSet<AssetItem> Assets => Set<AssetItem>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);

        builder.Entity<ApplicationUser>(entity =>
        {
            entity.ToTable("users");
            entity.Property(u => u.DisplayName).HasMaxLength(100).IsRequired();
            entity.HasOne(u => u.Department)
                .WithMany()
                .HasForeignKey(u => u.DepartmentId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasIndex(u => u.DepartmentId);
            entity.HasIndex(u => new { u.DepartmentId, u.IsActive });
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

        builder.Entity<Department>(entity =>
        {
            entity.ToTable("departments");
            entity.HasKey(d => d.Id);
            entity.Property(d => d.Name).HasMaxLength(100).IsRequired();
            entity.Property(d => d.Code).HasMaxLength(50).IsRequired();
            entity.HasIndex(d => d.Code).IsUnique();
            entity.HasOne(d => d.Parent)
                .WithMany(d => d.Children)
                .HasForeignKey(d => d.ParentId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasIndex(d => new { d.ParentId, d.SortOrder });
        });

        builder.Entity<RolePermissionGrant>(entity =>
        {
            entity.ToTable("role_permission_scopes");
            entity.HasKey(g => g.Id);
            entity.Property(g => g.PermissionCode).HasMaxLength(100).IsRequired();
            entity.Property(g => g.SpecificDepartmentIdsJson).HasMaxLength(4000);
            entity.HasIndex(g => new { g.RoleId, g.PermissionCode }).IsUnique();
            entity.HasIndex(g => g.PermissionCode);
            entity.HasOne(g => g.Role)
                .WithMany(r => r.PermissionGrants)
                .HasForeignKey(g => g.RoleId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<MenuItem>(entity =>
        {
            entity.ToTable("menus");
            entity.HasKey(m => m.Id);
            entity.Property(m => m.Code).HasMaxLength(100).IsRequired();
            entity.Property(m => m.Title).HasMaxLength(100).IsRequired();
            entity.Property(m => m.Path).HasMaxLength(200);
            entity.Property(m => m.ComponentKey).HasMaxLength(100);
            entity.Property(m => m.Icon).HasMaxLength(64);
            entity.Property(m => m.PermissionCode).HasMaxLength(100);
            entity.Property(m => m.RowVersion).IsConcurrencyToken();
            entity.HasIndex(m => m.Code).IsUnique();
            entity.HasIndex(m => new { m.ParentId, m.SortOrder });
            entity.HasIndex(m => m.PermissionCode);
            entity.HasIndex(m => m.IsActive);
            entity.HasOne(m => m.Parent)
                .WithMany(m => m.Children)
                .HasForeignKey(m => m.ParentId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<RoleMenu>(entity =>
        {
            entity.ToTable("role_menus");
            entity.HasKey(rm => rm.Id);
            entity.HasIndex(rm => new { rm.RoleId, rm.MenuItemId }).IsUnique();
            entity.HasIndex(rm => rm.MenuItemId);
            entity.HasOne(rm => rm.Role)
                .WithMany(r => r.RoleMenus)
                .HasForeignKey(rm => rm.RoleId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(rm => rm.MenuItem)
                .WithMany(m => m.RoleMenus)
                .HasForeignKey(rm => rm.MenuItemId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<ExpenseRequest>(entity =>
        {
            entity.ToTable("expense_requests", table => table.HasCheckConstraint(
                "CK_expense_requests_import_source",
                "(\"ImportJobId\" IS NULL AND \"ImportRowNumber\" IS NULL) OR " +
                "(\"ImportJobId\" IS NOT NULL AND \"ImportRowNumber\" IS NOT NULL AND \"ImportRowNumber\" > 0)"));
            entity.HasIndex(e => new { e.ImportJobId, e.ImportRowNumber })
                .IsUnique()
                .HasFilter("\"ImportJobId\" IS NOT NULL");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Amount).HasPrecision(18, 2);
            entity.Property(e => e.Currency).HasMaxLength(8).IsRequired();
            entity.Property(e => e.Reason).HasMaxLength(1000).IsRequired();
            entity.Property(e => e.RowVersion).IsConcurrencyToken();
            entity.HasOne(e => e.Applicant)
                .WithMany()
                .HasForeignKey(e => e.ApplicantId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(e => e.DepartmentSnapshot)
                .WithMany()
                .HasForeignKey(e => e.DepartmentIdSnapshot)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasIndex(e => new { e.Status, e.DepartmentIdSnapshot, e.CreatedAtUtc });
            entity.HasIndex(e => new { e.ApplicantId, e.CreatedAtUtc });
            entity.HasIndex(e => new { e.CreatedAtUtc, e.Id });
            entity.HasIndex(e => new { e.Currency, e.Status });
        });

        builder.Entity<ExpenseAction>(entity =>
        {
            entity.ToTable("expense_actions");
            entity.HasKey(a => a.Id);
            entity.Property(a => a.Action).HasMaxLength(50).IsRequired();
            entity.Property(a => a.ActorName).HasMaxLength(100).IsRequired();
            entity.Property(a => a.Reason).HasMaxLength(1000);
            entity.HasOne(a => a.ExpenseRequest)
                .WithMany(e => e.Actions)
                .HasForeignKey(a => a.ExpenseRequestId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasIndex(a => new { a.ExpenseRequestId, a.CreatedAtUtc });
        });

        builder.Entity<AuditEvent>(entity =>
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
        });

        builder.Entity<StoredFile>(entity =>
        {
            entity.ToTable("files");
            entity.HasKey(f => f.Id);
            entity.Property(f => f.StorageKey).HasMaxLength(256).IsRequired();
            entity.Property(f => f.OriginalFileName).HasMaxLength(256).IsRequired();
            entity.Property(f => f.ContentType).HasMaxLength(128).IsRequired();
            entity.Property(f => f.Status).HasMaxLength(32).IsRequired();
            entity.HasIndex(f => f.StorageKey).IsUnique();
            entity.HasIndex(f => f.OwnerId);
            entity.HasIndex(f => new { f.Status, f.ExpiresAtUtc });
        });

        builder.Entity<BackgroundJob>(entity =>
        {
            entity.ToTable("jobs");
            entity.HasKey(j => j.Id);
            entity.Property(j => j.JobType).HasMaxLength(64).IsRequired();
            entity.Property(j => j.DeduplicationKey).HasMaxLength(128);
            entity.Property(j => j.ErrorMessage).HasMaxLength(1000);
            entity.Property(j => j.RowVersion).IsConcurrencyToken();
            entity.HasIndex(j => new { j.Status, j.LeaseUntilUtc, j.CreatedAtUtc });
            entity.HasIndex(j => new { j.OwnerId, j.CreatedAtUtc });
            entity.HasIndex(j => new { j.OwnerId, j.JobType, j.DeduplicationKey })
                .IsUnique()
                .HasFilter("\"DeduplicationKey\" IS NOT NULL AND \"Status\" <> 3");
        });

        builder.Entity<DictionaryType>(entity =>
        {
            entity.ToTable("dictionary_types");
            entity.HasKey(d => d.Id);
            entity.Property(d => d.Code).HasMaxLength(64).IsRequired();
            entity.Property(d => d.Name).HasMaxLength(100).IsRequired();
            entity.Property(d => d.Description).HasMaxLength(300);
            entity.HasIndex(d => d.Code).IsUnique();
        });

        builder.Entity<DictionaryItem>(entity =>
        {
            entity.ToTable("dictionary_items");
            entity.HasKey(i => i.Id);
            entity.Property(i => i.Value).HasMaxLength(64).IsRequired();
            entity.Property(i => i.Label).HasMaxLength(100).IsRequired();
            entity.HasIndex(i => new { i.DictionaryTypeId, i.Value }).IsUnique();
            entity.HasOne(i => i.DictionaryType)
                .WithMany(t => t.Items)
                .HasForeignKey(i => i.DictionaryTypeId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<SystemSetting>(entity =>
        {
            entity.ToTable("system_settings");
            entity.HasKey(s => s.Key);
            entity.Property(s => s.Key).HasMaxLength(100);
            entity.Property(s => s.Value).HasMaxLength(500).IsRequired();
            entity.Property(s => s.Description).HasMaxLength(300);
        });

        builder.Entity<Notification>(entity =>
        {
            entity.ToTable("notifications");
            entity.HasKey(n => n.Id);
            entity.Property(n => n.Title).HasMaxLength(200).IsRequired();
            entity.Property(n => n.LinkUrl).HasMaxLength(300);
            entity.Property(n => n.EventKey).HasMaxLength(128);
            entity.HasIndex(n => new { n.RecipientId, n.IsRead, n.CreatedAtUtc });
            entity.HasIndex(n => new { n.RecipientId, n.EventKey }).IsUnique();
        });

        builder.Entity<AssetItem>(entity =>
        {
            entity.ToTable("assets");
            entity.HasKey(a => a.Id);
            entity.Property(a => a.AssetCode).HasMaxLength(50).IsRequired();
            entity.Property(a => a.Name).HasMaxLength(120).IsRequired();
            entity.Property(a => a.Category).HasMaxLength(60).IsRequired();
            entity.Property(a => a.Notes).HasMaxLength(500);
            entity.Property(a => a.RowVersion).IsConcurrencyToken();
            entity.HasIndex(a => a.AssetCode).IsUnique();
            entity.HasIndex(a => new { a.DepartmentId, a.IsActive, a.UpdatedAtUtc });
            entity.HasIndex(a => a.OwnerUserId);
            entity.HasOne(a => a.Department)
                .WithMany()
                .HasForeignKey(a => a.DepartmentId)
                .OnDelete(DeleteBehavior.Restrict);
        });
    }
}
