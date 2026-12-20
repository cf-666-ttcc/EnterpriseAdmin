using EnterpriseAdmin.Api.Modules.Profile.Dtos;

namespace EnterpriseAdmin.Api.Modules.Profile.Services;

public sealed record UpdateAvatarCommand(Guid UserId, UpdateAvatarRequest Request, string TraceId);

public sealed record DeleteAvatarCommand(Guid UserId, Guid RowVersion, string TraceId);

public sealed record PatchPreferenceGroupCommand(Guid UserId, string Group, PatchPreferenceGroupRequest Request);

internal sealed record UnlinkedFilesCleanup(IEnumerable<Guid> FileIds, DateTime UtcNow);
