using EnterpriseAdmin.Api.Modules.Organization.Dtos;

namespace EnterpriseAdmin.Api.Modules.Organization.Services;

/// <summary>Maps the Organization-owned user read model into its public summary DTO.</summary>
internal static class UserSummaryMapper
{
    public static UserSummaryDto Map(UserSummaryMappingInput input)
    {
        var user = input.User;
        var now = input.UtcNow ?? DateTimeOffset.UtcNow;
        var isLockedOut = user.LockoutEnd.HasValue && user.LockoutEnd.Value > now;
        return new(
            user.Id,
            user.UserName ?? string.Empty,
            user.DisplayName,
            user.Email,
            user.DepartmentId,
            input.DepartmentName,
            user.IsActive,
            input.Roles.Where(role => !string.IsNullOrEmpty(role)).Order(StringComparer.OrdinalIgnoreCase).ToList(),
            user.CreatedAtUtc,
            user.PositionId,
            input.PositionName,
            isLockedOut,
            isLockedOut ? user.LockoutEnd!.Value.UtcDateTime : null,
            user.MustChangePassword,
            user.PasswordChangedAtUtc);
    }
}
