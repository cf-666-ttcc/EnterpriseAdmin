namespace EnterpriseAdmin.Api.Common.Identity;

public sealed record IdentityRoleAssignment(Guid UserId, string RoleName);

public sealed record IdentityRoleLookup(Guid Id, string Name);

public interface IUserDirectoryReader
{
    Task<string> GetDisplayNameAsync(Guid userId, CancellationToken ct);
    Task<UserDirectoryEntry?> FindAsync(Guid userId, CancellationToken ct) => Task.FromResult<UserDirectoryEntry?>(null);
}

public sealed record UserDirectoryEntry(Guid Id, Guid? DepartmentId);

public sealed record AudienceSelection(bool All, IReadOnlyCollection<Guid> DepartmentIds, IReadOnlyCollection<Guid> RoleIds, IReadOnlyCollection<Guid> UserIds);

public sealed record AudienceMember(Guid UserId, string Name, Guid? DepartmentId);

public sealed record AudienceResolution(
    IReadOnlyList<Guid> MissingDepartmentIds,
    IReadOnlyList<Guid> MissingRoleIds,
    IReadOnlyList<AudienceMember> Members);

public interface IAudienceDirectory
{
    Task<AudienceResolution> ResolveAsync(AudienceSelection selection, CancellationToken ct);
}

public interface IUserAccountStatusReader
{
    Task<bool> IsActiveAsync(Guid userId, CancellationToken ct);
}

public sealed record ProfileAccountSnapshot(
    Guid Id,
    DateTime CreatedAtUtc,
    string? PositionName,
    Guid? AvatarFileId,
    Guid AvatarRowVersion);

public sealed record AvatarAccountSnapshot(
    Guid Id,
    DateTime CreatedAtUtc,
    Guid? PositionId,
    string? PositionName,
    Guid? AvatarFileId,
    Guid AvatarRowVersion);

public interface IProfileAccountAccess
{
    Task<ProfileAccountSnapshot?> GetProfileAsync(Guid userId, CancellationToken ct);
    Task<AvatarAccountSnapshot?> GetAvatarForUpdateAsync(Guid userId, CancellationToken ct);
    Task<Guid?> SetAvatarAsync(Guid userId, Guid? fileId, Guid expectedRowVersion, DateTime updatedAtUtc, CancellationToken ct);
}

/// <summary>Read-only role data shared by user administration and permission management.</summary>
public interface IIdentityRoleReader
{
    Task<IReadOnlyList<IdentityRoleAssignment>> GetAssignmentsAsync(
        IReadOnlyCollection<Guid> userIds,
        bool orderByRoleName,
        CancellationToken ct);

    Task<IReadOnlyList<IdentityRoleLookup>> FindByIdsAsync(IReadOnlyCollection<Guid> roleIds, CancellationToken ct);

    Task<IReadOnlyList<IdentityRoleLookup>> FindByNormalizedNamesAsync(
        IReadOnlyCollection<string> normalizedNames,
        CancellationToken ct);

    Task<IReadOnlyList<string>> GetPermissionCodesForRolesAsync(
        IReadOnlyCollection<string> normalizedRoleNames,
        CancellationToken ct);

    Task<IReadOnlyList<Guid>> GetActiveSystemAdminIdsAsync(CancellationToken ct);
}
