using EnterpriseAdmin.Api.Modules.Organization.Dtos;
using EnterpriseAdmin.Api.Modules.Permissions;
using EnterpriseAdmin.Api.Modules.Permissions.Services;

namespace EnterpriseAdmin.Api.Modules.Organization.Contracts;

public sealed record PositionExportRow
{
    public Guid Id { get; init; }
    public required string Code { get; init; }
    public required string Name { get; init; }
    public required string Department { get; init; }
    public int SortOrder { get; init; }
}

public interface IPositionOperations
{
    Task<(Dictionary<string, Guid> Departments, HashSet<string> UsedCodes)> ResolveCodesAsync(
        string[] departments, string[] codes, EffectiveDataScope scope, CancellationToken ct);
    IQueryable<PositionExportRow> QueryForExport(
        UserAuthContext actor,
        EffectiveDataScope scope,
        Guid? departmentId,
        bool? isActive,
        string? keyword,
        string? sortBy,
        string? sortDir,
        string? category = null,
        DateTime? createdFromUtc = null,
        DateTime? createdToUtc = null);
    Guid StageCreation(Guid owner, string actorName, string trace, CreatePositionRequest request);
}
