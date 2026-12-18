using System.ComponentModel.DataAnnotations;

namespace EnterpriseAdmin.Api.Modules.Setup.Dtos;

public sealed record SetupStatusDto(
    bool RequiresSetup,
    bool SetupWizardEnabled,
    bool RequiresSetupToken,
    string Edition);

public sealed record SetupOptionalModuleDto(
    string Key,
    string DisplayName,
    IReadOnlyList<string> Dependencies,
    bool DefaultEnabled);

public sealed record SetupPreflightDto(
    bool DatabaseConnected,
    int PendingMigrationsCount,
    bool StorageWritable,
    bool DataProtectionConfigured,
    string Edition,
    IReadOnlyList<SetupOptionalModuleDto> OptionalModules);

public sealed record CompleteSetupRequest(
    [Required(ErrorMessage = "根部门编码不能为空")] [MaxLength(32)] string RootDepartmentCode,
    [Required(ErrorMessage = "根部门名称不能为空")] [MaxLength(100)] string RootDepartmentName,
    [Required(ErrorMessage = "管理员用户名不能为空")] [MaxLength(64)] string AdminUserName,
    [Required(ErrorMessage = "管理员显示名称不能为空")] [MaxLength(100)] string AdminDisplayName,
    [Required(ErrorMessage = "管理员邮箱不能为空")] [EmailAddress(ErrorMessage = "邮箱格式无效")] [MaxLength(200)] string AdminEmail,
    [Required(ErrorMessage = "管理员密码不能为空")] [MaxLength(128)] string AdminPassword,
    [Required(ErrorMessage = "站点名称不能为空")] [MaxLength(60)] string SiteName,
    [Required(ErrorMessage = "品牌主色不能为空")] [MaxLength(16)] string PrimaryColor,
    [Required(ErrorMessage = "默认语言不能为空")] [MaxLength(16)] string DefaultLocale,
    [Required(ErrorMessage = "默认时区不能为空")] [MaxLength(64)] string DefaultTimezone,
    IReadOnlyList<string>? EnabledOptionalModuleKeys = null);

public sealed record CompleteSetupResultDto(
    Guid AdminUserId,
    string AdminUserName,
    int InitializedMenusCount,
    IReadOnlyList<string> EnabledModules);
