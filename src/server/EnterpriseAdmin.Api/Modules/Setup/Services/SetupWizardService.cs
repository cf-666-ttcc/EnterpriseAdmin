using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Common.Modules;
using EnterpriseAdmin.Api.Common.Observability;
using EnterpriseAdmin.Api.Common.Persistence;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Audit.Contracts;
using EnterpriseAdmin.Api.Modules.Audit.Services;
using EnterpriseAdmin.Api.Modules.ModuleManagement.Entities;
using EnterpriseAdmin.Api.Modules.Organization.Entities;
using EnterpriseAdmin.Api.Modules.Permissions.Entities;
using EnterpriseAdmin.Api.Modules.Permissions.Services;
using EnterpriseAdmin.Api.Modules.Setup.Dtos;
using EnterpriseAdmin.Api.Modules.System.Domain;
using EnterpriseAdmin.Api.Modules.System.Dtos;
using EnterpriseAdmin.Api.Modules.System.Entities;
using EnterpriseAdmin.Api.Modules.System.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace EnterpriseAdmin.Api.Modules.Setup.Services;

/// <summary>
/// Process-wide irreversible latch caching initialized state once any SystemAdmin exists.
/// </summary>
public sealed class SetupStateCache
{
    private volatile bool _isInitialized;

    public bool IsInitialized => _isInitialized;

    public void MarkInitialized() => _isInitialized = true;
}

public sealed class SetupWizardService
{
    public const string SetupTokenHeaderName = "X-Setup-Token";
    public const int MinimumSetupTokenLength = 24;

    private readonly AppDbContext _dbContext;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly RoleManager<ApplicationRole> _roleManager;
    private readonly SystemSettingValidator _settingValidator;
    private readonly IAuditWriter _auditWriter;
    private readonly IConfiguration _configuration;
    private readonly IHostEnvironment _environment;
    private readonly SetupStateCache _stateCache;
    private readonly FileStorageHealthCheck? _fileStorageHealthCheck;
    private readonly SystemSettingsService? _settingsService;
    private readonly ISecurityPolicyProvider? _securityPolicy;
    private readonly IAuthCacheInvalidator? _authCacheInvalidator;
    private readonly TimeProvider _timeProvider;

    public SetupWizardService(
        AppDbContext dbContext,
        UserManager<ApplicationUser> userManager,
        RoleManager<ApplicationRole> roleManager,
        SystemSettingValidator settingValidator,
        IAuditWriter auditWriter,
        IConfiguration configuration,
        IHostEnvironment environment,
        SetupStateCache stateCache,
        FileStorageHealthCheck? fileStorageHealthCheck = null,
        SystemSettingsService? settingsService = null,
        ISecurityPolicyProvider? securityPolicy = null,
        IAuthCacheInvalidator? authCacheInvalidator = null,
        TimeProvider? timeProvider = null)
    {
        _dbContext = dbContext;
        _userManager = userManager;
        _roleManager = roleManager;
        _settingValidator = settingValidator;
        _auditWriter = auditWriter;
        _configuration = configuration;
        _environment = environment;
        _stateCache = stateCache;
        _fileStorageHealthCheck = fileStorageHealthCheck;
        _settingsService = settingsService;
        _securityPolicy = securityPolicy;
        _authCacheInvalidator = authCacheInvalidator;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public async Task<SetupStatusDto> GetStatusAsync(CancellationToken ct)
    {
        var initialized = await IsInitializedAsync(ct);
        if (initialized)
        {
            return new SetupStatusDto(
                RequiresSetup: false,
                SetupWizardEnabled: false,
                RequiresSetupToken: false,
                Edition: ModuleCatalog.Edition);
        }

        var (enabled, requiresToken) = ResolveGateMode();
        return new SetupStatusDto(
            RequiresSetup: true,
            SetupWizardEnabled: enabled,
            RequiresSetupToken: requiresToken,
            Edition: ModuleCatalog.Edition);
    }

    public async Task<SetupPreflightDto> PreflightAsync(string? providedToken, CancellationToken ct)
    {
        await ValidateSetupGateAsync(providedToken, ct);

        var isRelational = _dbContext.Database.IsRelational();
        var databaseConnected = !isRelational || await _dbContext.Database.CanConnectAsync(ct);
        var pendingMigrationsCount = isRelational && databaseConnected
            ? (await _dbContext.Database.GetPendingMigrationsAsync(ct)).Count()
            : 0;

        var storageWritable = true;
        if (_fileStorageHealthCheck is not null)
        {
            var health = await _fileStorageHealthCheck.CheckHealthAsync(new HealthCheckContext(), ct);
            storageWritable = health.Status == HealthStatus.Healthy;
        }

        var dataProtectionKeysDir = _configuration["DataProtection:KeysDirectory"]
            ?? _configuration["DataProtection:KeysPath"]
            ?? _configuration["DATA_PROTECTION_KEYS_DIR"];
        var dataProtectionConfigured = _environment.IsDevelopment()
            || !string.IsNullOrWhiteSpace(dataProtectionKeysDir);

        var optionalModules = ModuleCatalog.All
            .Where(m => !m.IsRequired)
            .OrderBy(m => m.Key, StringComparer.Ordinal)
            .Select(m => new SetupOptionalModuleDto(
                m.Key,
                m.DisplayName,
                m.Dependencies ?? [],
                DefaultEnabled: true))
            .ToList();

        return new SetupPreflightDto(
            databaseConnected,
            pendingMigrationsCount,
            storageWritable,
            dataProtectionConfigured,
            ModuleCatalog.Edition,
            optionalModules);
    }

    public async Task<CompleteSetupResultDto> CompleteAsync(
        CompleteSetupRequest request,
        string? providedToken,
        string traceId,
        CancellationToken ct)
    {
        await ValidateSetupGateAsync(providedToken, ct);

        var rootDeptCode = request.RootDepartmentCode.Trim();
        var rootDeptName = request.RootDepartmentName.Trim();
        var adminUserName = request.AdminUserName.Trim();
        var adminDisplayName = request.AdminDisplayName.Trim();
        var adminEmail = request.AdminEmail.Trim();

        // Validate site settings via SystemSettingValidator (single source of truth)
        var siteName = _settingValidator.Validate(SystemSettingValidator.SiteName, request.SiteName);
        var primaryColor = _settingValidator.Validate(SystemSettingValidator.BrandPrimaryColor, request.PrimaryColor);
        var defaultLocale = _settingValidator.Validate(SystemSettingValidator.DefaultLocale, request.DefaultLocale);
        var defaultTimezone = _settingValidator.Validate(SystemSettingValidator.DefaultTimezone, request.DefaultTimezone);

        // Validate optional module selection & dependency topology
        var manifestsByKey = ModuleCatalog.All.ToDictionary(m => m.Key, StringComparer.Ordinal);
        var requiredKeys = ModuleCatalog.All.Where(m => m.IsRequired).Select(m => m.Key).ToHashSet(StringComparer.Ordinal);
        var requestedOptional = (request.EnabledOptionalModuleKeys ?? [])
            .Where(k => !string.IsNullOrWhiteSpace(k))
            .Select(k => k.Trim())
            .Distinct(StringComparer.Ordinal)
            .ToList();

        foreach (var key in requestedOptional)
        {
            if (!manifestsByKey.ContainsKey(key))
            {
                throw ApiException.BadRequest("VALIDATION_ERROR", $"未知的模块标识：{key}");
            }
        }

        var enabledModuleSet = new HashSet<string>(requiredKeys, StringComparer.Ordinal);
        enabledModuleSet.UnionWith(requestedOptional);

        foreach (var key in enabledModuleSet)
        {
            var manifest = manifestsByKey[key];
            foreach (var dep in manifest.Dependencies ?? [])
            {
                if (!enabledModuleSet.Contains(dep))
                {
                    var depName = manifestsByKey.TryGetValue(dep, out var depManifest) ? depManifest.DisplayName : dep;
                    throw ApiException.BadRequest(
                        "MODULE_DEPENDENCY_DISABLED",
                        $"启用模块「{manifest.DisplayName}」前必须同时启用其前置依赖模块「{depName}」");
                }
            }
        }

        var result = await PostgresRetry.ExecuteSerializableAsync(_dbContext, async token =>
        {
            if (await HasSystemAdminInDatabaseAsync(token))
            {
                throw ApiException.Conflict("SETUP_ALREADY_COMPLETED", "系统已完成初始化，首装向导已永久关闭");
            }

            var utcNow = _timeProvider.GetUtcNow().UtcDateTime;

            // 1. Bootstrap root department, SystemAdmin role & grants, and first SystemAdmin user
            var bootstrap = await ProductionAdminBootstrap.ExecuteAsync(
                _dbContext,
                _userManager,
                _roleManager,
                new ProductionAdminBootstrap.BootstrapOptions(
                    UserName: adminUserName,
                    Password: request.AdminPassword,
                    DisplayName: adminDisplayName,
                    Email: adminEmail,
                    RootDepartmentCode: rootDeptCode,
                    RootDepartmentName: rootDeptName),
                utcNow,
                token);

            if (bootstrap.AlreadyInitialized)
            {
                throw ApiException.Conflict("SETUP_ALREADY_COMPLETED", "系统已完成初始化，首装向导已永久关闭");
            }

            if (!bootstrap.Succeeded || !bootstrap.AdminUserId.HasValue)
            {
                throw ApiException.BadRequest("SETUP_FAILED", bootstrap.ErrorMessage ?? "首装初始化失败");
            }

            var adminUserId = bootstrap.AdminUserId.Value;

            // 2. Write initial brand & regional SystemSettings + v1 SettingRevisions
            var initialSettings = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                [SystemSettingValidator.SiteName] = siteName,
                [SystemSettingValidator.BrandPrimaryColor] = primaryColor,
                [SystemSettingValidator.DefaultLocale] = defaultLocale,
                [SystemSettingValidator.DefaultTimezone] = defaultTimezone
            };
            await UpsertInitialSettingsAsync(initialSettings, adminUserId, adminDisplayName, traceId, utcNow, token);

            // 3. Write optional ModuleState initial enabled/disabled statuses
            var existingStates = await _dbContext.ModuleStates
                .ToDictionaryAsync(m => m.ModuleKey, StringComparer.Ordinal, token);

            foreach (var manifest in ModuleCatalog.All.Where(m => !m.IsRequired))
            {
                var status = enabledModuleSet.Contains(manifest.Key)
                    ? ModuleRuntimeStatus.Enabled
                    : ModuleRuntimeStatus.Disabled;

                if (existingStates.TryGetValue(manifest.Key, out var state))
                {
                    state.Status = status;
                    state.DesiredStatus = status;
                    state.UpdatedAtUtc = utcNow;
                    state.UpdatedById = adminUserId;
                    state.UpdatedByName = adminDisplayName;
                    state.Reason = "Initial setup wizard";
                    state.RowVersion = Guid.NewGuid();
                }
                else
                {
                    _dbContext.ModuleStates.Add(new ModuleState
                    {
                        ModuleKey = manifest.Key,
                        Status = status,
                        DesiredStatus = status,
                        UpdatedAtUtc = utcNow,
                        UpdatedById = adminUserId,
                        UpdatedByName = adminDisplayName,
                        Reason = "Initial setup wizard",
                        RowVersion = Guid.NewGuid()
                    });
                }
            }

            // 4. Initialize production menus & built-in role bindings
            var menuInit = await ProductionMenuInitializer.EnsureMenusAndBuiltInRoleBindingsAsync(
                _dbContext,
                utcNow,
                preview: false,
                ct: token);

            var enabledModulesList = enabledModuleSet.OrderBy(k => k, StringComparer.Ordinal).ToList();

            // 5. Stage setup.complete audit event
            _auditWriter.Stage(new AuditEventCommand(
                adminUserId,
                adminDisplayName,
                "setup.complete",
                "SystemSetup",
                adminUserId.ToString(),
                "Success",
                traceId,
                new Dictionary<string, object?>
                {
                    ["edition"] = ModuleCatalog.Edition,
                    ["initializedMenusCount"] = menuInit.MenusCreated,
                    ["enabledModules"] = string.Join(",", enabledModulesList)
                }));

            await _dbContext.SaveChangesAsync(token);

            return new CompleteSetupResultDto(
                adminUserId,
                adminUserName,
                menuInit.MenusCreated,
                enabledModulesList);
        }, ct);

        // 6. Irreversibly lock process state and refresh caches
        _stateCache.MarkInitialized();

        if (_settingsService is not null)
        {
            await _settingsService.InvalidatePublicBrandCacheAsync(ct);
        }
        if (_securityPolicy is not null)
        {
            await _securityPolicy.InvalidateAsync(ct);
        }
        if (_authCacheInvalidator is not null)
        {
            await _authCacheInvalidator.InvalidateAsync();
        }

        return result;
    }

    private async Task<bool> IsInitializedAsync(CancellationToken ct)
    {
        if (_stateCache.IsInitialized)
        {
            return true;
        }

        if (await HasSystemAdminInDatabaseAsync(ct))
        {
            _stateCache.MarkInitialized();
            return true;
        }

        return false;
    }

    private async Task<bool> HasSystemAdminInDatabaseAsync(CancellationToken ct)
    {
        var adminRoleId = await _dbContext.Roles
            .AsNoTracking()
            .Where(r => r.NormalizedName == ProductionAdminBootstrap.SystemAdminNormalizedRoleName)
            .Select(r => (Guid?)r.Id)
            .FirstOrDefaultAsync(ct);

        if (!adminRoleId.HasValue)
        {
            return false;
        }

        return await _dbContext.UserRoles
            .AsNoTracking()
            .AnyAsync(ur => ur.RoleId == adminRoleId.Value, ct);
    }

    private (bool Enabled, bool RequiresToken) ResolveGateMode()
    {
        if (_environment.IsDevelopment())
        {
            return (Enabled: true, RequiresToken: false);
        }

        var token = GetConfiguredSetupToken();
        if (!string.IsNullOrEmpty(token) && token.Length >= MinimumSetupTokenLength)
        {
            return (Enabled: true, RequiresToken: true);
        }

        return (Enabled: false, RequiresToken: false);
    }

    private string? GetConfiguredSetupToken()
    {
        var token = _configuration["SETUP_WIZARD_TOKEN"] ?? _configuration["Setup:WizardToken"];
        return string.IsNullOrWhiteSpace(token) ? null : token.Trim();
    }

    private async Task ValidateSetupGateAsync(string? providedToken, CancellationToken ct)
    {
        if (await IsInitializedAsync(ct))
        {
            throw ApiException.Conflict("SETUP_ALREADY_COMPLETED", "系统已完成初始化，首装向导已永久关闭");
        }

        var (enabled, requiresToken) = ResolveGateMode();
        if (!enabled)
        {
            throw ApiException.Forbidden(
                "SETUP_WIZARD_DISABLED",
                "当前环境未启用 Web 首装向导，请通过 CLI --bootstrap-admin 初始化或配置足够长度的 SETUP_WIZARD_TOKEN");
        }

        if (requiresToken)
        {
            var expected = GetConfiguredSetupToken()!;
            if (string.IsNullOrWhiteSpace(providedToken) || !FixedTimeEqualsStrings(providedToken.Trim(), expected))
            {
                throw ApiException.Forbidden("SETUP_TOKEN_INVALID", "首装部署令牌无效或缺失");
            }
        }
    }

    private static bool FixedTimeEqualsStrings(string left, string right)
    {
        var leftHash = SHA256.HashData(Encoding.UTF8.GetBytes(left));
        var rightHash = SHA256.HashData(Encoding.UTF8.GetBytes(right));
        return CryptographicOperations.FixedTimeEquals(leftHash, rightHash);
    }

    private async Task UpsertInitialSettingsAsync(
        Dictionary<string, string> values,
        Guid actorUserId,
        string actorName,
        string traceId,
        DateTime utcNow,
        CancellationToken ct)
    {
        var keys = values.Keys.ToArray();
        var existing = await _dbContext.SystemSettings
            .Where(s => keys.Contains(s.Key))
            .ToDictionaryAsync(s => s.Key, StringComparer.Ordinal, ct);

        foreach (var (key, val) in values)
        {
            var def = _settingValidator.Definitions[key];
            if (existing.TryGetValue(key, out var row))
            {
                row.Value = val;
                row.UpdatedAtUtc = utcNow;
                row.UpdatedById = actorUserId;
            }
            else
            {
                _dbContext.SystemSettings.Add(new SystemSetting
                {
                    Key = key,
                    Value = val,
                    Description = def.Description,
                    UpdatedAtUtc = utcNow,
                    UpdatedById = actorUserId
                });
            }
        }

        foreach (var groupKey in new[] { SystemSettingValidator.GroupBrand, SystemSettingValidator.GroupRegional })
        {
            if (!_settingValidator.Groups.TryGetValue(groupKey, out var defs))
            {
                continue;
            }

            var currentVer = await _dbContext.SettingRevisions
                .AsNoTracking()
                .Where(r => r.Group == groupKey)
                .MaxAsync(r => (int?)r.VersionNumber, ct) ?? 0;

            var snapshot = new Dictionary<string, string?>(StringComparer.Ordinal);
            var diff = new List<SettingDiffEntry>();
            foreach (var def in defs)
            {
                var nextVal = values.TryGetValue(def.Key, out var v) ? v : def.DefaultValue;
                snapshot[def.Key] = nextVal;
                if (!string.Equals(def.DefaultValue, nextVal, StringComparison.Ordinal))
                {
                    diff.Add(new SettingDiffEntry(def.Key, def.DefaultValue, nextVal));
                }
            }

            _dbContext.SettingRevisions.Add(new SettingRevision
            {
                Id = Guid.CreateVersion7(),
                Group = groupKey,
                VersionNumber = currentVer + 1,
                ValuesJson = JsonSerializer.Serialize(snapshot),
                DiffJson = JsonSerializer.Serialize(diff),
                Reason = "Initial setup wizard",
                ActorId = actorUserId,
                ActorName = actorName,
                TraceId = traceId,
                CreatedAtUtc = utcNow
            });
        }
    }
}
