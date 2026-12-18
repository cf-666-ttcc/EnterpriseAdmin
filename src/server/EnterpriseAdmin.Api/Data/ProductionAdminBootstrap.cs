using EnterpriseAdmin.Api.Modules;
using EnterpriseAdmin.Api.Modules.Jobs;
using EnterpriseAdmin.Api.Modules.Organization;
using EnterpriseAdmin.Api.Modules.Organization.Entities;
using EnterpriseAdmin.Api.Modules.Permissions;
using EnterpriseAdmin.Api.Modules.Permissions.Entities;
using EnterpriseAdmin.Api.Modules.System;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace EnterpriseAdmin.Api.Data;

/// <summary>
/// One-time production bootstrap command (`--bootstrap-admin`) for creating the initial SystemAdmin account,
/// root department, and SystemAdmin role grants on a fresh database without running development `--seed`.
/// Refuses to run once any user is already assigned to `SystemAdmin`.
/// </summary>
public static partial class ProductionAdminBootstrap
{
    public const string SystemAdminRoleName = "SystemAdmin";
    public const string SystemAdminNormalizedRoleName = "SYSTEMADMIN";

    internal static readonly IReadOnlyList<string> SystemAdminPermissions =
    [
        OrganizationModule.DepartmentsRead,
        OrganizationModule.DepartmentsManage,
        OrganizationModule.PositionsRead,
        OrganizationModule.PositionsManage,
        OrganizationModule.UsersRead,
        OrganizationModule.UsersManage,
        PermissionsModule.RolesRead,
        PermissionsModule.RolesManage,
        PermissionsModule.MenusRead,
        PermissionsModule.MenusManage,
        SystemModule.DictionariesManage,
        SystemModule.SettingsManage,
        SystemModule.ModulesRead,
        SystemModule.ModulesManage,
        SystemModule.CacheRead,
        SystemModule.CacheManage,
        JobsModule.FilesManage,
        JobsModule.RecurringManage,
        .. ModuleCatalog.All.SelectMany(module => module.Permissions
            .Where(permission => SodPolicyValidator.IsOptionalSystemAdminGrant(module.Key, permission.Code))
            .Select(permission => permission.Code))
    ];

    public sealed record BootstrapOptions(
        string UserName,
        string Password,
        string DisplayName = "系统管理员",
        string? Email = null,
        string RootDepartmentCode = "HQ",
        string RootDepartmentName = "总部");

    public sealed record BootstrapResult(
        bool Succeeded,
        bool AlreadyInitialized,
        string? ErrorMessage,
        Guid? AdminUserId = null);

    public static async Task<BootstrapResult> RunFromConfigurationAsync(
        IServiceProvider services,
        IConfiguration configuration,
        ILogger logger,
        CancellationToken ct = default)
    {
        var userName = configuration["BOOTSTRAP_ADMIN_USERNAME"]?.Trim();
        var password = configuration["BOOTSTRAP_ADMIN_PASSWORD"];

        if (string.IsNullOrWhiteSpace(userName) || string.IsNullOrWhiteSpace(password))
        {
            const string msg = "BOOTSTRAP_ADMIN_USERNAME and BOOTSTRAP_ADMIN_PASSWORD must be provided for --bootstrap-admin.";
            LogMissingBootstrapCredentials(logger);
            return new BootstrapResult(false, false, msg);
        }

        var options = new BootstrapOptions(
            UserName: userName,
            Password: password,
            DisplayName: string.IsNullOrWhiteSpace(configuration["BOOTSTRAP_ADMIN_DISPLAY_NAME"])
                ? "系统管理员"
                : configuration["BOOTSTRAP_ADMIN_DISPLAY_NAME"]!.Trim(),
            Email: string.IsNullOrWhiteSpace(configuration["BOOTSTRAP_ADMIN_EMAIL"])
                ? null
                : configuration["BOOTSTRAP_ADMIN_EMAIL"]!.Trim(),
            RootDepartmentCode: string.IsNullOrWhiteSpace(configuration["BOOTSTRAP_ROOT_DEPT_CODE"])
                ? "HQ"
                : configuration["BOOTSTRAP_ROOT_DEPT_CODE"]!.Trim(),
            RootDepartmentName: string.IsNullOrWhiteSpace(configuration["BOOTSTRAP_ROOT_DEPT_NAME"])
                ? "总部"
                : configuration["BOOTSTRAP_ROOT_DEPT_NAME"]!.Trim());

        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<ApplicationRole>>();

        var timeProvider = scope.ServiceProvider.GetService<TimeProvider>() ?? TimeProvider.System;
        var result = await ExecuteAsync(db, userManager, roleManager, options, timeProvider.GetUtcNow().UtcDateTime, ct);
        if (!result.Succeeded)
        {
            LogBootstrapFailed(logger, result.ErrorMessage);
        }
        else
        {
            LogBootstrapCompleted(logger, options.UserName, result.AdminUserId);
        }

        return result;
    }

    public static async Task<BootstrapResult> ExecuteAsync(
        AppDbContext db,
        UserManager<ApplicationUser> userManager,
        RoleManager<ApplicationRole> roleManager,
        BootstrapOptions options,
        DateTime utcNow,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(options.UserName) || string.IsNullOrWhiteSpace(options.Password))
        {
            return new BootstrapResult(false, false, "UserName and Password are required.");
        }

        var existingAdminRole = await db.Roles
            .AsNoTracking()
            .FirstOrDefaultAsync(r => r.NormalizedName == SystemAdminNormalizedRoleName, ct);

        if (existingAdminRole is not null)
        {
            var hasAdminUser = await db.UserRoles
                .AsNoTracking()
                .AnyAsync(ur => ur.RoleId == existingAdminRole.Id, ct);

            if (hasAdminUser)
            {
                return new BootstrapResult(
                    Succeeded: false,
                    AlreadyInitialized: true,
                    ErrorMessage: "A SystemAdmin user already exists. --bootstrap-admin is one-time only.");
            }
        }

        var existingByName = await userManager.FindByNameAsync(options.UserName);
        if (existingByName is not null)
        {
            return new BootstrapResult(
                Succeeded: false,
                AlreadyInitialized: false,
                ErrorMessage: $"User '{options.UserName}' already exists.");
        }

        var useTransaction = db.Database.IsRelational() && db.Database.CurrentTransaction is null;
        await using var transaction = useTransaction
            ? await db.Database.BeginTransactionAsync(ct)
            : null;

        // 1. Ensure root department
        var rootDept = await db.Departments
            .FirstOrDefaultAsync(d => d.Code == options.RootDepartmentCode, ct);
        if (rootDept is null)
        {
            rootDept = new Department
            {
                Id = Guid.CreateVersion7(),
                Code = options.RootDepartmentCode,
                Name = options.RootDepartmentName,
                ParentId = null,
                SortOrder = 0,
                IsActive = true,
                CreatedAtUtc = utcNow,
                UpdatedAtUtc = utcNow
            };
            db.Departments.Add(rootDept);
            await db.SaveChangesAsync(ct);
        }

        // 2. Ensure SystemAdmin role & standard SoD-compliant grants
        var adminRole = await roleManager.FindByNameAsync(SystemAdminRoleName);
        if (adminRole is null)
        {
            adminRole = new ApplicationRole
            {
                Id = Guid.CreateVersion7(),
                Name = SystemAdminRoleName,
                Description = "系统管理员（默认无费用与审计权限）",
                IsSystemProtected = true,
                CreatedAtUtc = utcNow,
                UpdatedAtUtc = utcNow
            };
            var roleResult = await roleManager.CreateAsync(adminRole);
            if (!roleResult.Succeeded)
            {
                return new BootstrapResult(
                    false,
                    false,
                    $"Failed to create SystemAdmin role: {string.Join("; ", roleResult.Errors.Select(e => e.Description))}");
            }
        }

        var existingGrants = await db.RolePermissionGrants
            .Where(g => g.RoleId == adminRole.Id)
            .Select(g => g.PermissionCode)
            .ToListAsync(ct);
        var existingGrantSet = existingGrants.ToHashSet(StringComparer.Ordinal);

        foreach (var permissionCode in SystemAdminPermissions)
        {
            if (existingGrantSet.Add(permissionCode))
            {
                db.RolePermissionGrants.Add(new RolePermissionGrant
                {
                    Id = Guid.CreateVersion7(),
                    RoleId = adminRole.Id,
                    PermissionCode = permissionCode,
                    ScopeType = DataScopeType.Company,
                    IncludeSubDepartments = false
                });
            }
        }

        await db.SaveChangesAsync(ct);

        // 3. Create initial SystemAdmin user
        var user = new ApplicationUser
        {
            Id = Guid.CreateVersion7(),
            UserName = options.UserName,
            Email = options.Email ?? $"{options.UserName}@localhost",
            EmailConfirmed = true,
            DisplayName = options.DisplayName,
            DepartmentId = rootDept.Id,
            IsActive = true,
            CreatedAtUtc = utcNow,
            UpdatedAtUtc = utcNow
        };

        var createUserResult = await userManager.CreateAsync(user, options.Password);
        if (!createUserResult.Succeeded)
        {
            return new BootstrapResult(
                false,
                false,
                $"Failed to create bootstrap admin user: {string.Join("; ", createUserResult.Errors.Select(e => e.Description))}");
        }

        var addRoleResult = await userManager.AddToRoleAsync(user, SystemAdminRoleName);
        if (!addRoleResult.Succeeded)
        {
            return new BootstrapResult(
                false,
                false,
                $"Failed to assign SystemAdmin role: {string.Join("; ", addRoleResult.Errors.Select(e => e.Description))}");
        }

        if (transaction is not null)
        {
            await transaction.CommitAsync(ct);
        }

        return new BootstrapResult(true, false, null, user.Id);
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "BOOTSTRAP_ADMIN_USERNAME and BOOTSTRAP_ADMIN_PASSWORD must be provided for --bootstrap-admin.")]
    private static partial void LogMissingBootstrapCredentials(ILogger logger);

    [LoggerMessage(Level = LogLevel.Error, Message = "Production admin bootstrap failed: {ErrorMessage}")]
    private static partial void LogBootstrapFailed(ILogger logger, string? errorMessage);

    [LoggerMessage(Level = LogLevel.Information, Message = "Production admin bootstrap completed: UserName={UserName}, AdminUserId={AdminUserId}.")]
    private static partial void LogBootstrapCompleted(ILogger logger, string userName, Guid? adminUserId);
}
