using System.Text.Json;
using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Common.Models;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Announcements.Dtos;
using EnterpriseAdmin.Api.Modules.Announcements.Entities;
using EnterpriseAdmin.Api.Modules.System.Contracts;
using Microsoft.EntityFrameworkCore;

namespace EnterpriseAdmin.Api.Modules.Announcements.Services;

public sealed class AnnouncementQueries(AppDbContext db, IAuthorizationScopeService auth, IInbox inbox)
{
    internal static bool IsScheduled(Announcement a) =>
        a.PublishedAtUtc == null
        && a.WithdrawnAtUtc == null
        && a.ScheduledAtUtc.HasValue
        && !a.ScheduledCancelledAtUtc.HasValue
        && !a.PublishFailedAtUtc.HasValue;

    internal static string ResolveStatus(AnnouncementStatus status)
    {
        var publishedAtUtc = status.PublishedAtUtc;
        var withdrawnAtUtc = status.WithdrawnAtUtc;
        var scheduledAtUtc = status.ScheduledAtUtc;
        var scheduledCancelledAtUtc = status.ScheduledCancelledAtUtc;
        var publishExpiresAtUtc = status.PublishExpiresAtUtc;
        var publishFailedAtUtc = status.PublishFailedAtUtc;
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
        if (scheduledAtUtc.HasValue && !scheduledCancelledAtUtc.HasValue)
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
        ResolveStatus(new AnnouncementStatus(a.PublishedAtUtc, a.WithdrawnAtUtc, a.ScheduledAtUtc,
            a.ScheduledCancelledAtUtc, a.PublishExpiresAtUtc, a.PublishFailedAtUtc)),
        a.ScheduledAtUtc,
        a.ScheduleTimezone,
        a.ScheduledJobId,
        a.JobId,
        a.ScheduledById,
        a.ScheduledCancelledAtUtc,
        a.PublishExpiresAtUtc,
        a.PublishFailedReason,
        a.PublishFailedAtUtc);

    internal static AnnouncementSummary Summary(AnnouncementSummaryQuery query) => new(
        query.Announcement.Id,
        query.Announcement.Version,
        query.Announcement.Title,
        query.Announcement.Summary,
        query.Announcement.RequireAcknowledgement,
        query.Announcement.CreatedAtUtc,
        query.Announcement.PublishedAtUtc,
        query.Announcement.WithdrawnAtUtc,
        query.CanEdit,
        ResolveStatus(new AnnouncementStatus(
            query.Announcement.PublishedAtUtc,
            query.Announcement.WithdrawnAtUtc,
            query.Announcement.ScheduledAtUtc,
            query.Announcement.ScheduledCancelledAtUtc,
            query.Announcement.PublishExpiresAtUtc,
            query.Announcement.PublishFailedAtUtc)),
        query.Announcement.ScheduledAtUtc,
        query.Announcement.ScheduleTimezone,
        query.Announcement.ScheduledJobId,
        query.Announcement.JobId,
        query.Announcement.ScheduledById,
        query.Announcement.ScheduledCancelledAtUtc,
        query.Announcement.PublishExpiresAtUtc,
        query.Announcement.PublishFailedReason,
        query.Announcement.PublishFailedAtUtc);

    private IQueryable<Announcement> Scoped(AnnouncementScopeQuery query)
    {
        var owner = query.Owner;
        var scope = query.Scope;
        var rows = db.Set<Announcement>().AsQueryable();
        if (scope.IsCompanyWide) return rows;
        var departments = scope.AllowedDepartmentIds.ToArray();
        return rows.Where(a => (scope.IncludeSelf && a.AuthorId == owner) ||
            (a.DepartmentId.HasValue && departments.Contains(a.DepartmentId.Value)));
    }

    public async Task<PagedResult<AnnouncementSummary>> ListAsync(AnnouncementListCommand command, CancellationToken ct)
    {
        var owner = command.Owner;
        var page = command.Filters.Page;
        var pageSize = command.Filters.PageSize;
        var actor = await auth.RequireAnyPermissionWithContextAsync(new AnyPermissionQuery(owner, AnnouncementsModule.Operations), ct);
        var ids = AnnouncementsModule.Operations.Select(op => ScopeEvaluator.EvaluateForOperation(op, actor.DepartmentId,
            actor.Grants, actor.AllDepartments)).Where(s => s.HasPermission)
            .Select(s => Scoped(new AnnouncementScopeQuery(owner, s)).Select(a => a.Id)).Aggregate((a, b) => a.Union(b));
        var (p, size) = PaginationHelper.Normalize(page, pageSize);
        var visible = db.Set<Announcement>().AsNoTracking().Where(a => ids.Contains(a.Id));
        var window = await PaginationHelper.WindowAsync(visible, p, size, null, ct);
        var manage = ScopeEvaluator.EvaluateForOperation(AnnouncementsModule.Manage, actor.DepartmentId, actor.Grants, actor.AllDepartments);
        var editable = Scoped(new AnnouncementScopeQuery(owner, manage)).Where(a =>
            manage.HasPermission
            && a.AuthorId == owner
            && a.PublishedAtUtc == null
            && !(a.ScheduledAtUtc != null && a.ScheduledCancelledAtUtc == null && a.PublishFailedAtUtc == null));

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
            a.ScheduledJobId,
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
            ResolveStatus(new AnnouncementStatus(a.PublishedAtUtc, a.WithdrawnAtUtc, a.ScheduledAtUtc,
                a.ScheduledCancelledAtUtc, a.PublishExpiresAtUtc, a.PublishFailedAtUtc)),
            a.ScheduledAtUtc,
            a.ScheduleTimezone,
            a.ScheduledJobId,
            a.JobId,
            a.ScheduledById,
            a.ScheduledCancelledAtUtc,
            a.PublishExpiresAtUtc,
            a.PublishFailedReason,
            a.PublishFailedAtUtc)).ToList();

        return window.Result(items, a => (a.CreatedAtUtc, a.Id));
    }

    public async Task<AnnouncementDto> DetailAsync(AnnouncementLookupQuery query, CancellationToken ct)
    {
        var owner = query.UserId;
        var id = query.AnnouncementId;
        var scope = await auth.RequirePermissionAndScopeAsync(new PermissionScopeQuery(owner, AnnouncementsModule.Manage), ct);
        var item = await Scoped(new AnnouncementScopeQuery(owner, scope)).AsNoTracking().SingleOrDefaultAsync(a => a.Id == id && a.AuthorId == owner, ct)
            ?? throw ApiException.NotFound("ANNOUNCEMENT_NOT_FOUND", "公告不存在或无权访问");
        return View(item);
    }

    internal async Task<Announcement> FindAsync(FindAnnouncementQuery query, CancellationToken ct) =>
        await Scoped(new AnnouncementScopeQuery(query.Owner, query.Scope)).SingleOrDefaultAsync(a => a.Id == query.AnnouncementId, ct)
            ?? throw ApiException.NotFound("ANNOUNCEMENT_NOT_FOUND", "公告不存在或无权访问");

    public async Task<ReceiptReport> ReceiptsAsync(AnnouncementReceiptsCommand command, CancellationToken ct)
    {
        var owner = command.Owner;
        var id = command.AnnouncementId;
        var scope = await auth.RequirePermissionAndScopeAsync(new PermissionScopeQuery(owner, AnnouncementsModule.Receipts), ct);
        if (!await Scoped(new AnnouncementScopeQuery(owner, scope)).AnyAsync(a => a.Id == id, ct)) throw ApiException.NotFound();
        var recipients = db.Set<Recipient>().Where(r => r.AnnouncementId == id);
        if (!scope.IsCompanyWide)
        {
            var departments = scope.AllowedDepartmentIds.ToArray();
            recipients = recipients.Where(r => (scope.IncludeSelf && r.UserId == owner) ||
                (r.DepartmentId.HasValue && departments.Contains(r.DepartmentId.Value)));
        }
        var (p, size) = PaginationHelper.Normalize(command.Page, command.PageSize);
        var query = from r in recipients
                    join n in inbox.ReadTimes on r.NotificationId equals n.Id into notifications
                    from n in notifications.DefaultIfEmpty()
                    select new { r.UserId, r.Name, r.DeliveredAtUtc, n.ReadAtUtc, r.AcknowledgedAtUtc };
        var counts = await query.GroupBy(_ => 1).Select(g => new
        {
            Total = g.Count(),
            Delivered = g.Count(r => r.DeliveredAtUtc != null),
            Read = g.Count(r => r.ReadAtUtc != null),
            Acknowledged = g.Count(r => r.AcknowledgedAtUtc != null)
        }).SingleOrDefaultAsync(ct);
        var items = await query.OrderBy(r => r.Name).ThenBy(r => r.UserId).Skip((p - 1) * size).Take(size)
            .Select(r => new Receipt(r.UserId, r.Name, r.DeliveredAtUtc, r.ReadAtUtc, r.AcknowledgedAtUtc)).ToListAsync(ct);
        return new(counts?.Total ?? 0, counts?.Delivered ?? 0, counts?.Read ?? 0, counts?.Acknowledged ?? 0, items, p, size);
    }

    public async Task<List<RecentAnnouncementDto>> RecentAsync(RecentAnnouncementQuery queryOptions, CancellationToken ct)
    {
        var userId = queryOptions.UserId;
        var take = Math.Clamp(queryOptions.Limit ?? 5, 1, 20);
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
