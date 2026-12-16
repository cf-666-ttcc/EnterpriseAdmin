using EnterpriseAdmin.Api.Common.Errors;

namespace EnterpriseAdmin.Api.Modules.Profile.Entities;

public sealed class UserPreference : IConcurrencyConflictEntity
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public string Group { get; set; } = string.Empty;
    public int SchemaVersion { get; set; } = 1;
    public string ValuesJson { get; set; } = "{}";
    public Guid RowVersion { get; set; } = Guid.NewGuid();
    public DateTime CreatedAtUtc { get; set; }
    public DateTime UpdatedAtUtc { get; set; }

    public string ConcurrencyErrorCode => "PREFERENCE_VERSION_CONFLICT";
    public string ConcurrencyErrorTitle => "个人偏好已变更";
    public string ConcurrencyErrorDetail => "该分组偏好已在其他设备或会话中被修改，请重新加载后再保存。";
}
