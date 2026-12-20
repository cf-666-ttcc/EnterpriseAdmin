using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Common.Identity;
using Microsoft.AspNetCore.Identity;

namespace EnterpriseAdmin.Api.Modules.Organization.Services;

/// <summary>Organization-owned role and Identity guardrails shared by user command handlers.</summary>
internal static class UserIdentityPolicy
{
    private const string SystemAdminRoleName = "SystemAdmin";

    public static async Task<List<string>> ResolveTargetRoleNamesAsync(
        IIdentityRoleReader identityRoles,
        IReadOnlyList<string>? roleNames,
        IReadOnlyList<Guid>? roleIds,
        CancellationToken ct)
    {
        var resolved = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (roleIds is { Count: > 0 })
        {
            var distinctIds = roleIds.Distinct().ToList();
            var matched = await identityRoles.FindByIdsAsync(distinctIds, ct);
            if (matched.Count != distinctIds.Count)
            {
                throw ApiException.BadRequest("ROLE_NOT_FOUND", "包含不存在的角色 ID");
            }

            foreach (var role in matched)
            {
                if (!string.IsNullOrWhiteSpace(role.Name)) resolved.Add(role.Name);
            }
        }

        if (roleNames is { Count: > 0 })
        {
            var normalizedLookup = roleNames
                .Where(name => !string.IsNullOrWhiteSpace(name))
                .Select(name => name.Trim().ToUpperInvariant())
                .Distinct(StringComparer.Ordinal)
                .ToList();
            var existing = await identityRoles.FindByNormalizedNamesAsync(normalizedLookup, ct);
            if (existing.Count != normalizedLookup.Count)
            {
                throw ApiException.BadRequest("ROLE_NOT_FOUND", "包含不存在的角色名称");
            }

            foreach (var role in existing)
            {
                if (!string.IsNullOrWhiteSpace(role.Name)) resolved.Add(role.Name);
            }
        }

        return resolved.ToList();
    }

    public static void EnsureCanModifyTargetUser(
        IReadOnlyList<string> actorRoles,
        IReadOnlyList<string> targetCurrentRoles)
    {
        var isSysAdmin = actorRoles.Contains(SystemAdminRoleName, StringComparer.OrdinalIgnoreCase);
        if (!isSysAdmin && targetCurrentRoles.Contains(SystemAdminRoleName, StringComparer.OrdinalIgnoreCase))
        {
            throw ApiException.Forbidden("SYSTEM_ADMIN_PROTECTED", "仅系统管理员可修改系统管理员账号");
        }
    }

    public static void EnsureCanDelegateRoles(UserRoleDelegationCheck check)
    {
        var isSysAdmin = check.ActorRoles.Contains(SystemAdminRoleName, StringComparer.OrdinalIgnoreCase);
        if (!isSysAdmin && check.TargetRoles.Contains(SystemAdminRoleName, StringComparer.OrdinalIgnoreCase))
        {
            throw ApiException.Forbidden("ROLE_DELEGATION_FORBIDDEN", "仅系统管理员可授予系统管理员角色");
        }
    }

    public static void EnsureNotLastActiveAdmin(LastActiveAdminCheck check)
    {
        if (check.ActiveAdminIds.Contains(check.TargetUserId) && check.ActiveAdminIds.Count <= 1)
        {
            throw ApiException.Conflict("LAST_SYSTEM_ADMIN_PROTECTED", "系统必须至少保留一名启用状态的系统管理员");
        }
    }

    public static void EnsureIdentitySucceeded(IdentityResult result, string code, string title)
    {
        if (!result.Succeeded)
        {
            throw ApiException.Conflict(code, title, string.Join("；", result.Errors.Select(error => error.Description)));
        }
    }
}
