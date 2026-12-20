namespace EnterpriseAdmin.Api.Modules.Audit.Contracts;

public static class AuditExportContract
{
    public const string JobType = "audit.export";
    public const string PermissionCode = "audit.read";
}

public sealed record AuditExportJobPayload(
    string? Action,
    string? TraceId,
    Guid? ActorId,
    string? ActorName,
    string? ResourceType,
    string? ResourceId,
    string? Outcome,
    string? ClientIp,
    DateTime? FromUtc,
    DateTime? ToUtc);

public interface IAuditExportEnqueuer
{
    Task<Guid> EnqueueAsync(
        Guid ownerId,
        AuditEventExportFilters filters,
        string correlationId,
        CancellationToken ct);
}
