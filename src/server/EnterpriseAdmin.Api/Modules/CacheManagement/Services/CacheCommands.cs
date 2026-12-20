using EnterpriseAdmin.Api.Modules.CacheManagement.Dtos;

namespace EnterpriseAdmin.Api.Modules.CacheManagement.Services;

public sealed record CacheRegionCommand(Guid UserId, string RegionKey, string? TraceId = null);

public sealed record EvictCacheTargetCommand(
    Guid UserId,
    string RegionKey,
    EvictCacheTargetRequest Request,
    string TraceId);

public sealed record CacheOperationCommand(Guid UserId, string TraceId);
