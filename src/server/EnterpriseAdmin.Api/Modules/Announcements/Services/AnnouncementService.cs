using System.Security.Cryptography;
using System.Text.Json;
using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Common.Persistence;
using EnterpriseAdmin.Api.Common.Security;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Audit.Services;
using EnterpriseAdmin.Api.Modules.Announcements.Dtos;
using EnterpriseAdmin.Api.Modules.Announcements.Entities;
using EnterpriseAdmin.Api.Modules.Jobs.Contracts;
using EnterpriseAdmin.Api.Modules.System.Contracts;
using EnterpriseAdmin.Api.Modules.Jobs.Services;
using EnterpriseAdmin.Api.Modules.Permissions;
using EnterpriseAdmin.Api.Modules.Permissions.Services;
using Microsoft.EntityFrameworkCore;

namespace EnterpriseAdmin.Api.Modules.Announcements.Services;

public sealed class AnnouncementService(AppDbContext db, IAuthorizationScopeService auth, JobQueue queue,
    IAuditWriter audit, TimeProvider time, IFileReferences references, IInbox inbox, AnnouncementQueries queries)
{
    private DateTime Now => time.GetUtcNow().UtcDateTime;

    private void Stage(UserAuthContext actor, Announcement item, string action, string trace, int? count = null)
    {
        audit.Stage(actor.UserId, actor.DisplayName, action, "Announcement", item.Id.ToString(), "Success", trace,
            new Dictionary<string, object?> { ["announcementVersion"] = item.Version, ["recipientCount"] = count, ["jobId"] = item.JobId });
    }

    private static FileResource Resource(Guid id) => new(AnnouncementsModule.Purpose, "Announcement", id);

    private async Task BindAsync(Announcement item, Guid[] files, CancellationToken ct)
    {
        if (files.Length > 10) throw ApiException.BadRequest("ATTACHMENT_INVALID", "最多绑定十份本人上传的有效公告附件");
        await references.ReplaceAttachmentsAsync(item.AuthorId, Resource(item.Id), files, ct);
        item.Files = files;
    }

    public Task<AnnouncementDto> SaveAsync(Guid owner, Guid? id, Draft draft, string trace, CancellationToken ct) =>
        PostgresRetry.ExecuteSerializableAsync(db, async token =>
        {
            var (actor, scope) = await auth.RequirePermissionWithContextAsync(owner, AnnouncementsModule.Manage, token);
            Announcement item;
            if (id is Guid existing)
            {
                item = await queries.FindAsync(owner, scope, existing, token);
                if (item.AuthorId != owner || item.Version != draft.Version || item.PublishedAtUtc != null)
                    throw ApiException.Conflict("DRAFT_CHANGED", "只能编辑本人未发布且版本一致的草稿");
            }
            else
            {
                if (!scope.CanAccess(owner, owner, actor.DepartmentId ?? Guid.Empty))
                    throw ApiException.Forbidden();
                item = new Announcement { Id = Guid.CreateVersion7(), AuthorId = owner, DepartmentId = actor.DepartmentId, CreatedAtUtc = Now };
                db.Add(item);
            }
            item.Version = Guid.CreateVersion7();
            item.Title = draft.Title.Trim();
            item.Body = draft.Body.Trim();
            item.Summary = draft.Summary?.Trim();
            item.AudienceJson = JsonSerializer.Serialize(draft.Audience);
            item.RequireAcknowledgement = draft.RequireAcknowledgement;
            await BindAsync(item, draft.Files, token);
            Stage(actor, item, AnnouncementsModule.Manage, trace);
            await db.SaveChangesAsync(token);
            return AnnouncementQueries.View(item);
        }, ct);

    [AllowUnscopedQuery("Reject the entire selection if any active member falls outside the publisher's department scope.")]
    private async Task<(AudiencePreview Preview, List<Recipient> Members)> ResolveAsync(
        Guid owner, Announcement item, EffectiveDataScope scope, CancellationToken ct)
    {
        if (item.PublishedAtUtc.HasValue) throw ApiException.Conflict("PUBLISHED", "该版本已发布");
        var rule = JsonSerializer.Deserialize<Audience>(item.AudienceJson)!;
        if (rule.All && !scope.IsCompanyWide) throw ApiException.Forbidden("AUDIENCE_SCOPE", "无权全员发布");
        if (!rule.All && rule.Departments.Length + rule.Roles.Length + rule.Users.Length == 0)
            throw ApiException.BadRequest("EMPTY_AUDIENCE", "请明确选择受众");
        if (rule.Departments.Any(d => !scope.IsCompanyWide && !scope.AllowedDepartmentIds.Contains(d)) ||
            await db.Departments.CountAsync(d => d.IsActive && rule.Departments.Contains(d.Id), ct) != rule.Departments.Distinct().Count() ||
            await db.Roles.CountAsync(r => rule.Roles.Contains(r.Id), ct) != rule.Roles.Distinct().Count())
            throw ApiException.BadRequest("INVALID_AUDIENCE", "受众条件无效或越界");
        var people = await db.Users.AsNoTracking().Where(u => u.IsActive && (rule.All ||
                rule.Users.Contains(u.Id) || (u.DepartmentId.HasValue && rule.Departments.Contains(u.DepartmentId.Value)) ||
                db.UserRoles.Any(r => r.UserId == u.Id && rule.Roles.Contains(r.RoleId))))
            .OrderBy(u => u.Id).Select(u => new Recipient
            {
                AnnouncementId = item.Id, Version = item.Version, UserId = u.Id, Name = u.DisplayName, DepartmentId = u.DepartmentId
            }).ToListAsync(ct);
        if (people.Count == 0 || rule.Users.Except(people.Select(u => u.UserId)).Any())
            throw ApiException.BadRequest("NO_RECIPIENTS", "没有有效收件人或指定用户不可用");
        if (people.Any(u => !scope.CanAccess(owner, u.UserId, u.DepartmentId ?? Guid.Empty)))
            throw ApiException.Forbidden("AUDIENCE_SCOPE", "所选受众超出发布范围，请调整条件");
        var digest = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {
            owner, item.Version, Users = people.Select(u => u.UserId)
        })));
        return (new AudiencePreview(item.Version, digest, people.Count, people.Take(8).Select(u => u.Name).ToArray(), item.Title, item.Body), people);
    }

    public async Task<AudiencePreview> PreviewAsync(Guid owner, Guid id, CancellationToken ct)
    {
        var scope = await auth.RequirePermissionAndScopeAsync(owner, AnnouncementsModule.Publish, ct);
        return (await ResolveAsync(owner, await queries.FindAsync(owner, scope, id, ct), scope, ct)).Preview;
    }

    public Task<Guid> PublishAsync(Guid owner, Guid id, PublishInput input, string trace, CancellationToken ct) =>
        PostgresRetry.ExecuteSerializableAsync(db, async token =>
        {
            var (actor, scope) = await auth.RequirePermissionWithContextAsync(owner, AnnouncementsModule.Publish, token);
            var item = await queries.FindAsync(owner, scope, id, token);
            var (preview, people) = await ResolveAsync(owner, item, scope, token);
            if (input.Version != item.Version || input.Digest != preview.Digest)
                throw ApiException.Conflict("AUDIENCE_CHANGED", $"草稿或受众已变化，当前 {preview.Count} 人，请重新预览");
            await BindAsync(item, item.Files, token);
            item.PublishedAtUtc = Now;
            item.PublisherId = owner;
            db.AddRange(people);
            var job = await queue.EnqueueAsync(owner, AnnouncementsModule.Delivery, id, item.Version.ToString(), token, trace);
            item.JobId = job;
            Stage(actor, item, AnnouncementsModule.Publish, trace, people.Count);
            await db.SaveChangesAsync(token);
            return job;
        }, ct);

    public async Task WithdrawAsync(Guid owner, Guid id, Guid version, string trace, CancellationToken ct)
    {
        var (actor, scope) = await auth.RequirePermissionWithContextAsync(owner, AnnouncementsModule.Withdraw, ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var item = await db.Set<Announcement>().FromSqlInterpolated($"SELECT * FROM announcements WHERE \"Id\" = {id} FOR UPDATE")
            .SingleOrDefaultAsync(ct) ?? throw ApiException.NotFound();
        if (!scope.CanAccess(owner, item.AuthorId, item.DepartmentId ?? Guid.Empty)) throw ApiException.Forbidden();
        if (item.Version != version || item.PublishedAtUtc == null || item.WithdrawnAtUtc != null)
            throw ApiException.Conflict("WITHDRAW_INVALID", "公告状态或版本已变化");
        item.WithdrawnAtUtc = Now;
        await BindAsync(item, [], ct);
        var delivered = db.Set<Recipient>().Where(r => r.AnnouncementId == id).Select(r => r.NotificationId);
        await inbox.WithdrawAsync(delivered, "公告已撤回", ct);
        Stage(actor, item, AnnouncementsModule.Withdraw, trace);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    private IQueryable<Recipient> Visible(Guid user, Guid id) =>
        db.Set<Recipient>().Where(r => r.AnnouncementId == id && r.UserId == user && r.DeliveredAtUtc != null &&
            r.Announcement.WithdrawnAtUtc == null && r.Announcement.PublishedAtUtc != null && r.Announcement.Version == r.Version);

    public async Task<PersonalAnnouncement> OpenAsync(Guid user, Guid id, CancellationToken ct)
    {
        var row = await Visible(user, id).Include(r => r.Announcement).SingleOrDefaultAsync(ct)
            ?? throw ApiException.NotFound("ANNOUNCEMENT_UNAVAILABLE", "公告已撤回或无权访问");
        var item = row.Announcement;
        var now = Now;
        await inbox.MarkReadAsync(user, row.NotificationId!.Value, now, ct);
        var files = (await references.ListAsync(Resource(id), ct)).Select(f => new Attachment(f.Id, f.OriginalFileName)).ToList();
        return new(id, row.Version, item.Title, item.Body, item.RequireAcknowledgement, row.AcknowledgedAtUtc, files);
    }

    public async Task<DateTime> AcknowledgeAsync(Guid user, Guid id, Guid version, string trace, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var receipt = Visible(user, id).Where(r => r.Version == version && r.Announcement.RequireAcknowledgement);
        var now = Now;
        var first = await receipt.Where(r => r.AcknowledgedAtUtc == null)
            .ExecuteUpdateAsync(s => s.SetProperty(r => r.AcknowledgedAtUtc, now), ct);
        var acknowledged = await receipt.Select(r => r.AcknowledgedAtUtc).SingleOrDefaultAsync(ct)
            ?? throw ApiException.NotFound("ACK_UNAVAILABLE", "公告已撤回或无需确认");
        if (first == 1)
        {
            var actor = await auth.GetCurrentUserContextAsync(user, ct);
            audit.Stage(user, actor.DisplayName, "announcements.acknowledge", "Announcement", id.ToString(), "Success",
                trace, new Dictionary<string, object?> { ["announcementVersion"] = version });
            await db.SaveChangesAsync(ct);
        }
        await tx.CommitAsync(ct);
        return acknowledged;
    }

    public Task<(Stream Stream, ReferencedFile File)> AttachmentAsync(Guid user, Guid id, Guid fileId, CancellationToken ct) =>
        references.OpenAttachmentAsync(Resource(id), fileId, Visible(user, id).Select(r => r.AnnouncementId), ct);
}
