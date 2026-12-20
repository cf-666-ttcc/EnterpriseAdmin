using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Common.Modules;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Announcements.Entities;
using EnterpriseAdmin.Api.Modules.Audit.Contracts;
using EnterpriseAdmin.Api.Modules.Audit.Entities;
using EnterpriseAdmin.Api.Modules.Jobs.Contracts;
using EnterpriseAdmin.Api.Modules.System.Contracts;
using Microsoft.EntityFrameworkCore;

namespace EnterpriseAdmin.Api.Modules.Announcements.Services;

internal sealed class AnnouncementAuditTraceProvider(
    AppDbContext db,
    IAuthorizationScopeService auth,
    IInbox inbox,
    IFileReferences fileReferences,
    IAuditJobTraceReader jobTraceReader,
    IModuleStateProvider? moduleStates = null) : IAuditTraceProvider
{
    public int Order => 20;

    public async Task<AuditTraceContribution?> TryResolveAsync(AuditTraceContext context, CancellationToken ct)
    {
        var ev = context.Event;
        Guid? announcementId = null;
        Guid? hintJobId = null;
        Guid? hintScheduleRunId = null;

        if (context.Metadata.TryGetValue("scheduleRunId", out var rawRunId) && Guid.TryParse(rawRunId, out var parsedRunId))
        {
            hintScheduleRunId = parsedRunId;
        }
        if (context.Metadata.TryGetValue("jobId", out var rawMetaJobId) && Guid.TryParse(rawMetaJobId, out var parsedMetaJobId))
        {
            hintJobId = parsedMetaJobId;
        }

        if (string.Equals(ev.ResourceType, "Announcement", StringComparison.OrdinalIgnoreCase))
        {
            if (Guid.TryParse(ev.ResourceId, out var parsedAnnId))
            {
                announcementId = parsedAnnId;
            }
        }
        else if (string.Equals(ev.ResourceType, "BackgroundJob", StringComparison.OrdinalIgnoreCase)
            && Guid.TryParse(ev.ResourceId, out var bgJobId))
        {
            hintJobId = bgJobId;
            announcementId = await db.Set<Announcement>()
                .AsNoTracking()
                .Where(a => a.JobId == bgJobId)
                .Select(a => (Guid?)a.Id)
                .FirstOrDefaultAsync(ct);

            if (!announcementId.HasValue)
            {
                var runMatch = await db.Set<AnnouncementScheduleRun>()
                    .AsNoTracking()
                    .Where(r => r.DeliveryJobId == bgJobId)
                    .Select(r => new { r.AnnouncementId, r.Id })
                    .FirstOrDefaultAsync(ct);
                if (runMatch is not null)
                {
                    announcementId = runMatch.AnnouncementId;
                    hintScheduleRunId ??= runMatch.Id;
                }
            }

            if (!announcementId.HasValue)
            {
                return null;
            }
        }
        else
        {
            return null;
        }

        Guid? targetVersion = context.Metadata.TryGetValue("announcementVersion", out var rawVer) && Guid.TryParse(rawVer, out var parsedVer)
            ? parsedVer
            : null;

        if (!announcementId.HasValue)
        {
            var unlinked = new AnnouncementTraceDto(
                AnnouncementId: null,
                TargetVersion: targetVersion,
                LinkStatus: "Unrecorded",
                LifecycleStatus: "Unrecorded",
                PublishedAtUtc: null,
                WithdrawnAtUtc: null,
                ScheduledAtUtc: null,
                ScheduleTimezone: null,
                ScheduledCancelledAtUtc: null,
                PublishFailedAtUtc: null,
                PublishFailureSummary: null,
                ContentAccessStatus: "Unavailable",
                Content: null,
                ReceiptsAccessStatus: "Unavailable",
                DeliverySummary: null,
                CanOpenManagement: false,
                CanOpenPersonal: false,
                AccessibleAttachments: [],
                ScheduleRuns: [],
                DeliveryJob: null);

            return new AuditTraceContribution(
                ChainType: "Announcement",
                CorrelationStatus: "Unrecorded",
                PrimaryResourceType: "Announcement",
                PrimaryResourceId: ev.ResourceId,
                JobId: hintJobId,
                ScheduleRunId: hintScheduleRunId,
                RelatedResourceKeys: [],
                Announcement: unlinked);
        }

        var item = await db.Set<Announcement>()
            .AsNoTracking()
            .FirstOrDefaultAsync(a => a.Id == announcementId.Value, ct);

        if (item is null)
        {
            JobTraceDto? fallbackDeliveryJob = hintJobId.HasValue
                ? await jobTraceReader.GetJobTraceAsync(new JobTraceQuery(hintJobId.Value, context.ViewerUserId), ct)
                : null;

            var missing = new AnnouncementTraceDto(
                AnnouncementId: announcementId,
                TargetVersion: targetVersion,
                LinkStatus: "AnnouncementNotFound",
                LifecycleStatus: "Unrecorded",
                PublishedAtUtc: null,
                WithdrawnAtUtc: null,
                ScheduledAtUtc: null,
                ScheduleTimezone: null,
                ScheduledCancelledAtUtc: null,
                PublishFailedAtUtc: null,
                PublishFailureSummary: null,
                ContentAccessStatus: "Unavailable",
                Content: null,
                ReceiptsAccessStatus: "Unavailable",
                DeliverySummary: null,
                CanOpenManagement: false,
                CanOpenPersonal: false,
                AccessibleAttachments: [],
                ScheduleRuns: [],
                DeliveryJob: fallbackDeliveryJob);

            return new AuditTraceContribution(
                ChainType: "Announcement",
                CorrelationStatus: fallbackDeliveryJob is not null ? "Linked" : "Unrecorded",
                PrimaryResourceType: "Announcement",
                PrimaryResourceId: announcementId.Value.ToString(),
                JobId: hintJobId,
                ScheduleRunId: hintScheduleRunId,
                RelatedResourceKeys: [new("Announcement", announcementId.Value.ToString())],
                Announcement: missing);
        }

        var announcementsEnabled = moduleStates is null || await moduleStates.IsEnabledAsync(AnnouncementsModule.ModuleKey, ct);
        var filesEnabled = moduleStates is null || await moduleStates.IsEnabledAsync("files", ct);
        var viewer = await auth.GetCurrentUserContextAsync(context.ViewerUserId, ct);

        var manageScope = ScopeEvaluator.EvaluateForOperation(AnnouncementsModule.Manage, viewer.DepartmentId, viewer.Grants, viewer.AllDepartments);
        var publishScope = ScopeEvaluator.EvaluateForOperation(AnnouncementsModule.Publish, viewer.DepartmentId, viewer.Grants, viewer.AllDepartments);
        var withdrawScope = ScopeEvaluator.EvaluateForOperation(AnnouncementsModule.Withdraw, viewer.DepartmentId, viewer.Grants, viewer.AllDepartments);
        var receiptsScope = ScopeEvaluator.EvaluateForOperation(AnnouncementsModule.Receipts, viewer.DepartmentId, viewer.Grants, viewer.AllDepartments);

        var deptId = item.DepartmentId ?? Guid.Empty;
        var canManageOwn = manageScope.HasPermission && item.AuthorId == context.ViewerUserId && manageScope.CanAccess(context.ViewerUserId, item.AuthorId, deptId);
        var canPublishInScope = publishScope.HasPermission && publishScope.CanAccess(context.ViewerUserId, item.AuthorId, deptId);
        var canWithdrawInScope = withdrawScope.HasPermission && withdrawScope.CanAccess(context.ViewerUserId, item.AuthorId, deptId);
        var canReadReceiptsInScope = receiptsScope.HasPermission && receiptsScope.CanAccess(context.ViewerUserId, item.AuthorId, deptId);
        var hasAnyManagementScope = canManageOwn || canPublishInScope || canWithdrawInScope || canReadReceiptsInScope;

        var isDeliveredActiveRecipient = item.PublishedAtUtc.HasValue
            && !item.WithdrawnAtUtc.HasValue
            && await db.Set<Recipient>()
                .AsNoTracking()
                .AnyAsync(r => r.AnnouncementId == item.Id
                    && r.UserId == context.ViewerUserId
                    && r.Version == item.Version
                    && r.DeliveredAtUtc != null, ct);

        string contentAccessStatus;
        AnnouncementAuthorizedContentDto? authorizedContent = null;
        IReadOnlyList<AnnouncementAttachmentEntryDto> accessibleAttachments = [];

        if (!announcementsEnabled)
        {
            contentAccessStatus = "ModuleDisabled";
        }
        else if (canManageOwn || canPublishInScope || isDeliveredActiveRecipient)
        {
            contentAccessStatus = "Authorized";
            authorizedContent = new AnnouncementAuthorizedContentDto(
                item.Title,
                item.Summary,
                item.Body,
                item.RequireAcknowledgement,
                item.Files.Length);

            if (isDeliveredActiveRecipient && filesEnabled && item.Files.Length > 0)
            {
                var files = await fileReferences.ListAsync(new FileResource(AnnouncementsModule.Purpose, "Announcement", item.Id), ct);
                accessibleAttachments = files
                    .Select(f => new AnnouncementAttachmentEntryDto(
                        f.Id,
                        f.OriginalFileName,
                        $"/api/v1/me/announcements/{item.Id}/files/{f.Id}"))
                    .ToList();
            }
        }
        else
        {
            contentAccessStatus = "Restricted";
        }

        string receiptsAccessStatus;
        AnnouncementDeliverySummaryDto? deliverySummary = null;

        if (!announcementsEnabled)
        {
            receiptsAccessStatus = "ModuleDisabled";
        }
        else if (!item.PublishedAtUtc.HasValue)
        {
            receiptsAccessStatus = "NotPublished";
        }
        else if (!canReadReceiptsInScope)
        {
            receiptsAccessStatus = "Restricted";
        }
        else
        {
            receiptsAccessStatus = "Authorized";
            var recipients = db.Set<Recipient>().AsNoTracking().Where(r => r.AnnouncementId == item.Id);
            var isScopedPartial = !receiptsScope.IsCompanyWide;
            if (isScopedPartial)
            {
                var departments = receiptsScope.AllowedDepartmentIds.ToArray();
                recipients = recipients.Where(r => (receiptsScope.IncludeSelf && r.UserId == context.ViewerUserId)
                    || (r.DepartmentId.HasValue && departments.Contains(r.DepartmentId.Value)));
            }

            var counts = await (
                from r in recipients
                join n in inbox.ReadTimes on r.NotificationId equals n.Id into notifications
                from n in notifications.DefaultIfEmpty()
                group new { r.DeliveredAtUtc, ReadAtUtc = n != null ? n.ReadAtUtc : (DateTime?)null, r.AcknowledgedAtUtc } by 1 into g
                select new
                {
                    Total = g.Count(),
                    Delivered = g.Count(x => x.DeliveredAtUtc != null),
                    Read = g.Count(x => x.ReadAtUtc != null),
                    Acknowledged = g.Count(x => x.AcknowledgedAtUtc != null)
                }).SingleOrDefaultAsync(ct);

            deliverySummary = new AnnouncementDeliverySummaryDto(
                counts?.Total ?? 0,
                counts?.Delivered ?? 0,
                counts?.Read ?? 0,
                counts?.Acknowledged ?? 0,
                isScopedPartial);
        }

        var rawRuns = await db.Set<AnnouncementScheduleRun>()
            .AsNoTracking()
            .Where(r => r.AnnouncementId == item.Id)
            .OrderBy(r => r.CreatedAtUtc)
            .ThenBy(r => r.Id)
            .ToListAsync(ct);

        var canSeeRecipientCount = announcementsEnabled && (canReadReceiptsInScope || canPublishInScope);
        var scheduleRuns = rawRuns.Select(r => new AnnouncementScheduleRunTraceDto(
            r.Id,
            r.ScheduledVersion,
            r.PublishedVersion,
            r.Status,
            r.ScheduledAtUtc,
            r.Timezone,
            r.ExpiresAtUtc,
            r.HangfireJobId,
            r.ScheduleTraceId,
            r.ExecutionTraceId,
            r.DeliveryJobId,
            canSeeRecipientCount ? r.RecipientCount : null,
            r.FailureCode,
            SafeErrorSummary.SanitizeNullable(r.FailureSummary, SafeErrorSummary.GenericScheduleExecutionFailure, 500),
            r.CreatedAtUtc,
            r.ExecutedAtUtc,
            r.CancelledAtUtc)).ToList();

        var deliveryJobId = item.JobId
            ?? rawRuns.LastOrDefault(r => r.DeliveryJobId.HasValue)?.DeliveryJobId
            ?? hintJobId;
        JobTraceDto? deliveryJob = deliveryJobId.HasValue
            ? await jobTraceReader.GetJobTraceAsync(new JobTraceQuery(deliveryJobId.Value, context.ViewerUserId), ct)
            : null;

        var lifecycleStatus = ResolveLifecycleStatus(item);
        var resolvedScheduleRunId = hintScheduleRunId ?? rawRuns.LastOrDefault()?.Id;

        var trace = new AnnouncementTraceDto(
            AnnouncementId: item.Id,
            TargetVersion: targetVersion ?? item.Version,
            LinkStatus: "Linked",
            LifecycleStatus: lifecycleStatus,
            PublishedAtUtc: item.PublishedAtUtc,
            WithdrawnAtUtc: item.WithdrawnAtUtc,
            ScheduledAtUtc: item.ScheduledAtUtc,
            ScheduleTimezone: item.ScheduleTimezone,
            ScheduledCancelledAtUtc: item.ScheduledCancelledAtUtc,
            PublishFailedAtUtc: item.PublishFailedAtUtc,
            PublishFailureSummary: SafeErrorSummary.SanitizeNullable(item.PublishFailedReason, SafeErrorSummary.GenericScheduleExecutionFailure, 500),
            ContentAccessStatus: contentAccessStatus,
            Content: authorizedContent,
            ReceiptsAccessStatus: receiptsAccessStatus,
            DeliverySummary: deliverySummary,
            CanOpenManagement: announcementsEnabled && hasAnyManagementScope,
            CanOpenPersonal: announcementsEnabled && isDeliveredActiveRecipient,
            AccessibleAttachments: accessibleAttachments,
            ScheduleRuns: scheduleRuns,
            DeliveryJob: deliveryJob);

        var relatedKeys = new List<AuditResourceKey>
        {
            new("Announcement", item.Id.ToString())
        };
        if (deliveryJobId.HasValue)
        {
            relatedKeys.Add(new("BackgroundJob", deliveryJobId.Value.ToString()));
        }

        return new AuditTraceContribution(
            ChainType: "Announcement",
            CorrelationStatus: "Linked",
            PrimaryResourceType: "Announcement",
            PrimaryResourceId: item.Id.ToString(),
            JobId: deliveryJobId,
            ScheduleRunId: resolvedScheduleRunId,
            RelatedResourceKeys: relatedKeys,
            Announcement: trace);
    }

    public async Task<AuditEvent?> TryFindAnchorEventAsync(AuditResourceKey reference, CancellationToken ct)
    {
        if (string.Equals(reference.ResourceType, AuditReferenceTypes.Announcement, StringComparison.Ordinal)
            && Guid.TryParse(reference.ResourceId, out var announcementId))
        {
            return await FindAnchorForAnnouncementAsync(announcementId, null, ct);
        }

        if (string.Equals(reference.ResourceType, AuditReferenceTypes.AnnouncementScheduleRun, StringComparison.Ordinal)
            && Guid.TryParse(reference.ResourceId, out var runId))
        {
            var run = await db.Set<AnnouncementScheduleRun>()
                .AsNoTracking()
                .Where(r => r.Id == runId)
                .Select(r => new { r.AnnouncementId, r.ExecutionTraceId, r.ScheduleTraceId })
                .FirstOrDefaultAsync(ct);

            if (run is not null)
            {
                return await FindAnchorForAnnouncementAsync(run.AnnouncementId, run.ExecutionTraceId ?? run.ScheduleTraceId, ct);
            }
        }

        if (string.Equals(reference.ResourceType, AuditReferenceTypes.BackgroundJob, StringComparison.Ordinal)
            && Guid.TryParse(reference.ResourceId, out var jobId))
        {
            var annId = await db.Set<Announcement>()
                .AsNoTracking()
                .Where(a => a.JobId == jobId)
                .Select(a => (Guid?)a.Id)
                .FirstOrDefaultAsync(ct)
                ?? await db.Set<AnnouncementScheduleRun>()
                    .AsNoTracking()
                    .Where(r => r.DeliveryJobId == jobId)
                    .Select(r => (Guid?)r.AnnouncementId)
                    .FirstOrDefaultAsync(ct);

            if (annId.HasValue)
            {
                return await FindAnchorForAnnouncementAsync(annId.Value, null, ct);
            }
        }

        return null;
    }

    private async Task<AuditEvent?> FindAnchorForAnnouncementAsync(Guid announcementId, string? preferredTraceId, CancellationToken ct)
    {
        var idText = announcementId.ToString();
        var events = await db.AuditEvents
            .AsNoTracking()
            .Where(a => a.ResourceType == "Announcement" && a.ResourceId == idText)
            .OrderByDescending(a => a.CreatedAtUtc)
            .ThenByDescending(a => a.Id)
            .Take(30)
            .ToListAsync(ct);

        if (!string.IsNullOrWhiteSpace(preferredTraceId))
        {
            var traceMatch = events.FirstOrDefault(a => string.Equals(a.TraceId, preferredTraceId, StringComparison.Ordinal));
            if (traceMatch is not null)
            {
                return traceMatch;
            }
        }

        return events.FirstOrDefault(a => a.Action is "announcements.scheduled_publish"
                or "announcements.scheduled_publish_failed"
                or "announcements.scheduled_publish_expired"
                or "announcements.schedule"
                or AnnouncementsModule.Publish)
            ?? events.FirstOrDefault();
    }

    private static string ResolveLifecycleStatus(Announcement a)
    {
        if (a.WithdrawnAtUtc.HasValue) return "Withdrawn";
        if (a.PublishedAtUtc.HasValue) return "Published";
        if (a.PublishFailedAtUtc.HasValue)
        {
            if (a.PublishExpiresAtUtc.HasValue && a.PublishFailedAtUtc.Value >= a.PublishExpiresAtUtc.Value)
            {
                return "Expired";
            }
            return "PublishFailed";
        }
        if (a.ScheduledAtUtc.HasValue && !a.ScheduledCancelledAtUtc.HasValue)
        {
            return "ScheduledPending";
        }
        if (a.ScheduledCancelledAtUtc.HasValue)
        {
            return "ScheduleCancelled";
        }
        return "Draft";
    }
}
