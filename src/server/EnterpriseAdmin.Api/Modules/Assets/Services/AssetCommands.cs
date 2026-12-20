using EnterpriseAdmin.Api.Modules.Assets.Dtos;

namespace EnterpriseAdmin.Api.Modules.Assets.Services;

public sealed record AssetListQuery(Guid UserId, string? Keyword, bool? IsActive, int Page, int PageSize);

public sealed record AssetLookupQuery(Guid UserId, Guid AssetId);

public sealed record CreateAssetCommand(Guid UserId, string TraceId, CreateAssetRequest Request);

public sealed record UpdateAssetCommand(Guid UserId, string TraceId, Guid AssetId, UpdateAssetRequest Request);

public sealed record DeactivateAssetCommand(Guid UserId, string TraceId, Guid AssetId, DeactivateAssetRequest Request);

public sealed record DeleteAssetCommand(Guid UserId, string TraceId, Guid AssetId, string? RowVersion);
