using System.Text.Encodings.Web;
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
    private static readonly JsonSerializerOptions SafeJsonOptions = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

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
        "failureCode",
        "jobType",
        "fileId",
        "settingKey"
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
                sanitizedJson = Truncate(JsonSerializer.Serialize(filtered, SafeJsonOptions), 4000);
            }
        }

        _dbContext.AuditEvents.Add(new AuditEvent
        {
            Id = Guid.NewGuid(),
            ActorId = actorId,
            ActorName = Truncate(actorName, 100) ?? string.Empty,
            Action = Truncate(action, 100) ?? string.Empty,
            ResourceType = Truncate(resourceType, 100) ?? string.Empty,
            ResourceId = Truncate(resourceId, 100),
            Outcome = Truncate(outcome, 32) ?? string.Empty,
            TraceId = Truncate(traceId, 128) ?? string.Empty,
            MetadataJson = sanitizedJson,
            CreatedAtUtc = DateTime.UtcNow
        });
    }

    private static string? Truncate(string? value, int maxLength)
    {
        if (string.IsNullOrEmpty(value) || value.Length <= maxLength)
        {
            return value;
        }

        return value[..maxLength];
    }
}
