using EnterpriseAdmin.Api.Modules.Announcements.Dtos;
using EnterpriseAdmin.Api.Modules.Announcements.Entities;

namespace EnterpriseAdmin.Api.Modules.Announcements.Services;

public sealed record AnnouncementListFilters(int? Page = null, int? PageSize = null);

public sealed record AnnouncementListCommand(Guid Owner, AnnouncementListFilters Filters);

public sealed record AnnouncementLookupQuery(Guid UserId, Guid AnnouncementId);

public sealed record AnnouncementReceiptsCommand(
    Guid Owner,
    Guid AnnouncementId,
    int? Page,
    int? PageSize);

public sealed record RecentAnnouncementQuery(Guid UserId, int? Limit);

public sealed record SaveAnnouncementCommand(Guid Owner, Guid? AnnouncementId, Draft Draft, string TraceId);

public sealed record PublishAnnouncementCommand(Guid Owner, Guid AnnouncementId, PublishInput Input, string TraceId);

public sealed record ScheduleAnnouncementCommand(
    Guid Owner,
    Guid AnnouncementId,
    ScheduleAnnouncementInput Input,
    string TraceId);

public sealed record CancelAnnouncementScheduleCommand(
    Guid Owner,
    Guid AnnouncementId,
    Guid VersionId,
    string TraceId);

public sealed record ExecuteScheduledAnnouncementCommand(Guid AnnouncementId, Guid ScheduledVersion);

public sealed record WithdrawAnnouncementCommand(
    Guid Owner,
    Guid AnnouncementId,
    Guid VersionId,
    string TraceId);

public sealed record AcknowledgeAnnouncementCommand(
    Guid UserId,
    Guid AnnouncementId,
    Guid VersionId,
    string TraceId);

public sealed record AnnouncementAttachmentQuery(Guid UserId, Guid AnnouncementId, Guid FileId);

public sealed record AuthorizeAnnouncementDeliveryRetryQuery(Guid ActorId, Guid AnnouncementId);

public sealed record AnnouncementDeliveryCommand(Guid AnnouncementId, Guid JobId, Guid PublisherId);

internal sealed record AnnouncementScopeQuery(Guid Owner, EffectiveDataScope Scope);

internal sealed record FindAnnouncementQuery(Guid Owner, EffectiveDataScope Scope, Guid AnnouncementId);

internal sealed record AnnouncementSummaryQuery(Announcement Announcement, bool CanEdit);

internal sealed record AnnouncementStatus(
    DateTime? PublishedAtUtc,
    DateTime? WithdrawnAtUtc,
    DateTime? ScheduledAtUtc,
    DateTime? ScheduledCancelledAtUtc,
    DateTime? PublishExpiresAtUtc,
    DateTime? PublishFailedAtUtc);
