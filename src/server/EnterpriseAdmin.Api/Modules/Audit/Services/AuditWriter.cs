using System.Text.Json;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Audit.Entities;

namespace EnterpriseAdmin.Api.Modules.Audit.Services;

public interface IAuditWriter
{
    void Stage(
        Guid? actorId,
        string actorName,
        string action,
        string resourceType,
        string? resourceId,
        string outcome,
        string traceId,
        IDictionary<string, object?>? metadata = null);
}

/// <summary>
/// Stages audit events in the current AppDbContext so successful business actions commit atomically
/// with their audit trail. Only allowlisted metadata keys are serialized to prevent credential leakage.
/// </summary>
public sealed class AuditWriter : IAuditWriter
{
    private static readonly HashSet<string> AllowedMetadataKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "amount",
        "currency",
        "departmentId",
        "fromStatus",
        "toStatus",
        "reason",
        "userName",
        "roleName",
        "targetUserId",
        "failureCode"
    };

    private readonly AppDbContext _dbContext;

    public AuditWriter(AppDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public void Stage(
        Guid? actorId,
        string actorName,
        string action,
        string resourceType,
        string? resourceId,
        string outcome,
        string traceId,
        IDictionary<string, object?>? metadata = null)
    {
        string? sanitizedJson = null;
        if (metadata is { Count: > 0 })
        {
            var filtered = metadata
                .Where(kv => AllowedMetadataKeys.Contains(kv.Key) && kv.Value is not null)
                .ToDictionary(kv => kv.Key, kv => kv.Value);

            if (filtered.Count > 0)
            {
                sanitizedJson = JsonSerializer.Serialize(filtered);
            }
        }

        _dbContext.AuditEvents.Add(new AuditEvent
        {
            Id = Guid.NewGuid(),
            ActorId = actorId,
            ActorName = actorName,
            Action = action,
            ResourceType = resourceType,
            ResourceId = resourceId,
            Outcome = outcome,
            TraceId = traceId,
            MetadataJson = sanitizedJson,
            CreatedAtUtc = DateTime.UtcNow
        });
    }
}
