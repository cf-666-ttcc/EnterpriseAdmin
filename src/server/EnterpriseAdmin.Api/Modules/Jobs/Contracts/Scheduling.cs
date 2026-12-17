using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Jobs.Entities;

namespace EnterpriseAdmin.Api.Modules.Jobs.Contracts;

public enum ScheduleExecutionIdentity
{
    Owner = 0,
    SystemMaintenance = 1
}

public enum ScheduleMisfirePolicy
{
    Skip = 0,
    CoalesceOnce = 1,
    Expire = 2
}

public enum ScheduleOverlapPolicy
{
    Skip = 0,
    Allow = 1
}

public sealed record PayloadValidationResult(string? NormalizedJson, string? ErrorMessage = null)
{
    public bool IsValid => ErrorMessage is null;
}

public sealed record SchedulableJobSpec(
    string JobType,
    string DisplayName,
    string ModuleKey,
    int CurrentPayloadVersion,
    IReadOnlyCollection<int> SupportedPayloadVersions,
    ScheduleExecutionIdentity ExecutionIdentity,
    ScheduleMisfirePolicy DefaultMisfirePolicy,
    bool SupportsOverlap,
    bool AllowManualCreate,
    string? Description = null,
    Func<string?, PayloadValidationResult>? ValidatePayload = null);

public sealed record OneShotScheduleRequest(
    string Name,
    string JobType,
    int PayloadVersion,
    string? PayloadJson,
    DateTime RunAtUtc,
    string Timezone,
    Guid OwnerId,
    string SourceModuleKey,
    string SourceResourceType,
    string SourceResourceId,
    DateTime? ExpiresAtUtc,
    Guid CreatedById);

public interface IScheduleRegistrar
{
    Task<bool> IsAvailableAsync(CancellationToken ct);
    Task<Guid> StageOneShotScheduleAsync(AppDbContext db, OneShotScheduleRequest request, CancellationToken ct);
    Task CancelBySourceAsync(AppDbContext db, string resourceType, string resourceId, string reason, CancellationToken ct);
}

public interface IScheduleRunLifecycle
{
    Task OnJobClaimedAsync(AppDbContext db, BackgroundJob job, DateTime utcNow, CancellationToken ct);
    Task OnJobFinishedAsync(AppDbContext db, BackgroundJob job, bool succeeded, string? errorMessage, DateTime utcNow, CancellationToken ct);
    Task<int> CountActiveSchedulesForModuleAsync(AppDbContext db, string moduleKey, CancellationToken ct);
    Task PauseSchedulesForModuleAsync(AppDbContext db, string moduleKey, string reason, DateTime utcNow, CancellationToken ct);
}

public interface IScheduledResourceCallback
{
    string ResourceType { get; }
    Task OnScheduleExpiredAsync(AppDbContext db, string resourceId, string reason, DateTime utcNow, CancellationToken ct);
}
