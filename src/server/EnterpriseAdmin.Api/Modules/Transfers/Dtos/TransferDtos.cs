using EnterpriseAdmin.Api.Common.OpenApi;
using EnterpriseAdmin.Api.Modules.Organization.Dtos;
using EnterpriseAdmin.Api.Modules.Permissions;

namespace EnterpriseAdmin.Api.Modules.Transfers.Dtos;

public sealed record ImportRequest(Guid FileId, string Version);
public sealed record ConfirmImport(Guid FileId, string Version, string Digest);
public sealed record RowError(long Line, string Field, string Code, string Suggestion);
public sealed record ImportPreview(Guid Id, Guid FileId, string FileName, string Version, string Digest,
    DateTime ExpiresAtUtc, int Valid, int Invalid, RowError[] Errors, Guid? JobId, int Written);
public sealed record PositionExport(
    [property: OpenApiStringEnum("page", "selected", "all")] string Mode,
    Guid[]? Ids,
    Guid? DepartmentId,
    bool? IsActive,
    string? Keyword,
    string? SortBy,
    string? SortDir,
    string? Category = null,
    DateTime? CreatedFromUtc = null,
    DateTime? CreatedToUtc = null,
    string? Timezone = null,
    string? Locale = null);
public sealed record ScheduledPositionsExportPayload(
    Guid? DepartmentId = null,
    bool? IsActive = null,
    string? Keyword = null,
    string? Category = null,
    string? SortBy = null,
    string? SortDir = null,
    string? Timezone = null,
    string? Locale = null);
internal sealed record ExportPayload(PositionExport Filter, ExportScopeSnapshot Scope);
internal sealed record SourceRow(long Line, CreatePositionRequest Request);
internal sealed record WrittenRow(long Line, Guid PositionId);
