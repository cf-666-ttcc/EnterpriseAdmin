using EnterpriseAdmin.Api.Modules.Organization.Dtos;
using EnterpriseAdmin.Api.Common.Authorization;

namespace EnterpriseAdmin.Api.Modules.Organization.Contracts;

public sealed record PositionExportRow
{
    public Guid Id { get; init; }
    public required string Code { get; init; }
    public required string Name { get; init; }
    public required string Department { get; init; }
    public int SortOrder { get; init; }
}

public sealed record PositionCodeResolutionQuery(string[] Departments, string[] Codes, EffectiveDataScope Scope);

public sealed record PositionQueryContext(
    UserAuthContext Actor,
    EffectiveDataScope Scope,
    PositionListFilters Filters);

public sealed record PositionExportQuery(PositionQueryContext Context);

public sealed record StagePositionCreationCommand(
    Guid Owner,
    string ActorName,
    string TraceId,
    CreatePositionRequest Request);

public interface IPositionOperations
{
    Task<(Dictionary<string, Guid> Departments, HashSet<string> UsedCodes)> ResolveCodesAsync(
        PositionCodeResolutionQuery query, CancellationToken ct);
    IQueryable<PositionExportRow> QueryForExport(PositionExportQuery query);
    Guid StageCreation(StagePositionCreationCommand command);
}
