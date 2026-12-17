using System.Text.Json;
using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Common.Models;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Announcements.Dtos;
using EnterpriseAdmin.Api.Modules.Announcements.Entities;
using EnterpriseAdmin.Api.Modules.Permissions;
using EnterpriseAdmin.Api.Modules.Permissions.Services;
using EnterpriseAdmin.Api.Modules.System.Contracts;
using Microsoft.EntityFrameworkCore;

namespace EnterpriseAdmin.Api.Modules.Announcements.Services;

public sealed class AnnouncementQueries(AppDbContext db, IAuthorizationScopeService auth, IInbox inbox)
{
    internal static bool IsScheduled(Announcement a) =>
        a.PublishedAtUtc == null
        && a.WithdrawnAtUtc == null
        && a.ScheduledAtUtc.HasValue
        && a.ScheduleId.HasValue
        && !a.ScheduledCancelledAtUtc.HasValue
        && !a.PublishFailedAtUtc.HasValue;

    internal static string ResolveStatus(
        DateTime? publishedAtUtc,
        DateTime? withdrawnAtUtc,
        DateTime? scheduledAtUtc,
        Guid? scheduleId,
        DateTime? scheduledCancelledAtUtc,
        DateTime? publishExpiresAtUtc,
        DateTime? publishFailedAtUtc)
    {
        if (withdrawnAtUtc.HasValue) return "Withdrawn";
        if (publishedAtUtc.HasValue) return "Published";
        if (publishFailedAtUtc.HasValue)
        {
            if (publishExpiresAtUtc.HasValue && publishFailedAtUtc.Value >= publishExpiresAtUtc.Value)
            {
                return "Expired";
            }
            return "PublishFailed";
        }
        if (scheduledAtUtc.HasValue && scheduleId.HasValue && !scheduledCancelledAtUtc.HasValue)
        {
            return "Scheduled";
        }
        return "Draft";
    }

    internal static AnnouncementDto View(Announcement a) => new(
        a.Id,
        a.Version,
        a.Title,
        a.Body,
        a.Summary,
        JsonSerializer.Deserialize<Audience>(a.AudienceJson)!,
        a.RequireAcknowledgement,
        a.Files,
        a.PublishedAtUtc,
        a.WithdrawnAtUtc,
        ResolveStatus(a.PublishedAtUtc, a.WithdrawnAtUtc, a.ScheduledAtUtc, a.ScheduleId,
            a.ScheduledCancelledAtUtc, a.PublishExpiresAtUtc, a.PublishFailedAtUtc),
        a.ScheduledAtUtc,
        a.ScheduleTimezone,
        a.ScheduleId,
        a.ScheduleRunId,
        a.JobId,
        a.ScheduledById,
        a.ScheduledCancelledAtUtc,
        a.PublishExpiresAtUtc,
        a.PublishFailedReason,
        a.PublishFailedAtUtc);

    internal static AnnouncementSummary Summary(Announcement a, bool canEdit) => new(
        a.Id,
        a.Version,
        a.Title,
        a.Summary,
        a.RequireAcknowledgement,
        a.CreatedAtUtc,
        a.PublishedAtUtc,
        a.WithdrawnAtUtc,
        canEdit,
        ResolveStatus(a.PublishedAtUtc, a.WithdrawnAtUtc, a.ScheduledAtUtc, a.ScheduleId,
            a.ScheduledCancelledAtUtc, a.PublishExpiresAtUtc, a.PublishFailedAtUtc),
        a.ScheduledAtUtc,
        a.ScheduleTimezone,
        a.ScheduleId,
        a.ScheduleRunId,
        a.JobId,
        a.ScheduledById,
        a.ScheduledCancelledAtUtc,
        a.PublishExpiresAtUtc,
        a.PublishFailedReason,
        a.PublishFailedAtUtc);

    private IQueryable<Announcement> Scoped(Guid owner, EffectiveDataScope scope)
    {
        var rows = db.Set<Announcement>().AsQueryable();
        if (scope.IsCompanyWide) return rows;
        var departments = scope.AllowedDepartmentIds.ToArray();
        return rows.Where(a => (scope.IncludeSelf && a.AuthorId == owner) ||
            (a.DepartmentId.HasValue && departments.Contains(a.DepartmentId.Value)));
    }

    public async Task<PagedResult<AnnouncementSummary>> ListAsync(Guid owner, int? page, int? pageSize, CancellationToken ct)
    {
        var actor = await auth.RequireAnyPermissionWithContextAsync(owner, AnnouncementsModule.Operations, ct);
        var ids = AnnouncementsModule.Operations.Select(op => ScopeEvaluator.EvaluateForOperation(op, actor.DepartmentId,
            actor.Grants, actor.AllDepartments)).Where(s => s.HasPermission)
            .Select(s => Scoped(owner, s).Select(a => a.Id)).Aggregate((a, b) => a.Union(b));
        var (p, size) = PaginationHelper.Normalize(page, pageSize);
        var visible = db.Set<Announcement>().AsNoTracking().Where(a => ids.Contains(a.Id));
        var window = await PaginationHelper.WindowAsync(visible, p, size, null, ct);
        var manage = ScopeEvaluator.EvaluateForOperation(AnnouncementsModule.Manage, actor.DepartmentId, actor.Grants, actor.AllDepartments);
        var editable = Scoped(owner, manage).Where(a =>
            manage.HasPermission
            && a.AuthorId == owner
            && a.PublishedAtUtc == null
            && !(a.ScheduledAtUtc != null && a.ScheduleId != null && a.ScheduledCancelledAtUtc == null && a.PublishFailedAtUtc == null));

        var rawItems = await window.Query.Select(a => new
        {
            a.Id,
            a.Version,
            a.Title,
            a.Summary,
            a.RequireAcknowledgement,
            a.CreatedAtUtc,
            a.PublishedAtUtc,
            a.WithdrawnAtUtc,
            CanEdit = editable.Any(e => e.Id == a.Id),
            a.ScheduledAtUtc,
            a.ScheduleTimezone,
            a.ScheduleId,
            a.ScheduleRunId,
            a.JobId,
            a.ScheduledById,
            a.ScheduledCancelledAtUtc,
            a.PublishExpiresAtUtc,
            a.PublishFailedReason,
            a.PublishFailedAtUtc
        }).ToListAsync(ct);

        var items = rawItems.Select(a => new AnnouncementSummary(
            a.Id,
            a.Version,
            a.Title,
            a.Summary,
            a.RequireAcknowledgement,
            a.CreatedAtUtc,
            a.PublishedAtUtc,
            a.WithdrawnAtUtc,
            a.CanEdit,
            ResolveStatus(a.PublishedAtUtc, a.WithdrawnAtUtc, a.ScheduledAtUtc, a.ScheduleId,
                a.ScheduledCancelledAtUtc, a.PublishExpiresAtUtc, a.PublishFailedAtUtc),
            a.ScheduledAtUtc,
            a.ScheduleTimezone,
            a.ScheduleId,
            a.ScheduleRunId,
            a.JobId,
            a.ScheduledById,
            a.ScheduledCancelledAtUtc,
            a.PublishExpiresAtUtc,
            a.PublishFailedReason,
            a.PublishFailedAtUtc)).ToList();

        return window.Result(items, a => (a.CreatedAtUtc, a.Id));
    }

    public async Task<AnnouncementDto> DetailAsync(Guid owner, Guid id, CancellationToken ct)
    {
        var scope = await auth.RequirePermissionAndScopeAsync(owner, AnnouncementsModule.Manage, ct);
        var item = await Scoped(owner, scope).AsNoTracking().SingleOrDefaultAsync(a => a.Id == id && a.AuthorId == owner, ct)
            ?? throw ApiException.NotFound("ANNOUNCEMENT_NOT_FOUND", "公告不存在或无权访问");
        return View(item);
    }

    internal async Task<Announcement> FindAsync(Guid owner, EffectiveDataScope scope, Guid id, CancellationToken ct) =>
        await Scoped(owner, scope).SingleOrDefaultAsync(a => a.Id == id, ct)
            ?? throw ApiException.NotFound("ANNOUNCEMENT_NOT_FOUND", "公告不存在或无权访问");

    public async Task<ReceiptReport> ReceiptsAsync(Guid owner, Guid id, int? page, int? pageSize, CancellationToken ct)
    {
        var scope = await auth.RequirePermissionAndScopeAsync(owner, AnnouncementsModule.Receipts, ct);
        if (!await Scoped(owner, scope).AnyAsync(a => a.Id == id, ct)) throw ApiException.NotFound();
        var recipients = db.Set<Recipient>().Where(r => r.AnnouncementId == id);
        if (!scope.IsCompanyWide)
        {
            var departments = scope.AllowedDepartmentIds.ToArray();
            recipients = recipients.Where(r => (scope.IncludeSelf && r.UserId == owner) ||
                (r.DepartmentId.HasValue && departments.Contains(r.DepartmentId.Value)));
        }
        var (p, size) = PaginationHelper.Normalize(page, pageSize);
        var query = from r in recipients
                    join n in inbox.ReadTimes on r.NotificationId equals n.Id into notifications
                    from n in notifications.DefaultIfEmpty()
                    select new { r.UserId, r.Name, r.DeliveredAtUtc, n.ReadAtUtc, r.AcknowledgedAtUtc };
        var counts = await query.GroupBy(_ => 1).Select(g => new
        {
            Total = g.Count(), Delivered = g.Count(r => r.DeliveredAtUtc != null),
            Read = g.Count(r => r.ReadAtUtc != null), Acknowledged = g.Count(r => r.AcknowledgedAtUtc != null)
        }).SingleOrDefaultAsync(ct);
        var items = await query.OrderBy(r => r.Name).ThenBy(r => r.UserId).Skip((p - 1) * size).Take(size)
            .Select(r => new Receipt(r.UserId, r.Name, r.DeliveredAtUtc, r.ReadAtUtc, r.AcknowledgedAtUtc)).ToListAsync(ct);
        return new(counts?.Total ?? 0, counts?.Delivered ?? 0, counts?.Read ?? 0, counts?.Acknowledged ?? 0, items, p, size);
    }

    public async Task<List<RecentAnnouncementDto>> RecentAsync(Guid userId, int? limit, CancellationToken ct)
    {
        var take = Math.Clamp(limit ?? 5, 1, 20);
        var query = from r in db.Set<Recipient>().AsNoTracking()
                    where r.UserId == userId
                        && r.DeliveredAtUtc != null
                        && r.Announcement.PublishedAtUtc != null
                        && r.Announcement.WithdrawnAtUtc == null
                        && r.Announcement.Version == r.Version
                    join n in inbox.ReadTimes on r.NotificationId equals n.Id into notifications
                    from n in notifications.DefaultIfEmpty()
                    orderby r.Announcement.PublishedAtUtc descending, r.AnnouncementId descending
                    select new RecentAnnouncementDto(
                        r.AnnouncementId,
                        r.Announcement.Title,
                        r.Announcement.Summary,
                        r.Announcement.PublishedAtUtc!.Value,
                        r.Announcement.RequireAcknowledgement,
                        r.AcknowledgedAtUtc,
                        n != null && n.ReadAtUtc != null);

        return await query.Take(take).ToListAsync(ct);
    }
}
