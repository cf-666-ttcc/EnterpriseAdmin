using EnterpriseAdmin.Api.Modules.Jobs.Dtos;

namespace EnterpriseAdmin.Api.Modules.Jobs.Services;

public sealed record StageJobCommand<TPayload>(
    Guid OwnerId,
    string JobType,
    TPayload Payload,
    string? DeduplicationKey = null,
    string? CorrelationId = null);

public sealed record ExistingJobQuery(Guid OwnerId, string JobType, string DeduplicationKey);

public sealed record FileListCommand(Guid UserId, FileListFilters Filters);

public sealed record UserFileCommand(Guid UserId, Guid FileId, string TraceId);

public sealed record AvatarPreviewQuery(Guid ViewerUserId, Guid FileId);
