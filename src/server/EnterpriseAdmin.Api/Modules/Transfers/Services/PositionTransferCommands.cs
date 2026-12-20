using EnterpriseAdmin.Api.Modules.Jobs.Contracts;
using EnterpriseAdmin.Api.Modules.Jobs.Services;
using EnterpriseAdmin.Api.Modules.Permissions;
using EnterpriseAdmin.Api.Modules.Transfers.Dtos;

namespace EnterpriseAdmin.Api.Modules.Transfers.Services;

internal sealed record TransferAccessQuery(Guid Owner, bool Export);

internal sealed record PositionImportReadCommand(
    Guid Owner,
    Guid FileId,
    string Version,
    EffectiveDataScope Scope,
    Guid? ConfirmedBatchId = null);

internal sealed record PositionImportCommitCommand(
    Guid OwnerId,
    Guid JobId,
    Guid BatchId,
    string? CorrelationId);

public sealed record PositionBatchQuery(Guid Owner, Guid BatchId);

internal sealed record TransferScopeCoverageQuery(
    EffectiveDataScope Scope,
    ExportScopeSnapshot Snapshot,
    Guid? DepartmentId);

public sealed record PreviewPositionImportCommand(Guid Owner, ImportRequest Input, string TraceId);

public sealed record PositionImportReportCommand(Guid Owner, Guid BatchId, string? TraceId);

public sealed record ConfirmPositionImportCommand(
    Guid Owner,
    Guid BatchId,
    ConfirmImport Input,
    string TraceId);

public sealed record ExportPositionsCommand(Guid Owner, PositionExport Input, string? TraceId);

internal sealed record AuthorizePositionImportRetryQuery(Guid OwnerId, Guid BatchId);

internal sealed record PositionJobResultAccessQuery(
    Guid OwnerId,
    string JobType,
    IReadOnlyList<JobResultRequest> Results);
