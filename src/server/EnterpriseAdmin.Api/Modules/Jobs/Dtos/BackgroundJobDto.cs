using EnterpriseAdmin.Api.Common.OpenApi;
using EnterpriseAdmin.Api.Modules.Jobs.Entities;

namespace EnterpriseAdmin.Api.Modules.Jobs.Dtos;

public sealed record BackgroundJobDto(
    Guid Id,
    string JobType,
    [property: OpenApiStringEnum(typeof(BackgroundJobStatus))] string Status,
    int Progress,
    Guid? ResultFileId,
    string? ErrorMessage,
    DateTime CreatedAtUtc,
    DateTime UpdatedAtUtc,
    bool CanDownloadResult = false);

public sealed record JobDownloadResult(Stream Stream, string ContentType, string FileName);
