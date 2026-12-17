using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using EnterpriseAdmin.Api.Common.Models;
using EnterpriseAdmin.Api.Common.Modules;
using EnterpriseAdmin.Api.Modules.Auth.Dtos;
using EnterpriseAdmin.Api.Modules.Jobs.Controllers;
using EnterpriseAdmin.Api.Modules.Jobs.Dtos;
using EnterpriseAdmin.Api.Modules.Jobs.Entities;
using EnterpriseAdmin.Api.Modules.Jobs.Services;
using EnterpriseAdmin.Api.Modules.ModuleManagement.Dtos;
using EnterpriseAdmin.Api.Modules.ModuleManagement.Services;
using EnterpriseAdmin.Api.Modules.Organization.Dtos;
using EnterpriseAdmin.Api.Modules.Organization.Entities;
using EnterpriseAdmin.Api.Modules.Profile.Dtos;
using EnterpriseAdmin.Api.Modules.Schedules.Dtos;
using EnterpriseAdmin.Api.Modules.Schedules.Entities;
using EnterpriseAdmin.Api.Modules.System.Domain;
using EnterpriseAdmin.Api.Modules.System.Dtos;
using EnterpriseAdmin.Api.Modules.Transfers;
using EnterpriseAdmin.Api.Modules.Transfers.Dtos;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Xunit.Abstractions;

namespace EnterpriseAdmin.IntegrationTests;

public sealed class S3SettingsExportsAndModulesTests(ITestOutputHelper output)
{
    // Valid 1x1 transparent PNG
    private static readonly byte[] MinimalPngBytes =
    [
        0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A,
        0x00, 0x00, 0x00, 0x0D, 0x49, 0x48, 0x44, 0x52,
        0x00, 0x00, 0x00, 0x01, 0x00, 0x00, 0x00, 0x01,
        0x08, 0x06, 0x00, 0x00, 0x00, 0x1F, 0x15, 0xC4,
        0x89, 0x00, 0x00, 0x00, 0x0A, 0x49, 0x44, 0x41,
        0x54, 0x78, 0x9C, 0x63, 0x00, 0x01, 0x00, 0x00,
        0x05, 0x00, 0x01, 0x0D, 0x0A, 0x2D, 0xB4, 0x00,
        0x00, 0x00, 0x00, 0x49, 0x45, 0x4E, 0x44, 0xAE,
        0x42, 0x60, 0x82
    ];

    private static async Task<string?> ReadProblemCodeAsync(HttpResponseMessage response)
    {
        var doc = await response.Content.ReadFromJsonAsync<JsonElement>();
        return doc.TryGetProperty("code", out var code) ? code.GetString() : null;
    }

    private static async Task<int> DrainJobsAsync(PostgresApp app)
    {
        var processor = app.Services.GetRequiredService<JobProcessor>();
        var count = 0;
        while (await processor.ProcessNextJobAsync(default))
        {
            count++;
        }
        return count;
    }

    [PostgresFact]
    public async Task V04_GroupedSettings_Atomic_Conflict_Restore_Inheritance_PublicIsolation_Brand_AndDictLifecycle()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 17, 8, 0, 0, TimeSpan.Zero));
        await using var app = new PostgresApp { CustomTimeProvider = clock };
        using var admin = await app.LoginAsync("sysadmin");
        using var adminSession2 = await app.LoginAsync("sysadmin");
        using var follower = await app.LoginAsync("emp.a");
        using var overrider = await app.LoginAsync("emp.b");
        using var anon = app.CreateClient();
        await using var db = app.CreateDb();

        // 0. Baseline groups
        var initialGroups = (await admin.GetFromJsonAsync<List<SettingGroupDto>>("/api/v1/settings/groups"))!;
        var regional0 = initialGroups.Single(g => g.Group == SystemSettingValidator.GroupRegional);
        var brand0 = initialGroups.Single(g => g.Group == SystemSettingValidator.GroupBrand);
        Assert.Equal(0, regional0.VersionNumber);
        Assert.Equal(0, brand0.VersionNumber);

        // 1. Atomic all-or-nothing validation (1 valid + 1 invalid -> 400, 0 writes/revisions/audits)
        var auditsBefore = await db.AuditEvents.CountAsync();
        var badPatch = await admin.PatchAsJsonAsync(
            "/api/v1/settings/groups/regional",
            new PatchSettingGroupRequest(
                ExpectedVersion: 0,
                Reason: "atomic failure check",
                Values: new Dictionary<string, string?>
                {
                    [SystemSettingValidator.DefaultLocale] = "en-US", // valid
                    [SystemSettingValidator.DefaultTimezone] = "Invalid/Zone" // invalid
                }));
        Assert.Equal(HttpStatusCode.BadRequest, badPatch.StatusCode);
        Assert.Equal(0, await db.SettingRevisions.CountAsync());
        Assert.Equal(auditsBefore, await db.AuditEvents.CountAsync());
        var afterBadGroups = (await admin.GetFromJsonAsync<List<SettingGroupDto>>("/api/v1/settings/groups"))!;
        Assert.Equal("zh-CN", afterBadGroups.Single(g => g.Group == "regional").Items.Single(i => i.Key == SystemSettingValidator.DefaultLocale).Value);

        // 2. Non-whitelisted key rejected 400 SETTING_KEY_NOT_ALLOWED; ordinary user gets 403 on /settings/history
        var illegalKey = await admin.PatchAsJsonAsync(
            "/api/v1/settings/groups/regional",
            new PatchSettingGroupRequest(
                ExpectedVersion: 0,
                Reason: "illegal key check",
                Values: new Dictionary<string, string?> { ["ConnectionStrings:DefaultConnection"] = "hacked" }));
        Assert.Equal(HttpStatusCode.BadRequest, illegalKey.StatusCode);
        Assert.Equal("SETTING_KEY_NOT_ALLOWED", await ReadProblemCodeAsync(illegalKey));
        Assert.Equal(HttpStatusCode.Forbidden, (await follower.GetAsync("/api/v1/settings/history")).StatusCode);

        // 3. Two-session same-version concurrency -> exactly 1x200 + 1x409 SETTING_VERSION_CONFLICT
        var v1Task = admin.PatchAsJsonAsync(
            "/api/v1/settings/groups/regional",
            new PatchSettingGroupRequest(
                ExpectedVersion: 0,
                Reason: "session 1 regional update",
                Values: new Dictionary<string, string?>
                {
                    [SystemSettingValidator.DefaultLocale] = "en-US",
                    [SystemSettingValidator.DefaultTimezone] = "UTC",
                    [SystemSettingValidator.DefaultDateFormat] = "YYYY/MM/DD"
                }));
        var v1Res = await v1Task;
        Assert.Equal(HttpStatusCode.OK, v1Res.StatusCode);
        var regionalV1 = (await v1Res.Content.ReadFromJsonAsync<SettingGroupDto>())!;
        Assert.Equal(1, regionalV1.VersionNumber);

        var staleRes = await adminSession2.PatchAsJsonAsync(
            "/api/v1/settings/groups/regional",
            new PatchSettingGroupRequest(
                ExpectedVersion: 0, // stale version
                Reason: "session 2 stale regional update",
                Values: new Dictionary<string, string?>
                {
                    [SystemSettingValidator.DefaultTimezone] = "Asia/Tokyo"
                }));
        Assert.Equal(HttpStatusCode.Conflict, staleRes.StatusCode);
        Assert.Equal("SETTING_VERSION_CONFLICT", await ReadProblemCodeAsync(staleRes));

        // Second valid update on regional (v1 -> v2) AND separate modification on brand (v0 -> v1)
        var regionalV2 = (await (await admin.PatchAsJsonAsync(
            "/api/v1/settings/groups/regional",
            new PatchSettingGroupRequest(
                ExpectedVersion: 1,
                Reason: "regional v2 tokyo",
                Values: new Dictionary<string, string?>
                {
                    [SystemSettingValidator.DefaultTimezone] = "Asia/Tokyo",
                    [SystemSettingValidator.DefaultLocale] = "zh-CN"
                }))).EnsureSuccessStatusCode().Content.ReadFromJsonAsync<SettingGroupDto>())!;
        Assert.Equal(2, regionalV2.VersionNumber);

        var brandV1 = (await (await admin.PatchAsJsonAsync(
            "/api/v1/settings/groups/brand",
            new PatchSettingGroupRequest(
                ExpectedVersion: 0,
                Reason: "brand v1 custom color",
                Values: new Dictionary<string, string?>
                {
                    [SystemSettingValidator.SiteName] = "V04 企业控制台",
                    [SystemSettingValidator.BrandPrimaryColor] = "#722ed1"
                }))).EnsureSuccessStatusCode().Content.ReadFromJsonAsync<SettingGroupDto>())!;
        Assert.Equal(1, brandV1.VersionNumber);

        // 4. Follower vs explicit override accounts + reset restores inheritance
        var overridePatch = await overrider.PatchAsJsonAsync(
            "/api/v1/me/preferences/locale",
            new PatchPreferenceGroupRequest(
                RowVersion: null,
                Values: new Dictionary<string, JsonElement?>
                {
                    ["timezone"] = JsonSerializer.SerializeToElement("America/Los_Angeles"),
                    ["locale"] = JsonSerializer.SerializeToElement("en-US")
                }));
        var overriderLocale = (await overridePatch.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<PreferenceGroupDto>())!;

        var followerPrefs = (await follower.GetFromJsonAsync<UserPreferencesDto>("/api/v1/me/preferences"))!;
        Assert.Equal("Asia/Tokyo", followerPrefs.Locale.Effective["timezone"].GetString());
        Assert.Equal("#722ed1", followerPrefs.Appearance.Effective["colorPrimary"].GetString());

        var overriderPrefs = (await overrider.GetFromJsonAsync<UserPreferencesDto>("/api/v1/me/preferences"))!;
        Assert.Equal("America/Los_Angeles", overriderPrefs.Locale.Effective["timezone"].GetString());
        Assert.Equal("en-US", overriderPrefs.Locale.Effective["locale"].GetString());

        // Reset overrider locale -> immediately inherits site default Asia/Tokyo
        (await overrider.PatchAsJsonAsync(
            "/api/v1/me/preferences/locale",
            new PatchPreferenceGroupRequest(RowVersion: overriderLocale.RowVersion, ResetToDefault: true)))
            .EnsureSuccessStatusCode();
        var overriderAfterReset = (await overrider.GetFromJsonAsync<UserPreferencesDto>("/api/v1/me/preferences"))!;
        Assert.Equal("Asia/Tokyo", overriderAfterReset.Locale.Effective["timezone"].GetString());

        // 5. Audited restore: restore regional v1 -> creates NEW v3 with RestoredFromRevisionId, leaves brand v1 UNTOUCHED
        var history = (await admin.GetFromJsonAsync<PagedResult<SettingRevisionDto>>("/api/v1/settings/history?group=regional&page=1&pageSize=10"))!;
        var v1Rev = history.Items.Single(r => r.VersionNumber == 1);
        var restored = (await (await admin.PostAsJsonAsync(
            $"/api/v1/settings/revisions/{v1Rev.Id}/restore",
            new RestoreSettingRevisionRequest(ExpectedVersion: 2, Reason: "rollback regional to v1")))
            .EnsureSuccessStatusCode().Content.ReadFromJsonAsync<SettingGroupDto>())!;
        Assert.Equal(3, restored.VersionNumber);
        Assert.Equal("UTC", restored.Items.Single(i => i.Key == SystemSettingValidator.DefaultTimezone).Value);
        Assert.Equal("en-US", restored.Items.Single(i => i.Key == SystemSettingValidator.DefaultLocale).Value);

        // Verify brand group untouched
        var brandAfterRestore = (await admin.GetFromJsonAsync<List<SettingGroupDto>>("/api/v1/settings/groups"))!
            .Single(g => g.Group == "brand");
        Assert.Equal(1, brandAfterRestore.VersionNumber);
        Assert.Equal("V04 企业控制台", brandAfterRestore.Items.Single(i => i.Key == SystemSettingValidator.SiteName).Value);
        Assert.Equal("#722ed1", brandAfterRestore.Items.Single(i => i.Key == SystemSettingValidator.BrandPrimaryColor).Value);

        var historyAfter = (await admin.GetFromJsonAsync<PagedResult<SettingRevisionDto>>("/api/v1/settings/history?group=regional&page=1&pageSize=10"))!;
        var v3Rev = historyAfter.Items.Single(r => r.VersionNumber == 3);
        Assert.Equal(v1Rev.Id, v3Rev.RestoredFromRevisionId);
        var restoreAudit = await db.AuditEvents.AsNoTracking()
            .SingleAsync(a => a.Action == "settings.restore_revision" && a.ResourceId == "regional");
        using (var restoreMeta = JsonDocument.Parse(restoreAudit.MetadataJson!))
        {
            Assert.Equal(v1Rev.Id, restoreMeta.RootElement.GetProperty("restoredFromRevisionId").GetGuid());
        }

        // 6. Brand logo upload, publish, anonymous /settings/public & /settings/brand-logo strict whitelist, and revert
        using var logoContent = new MultipartFormDataContent();
        logoContent.Add(new ByteArrayContent(MinimalPngBytes), "file", "brand.png");
        var logoUpload = (await (await admin.PostAsync("/api/v1/files?purpose=brand-logo", logoContent))
            .EnsureSuccessStatusCode().Content.ReadFromJsonAsync<StoredFileDto>())!;

        var brandV2 = (await (await admin.PatchAsJsonAsync(
            "/api/v1/settings/groups/brand",
            new PatchSettingGroupRequest(
                ExpectedVersion: 1,
                Reason: "publish brand logo",
                Values: new Dictionary<string, string?> { [SystemSettingValidator.SiteLogoFileId] = logoUpload.Id.ToString() })))
            .EnsureSuccessStatusCode().Content.ReadFromJsonAsync<SettingGroupDto>())!;
        Assert.Equal(2, brandV2.VersionNumber);

        var publicRaw = await anon.GetStringAsync("/api/v1/settings/public");
        Assert.DoesNotContain("ConnectionStrings", publicRaw, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("StorageKey", publicRaw, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Password", publicRaw, StringComparison.OrdinalIgnoreCase);
        var publicBrand = JsonSerializer.Deserialize<PublicBrandDto>(publicRaw, JsonSerializerOptions.Web)!;
        Assert.Equal("V04 企业控制台", publicBrand.SiteName);
        Assert.Equal("#722ed1", publicBrand.PrimaryColor);
        Assert.True(publicBrand.HasCustomLogo);
        Assert.StartsWith("/api/v1/settings/brand-logo", publicBrand.LogoUrl, StringComparison.Ordinal);

        var logoResp = await anon.GetAsync(publicBrand.LogoUrl);
        Assert.Equal(HttpStatusCode.OK, logoResp.StatusCode);
        Assert.Equal("image/png", logoResp.Content.Headers.ContentType?.MediaType);
        Assert.Equal(MinimalPngBytes, await logoResp.Content.ReadAsByteArrayAsync());

        // Revert logo back to empty -> /settings/brand-logo returns 404 and hasCustomLogo=false
        (await admin.PatchAsJsonAsync(
            "/api/v1/settings/groups/brand",
            new PatchSettingGroupRequest(
                ExpectedVersion: 2,
                Reason: "revert brand logo",
                Values: new Dictionary<string, string?> { [SystemSettingValidator.SiteLogoFileId] = "" })))
            .EnsureSuccessStatusCode();
        var publicAfterRevert = (await anon.GetFromJsonAsync<PublicBrandDto>("/api/v1/settings/public"))!;
        Assert.False(publicAfterRevert.HasCustomLogo);
        Assert.Null(publicAfterRevert.LogoUrl);
        Assert.Equal(HttpStatusCode.NotFound, (await anon.GetAsync("/api/v1/settings/brand-logo")).StatusCode);

        // 7. Dictionary lifecycle (`position_category`): reference check + preserve historical label + unrelated edit allowed + create/change rejected 400 DICTIONARY_ITEM_INACTIVE
        var hq = await db.Departments.SingleAsync(d => d.Code == "HQ");
        var posCreated = (await (await admin.PostAsJsonAsync(
            "/api/v1/positions",
            new CreatePositionRequest("V04-DEV", "V04 工程师", "desc", hq.Id, 1, "tech")))
            .EnsureSuccessStatusCode().Content.ReadFromJsonAsync<PositionDto>())!;
        Assert.Equal("tech", posCreated.Category);
        Assert.Equal("技术研发", posCreated.CategoryLabel);

        var dict = (await admin.GetFromJsonAsync<DictionaryTypeDto>("/api/v1/dictionaries/position_category?includeInactive=true"))!;
        var techItem = dict.Items.Single(i => i.Value == "tech");

        var refs = (await admin.GetFromJsonAsync<DictionaryItemReferencesDto>($"/api/v1/dictionaries/position_category/items/{techItem.Id}/references"))!;
        Assert.True(refs.ReferenceCount >= 1);

        // Deactivate `tech`
        (await admin.PatchAsJsonAsync(
            $"/api/v1/dictionaries/position_category/items/{techItem.Id}",
            new UpdateDictionaryItemRequest(null, null, false, techItem.RowVersion)))
            .EnsureSuccessStatusCode();

        // Existing record still returns readable label AND unrelated update succeeds
        var posRead = (await admin.GetFromJsonAsync<PositionDto>($"/api/v1/positions/{posCreated.Id}"))!;
        Assert.Equal("tech", posRead.Category);
        Assert.Equal("技术研发", posRead.CategoryLabel);

        var posUnrelatedEdit = (await (await admin.PatchAsJsonAsync(
            $"/api/v1/positions/{posCreated.Id}",
            new { name = "V04 资深工程师", sortOrder = 5, rowVersion = posRead.RowVersion }))
            .EnsureSuccessStatusCode().Content.ReadFromJsonAsync<PositionDto>())!;
        Assert.Equal("V04 资深工程师", posUnrelatedEdit.Name);
        Assert.Equal("tech", posUnrelatedEdit.Category);

        // Creating new Position with deactivated item -> 400 DICTIONARY_ITEM_INACTIVE
        var badCreate = await admin.PostAsJsonAsync(
            "/api/v1/positions",
            new CreatePositionRequest("V04-NEW", "新岗位", null, hq.Id, 2, "tech"));
        Assert.Equal(HttpStatusCode.BadRequest, badCreate.StatusCode);
        Assert.Equal("DICTIONARY_ITEM_INACTIVE", await ReadProblemCodeAsync(badCreate));

        // Changing another position's category to deactivated item -> 400 DICTIONARY_ITEM_INACTIVE
        var posOther = (await (await admin.PostAsJsonAsync(
            "/api/v1/positions",
            new CreatePositionRequest("V04-OPS", "运营岗位", null, hq.Id, 3, "ops")))
            .EnsureSuccessStatusCode().Content.ReadFromJsonAsync<PositionDto>())!;
        var badChange = await admin.PatchAsJsonAsync(
            $"/api/v1/positions/{posOther.Id}",
            new { category = "tech", rowVersion = posOther.RowVersion });
        Assert.Equal(HttpStatusCode.BadRequest, badChange.StatusCode);
        Assert.Equal("DICTIONARY_ITEM_INACTIVE", await ReadProblemCodeAsync(badChange));

        output.WriteLine("V04 grouped settings, conflict, restore, inheritance, brand logo & dict lifecycle passed.");
    }

    [PostgresFact]
    public async Task V05_PositionsListAndRealCsvExport_MatchExactUtcHalfOpenDateBoundaries()
    {
        await using var app = new PostgresApp();
        using var admin = await app.LoginAsync("sysadmin");
        await using var db = app.CreateDb();
        var hq = await db.Departments.SingleAsync(d => d.Code == "HQ");

        // Seed 6 positions spanning exact Shanghai & Los Angeles day boundaries around 2026-12-16T00:30:00Z
        var seeds = new (string Code, DateTime CreatedAtUtc)[]
        {
            ("V05-T1", new DateTime(2026, 12, 15, 15, 59, 59, DateTimeKind.Utc)), // Before SH Dec 16, inside LA Dec 15
            ("V05-T2", new DateTime(2026, 12, 15, 16, 0, 0, DateTimeKind.Utc)),   // Exact SH Dec 16 start (inclusive), inside LA Dec 15
            ("V05-T3", new DateTime(2026, 12, 16, 0, 30, 0, DateTimeKind.Utc)),   // Inside SH Dec 16 AND inside LA Dec 15
            ("V05-T4", new DateTime(2026, 12, 16, 7, 59, 59, DateTimeKind.Utc)),  // Inside SH Dec 16 AND inside LA Dec 15
            ("V05-T5", new DateTime(2026, 12, 16, 8, 0, 0, DateTimeKind.Utc)),    // Inside SH Dec 16, exact LA Dec 15 end (exclusive)
            ("V05-T6", new DateTime(2026, 12, 16, 16, 0, 0, DateTimeKind.Utc))    // Exact SH Dec 16 end (exclusive)
        };
        foreach (var (code, ts) in seeds)
        {
            db.Positions.Add(new Position
            {
                Id = Guid.CreateVersion7(),
                Code = code,
                Name = $"边界岗位 {code}",
                DepartmentId = hq.Id,
                IsActive = true,
                SortOrder = 1,
                RowVersion = Guid.NewGuid(),
                CreatedAtUtc = ts,
                UpdatedAtUtc = ts
            });
        }
        await db.SaveChangesAsync();

        static string[] ParseCsvCodes(string csv) => csv
            .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
            .Skip(1) // header
            .Select(line => line.Split(',')[0].Trim().Trim('"'))
            .Order(StringComparer.Ordinal)
            .ToArray();

        // 1. Asia/Shanghai day 2026-12-16 -> [2026-12-15T16:00:00Z, 2026-12-16T16:00:00Z)
        var shFrom = new DateTime(2026, 12, 15, 16, 0, 0, DateTimeKind.Utc);
        var shTo = new DateTime(2026, 12, 16, 16, 0, 0, DateTimeKind.Utc);
        string[] expectedSh = ["V05-T2", "V05-T3", "V05-T4", "V05-T5"];

        var shList = (await admin.GetFromJsonAsync<PagedResult<PositionDto>>(
            $"/api/v1/positions?page=1&pageSize=50&keyword=V05-&createdFromUtc={Uri.EscapeDataString(shFrom.ToString("O"))}&createdToUtc={Uri.EscapeDataString(shTo.ToString("O"))}"))!;
        Assert.Equal(expectedSh, shList.Items.Select(p => p.Code).Order(StringComparer.Ordinal).ToArray());

        var shExportEnq = (await (await admin.PostAsJsonAsync(
            "/api/v1/exports",
            new PositionExport("all", null, null, null, "V05-", null, null, null, shFrom, shTo, "Asia/Shanghai", "zh-CN")))
            .EnsureSuccessStatusCode().Content.ReadFromJsonAsync<EnqueuedJobResponse>())!;
        Assert.Equal(1, await DrainJobsAsync(app));
        var shCsv = await admin.GetStringAsync($"/api/v1/jobs/{shExportEnq.JobId}/result");
        Assert.Equal(expectedSh, ParseCsvCodes(shCsv));

        // 2. America/Los_Angeles day 2026-12-15 -> [2026-12-15T08:00:00Z, 2026-12-16T08:00:00Z)
        var laFrom = new DateTime(2026, 12, 15, 8, 0, 0, DateTimeKind.Utc);
        var laTo = new DateTime(2026, 12, 16, 8, 0, 0, DateTimeKind.Utc);
        string[] expectedLa = ["V05-T1", "V05-T2", "V05-T3", "V05-T4"];

        var laList = (await admin.GetFromJsonAsync<PagedResult<PositionDto>>(
            $"/api/v1/positions?page=1&pageSize=50&keyword=V05-&createdFromUtc={Uri.EscapeDataString(laFrom.ToString("O"))}&createdToUtc={Uri.EscapeDataString(laTo.ToString("O"))}"))!;
        Assert.Equal(expectedLa, laList.Items.Select(p => p.Code).Order(StringComparer.Ordinal).ToArray());

        var laExportEnq = (await (await admin.PostAsJsonAsync(
            "/api/v1/exports",
            new PositionExport("all", null, null, null, "V05-", null, null, null, laFrom, laTo, "America/Los_Angeles", "en-US")))
            .EnsureSuccessStatusCode().Content.ReadFromJsonAsync<EnqueuedJobResponse>())!;
        Assert.Equal(1, await DrainJobsAsync(app));
        var laCsv = await admin.GetStringAsync($"/api/v1/jobs/{laExportEnq.JobId}/result");
        Assert.Equal(expectedLa, ParseCsvCodes(laCsv));

        // 3. Invalid bounds (from > to) and invalid timezone rejected with 400
        var badRangeList = await admin.GetAsync(
            $"/api/v1/positions?createdFromUtc={Uri.EscapeDataString(shTo.ToString("O"))}&createdToUtc={Uri.EscapeDataString(shFrom.ToString("O"))}");
        Assert.Equal(HttpStatusCode.BadRequest, badRangeList.StatusCode);

        var badRangeExport = await admin.PostAsJsonAsync(
            "/api/v1/exports",
            new PositionExport("all", null, null, null, "V05-", null, null, null, shTo, shFrom, "Asia/Shanghai", "zh-CN"));
        Assert.Equal(HttpStatusCode.BadRequest, badRangeExport.StatusCode);

        var badTzExport = await admin.PostAsJsonAsync(
            "/api/v1/exports",
            new PositionExport("all", null, null, null, "V05-", null, null, null, shFrom, shTo, "China Standard Time", "zh-CN"));
        Assert.Equal(HttpStatusCode.BadRequest, badTzExport.StatusCode);

        output.WriteLine($"V05 passed: Shanghai={string.Join(",", expectedSh)} LA={string.Join(",", expectedLa)}");
    }

    [PostgresFact]
    public async Task V07_ModuleLifecycle_Required_HardDependency_Draining_Enforcement_AndReenable()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 17, 8, 0, 0, TimeSpan.Zero));
        await using var app = new PostgresApp { CustomTimeProvider = clock };
        using var admin = await app.LoginAsync("sysadmin");
        await using var db = app.CreateDb();
        var hq = await db.Departments.SingleAsync(d => d.Code == "HQ");
        (await admin.PostAsJsonAsync("/api/v1/positions", new CreatePositionRequest("V07-POS", "V07 岗位", null, hq.Id, 1)))
            .EnsureSuccessStatusCode();

        // 1. Core required module blocked in preview & 409 MODULE_REQUIRED on execute
        var reqPreview = (await (await admin.PostAsJsonAsync(
            "/api/v1/modules/system/preview",
            new PreviewModuleStateRequest("Disabled"))).EnsureSuccessStatusCode().Content.ReadFromJsonAsync<ModuleStateChangePreviewDto>())!;
        Assert.False(reqPreview.CanExecute);
        Assert.NotEmpty(reqPreview.Blockers);

        var reqExec = await admin.PutAsJsonAsync(
            "/api/v1/modules/system/state",
            new UpdateModuleStateRequest("Disabled", reqPreview.RowVersion, "try disable core"));
        Assert.Equal(HttpStatusCode.Conflict, reqExec.StatusCode);
        Assert.Equal("MODULE_REQUIRED", await ReadProblemCodeAsync(reqExec));

        // 2. Hard dependency block: `transfers` depends on `files` -> disabling `files` blocked without mutating DB
        var filesPreview = (await (await admin.PostAsJsonAsync(
            "/api/v1/modules/files/preview",
            new PreviewModuleStateRequest("Disabled"))).EnsureSuccessStatusCode().Content.ReadFromJsonAsync<ModuleStateChangePreviewDto>())!;
        Assert.False(filesPreview.CanExecute);
        Assert.Contains(filesPreview.Blockers, b => b.Contains("transfers", StringComparison.OrdinalIgnoreCase));

        var filesExec = await admin.PutAsJsonAsync(
            "/api/v1/modules/files/state",
            new UpdateModuleStateRequest("Disabled", filesPreview.RowVersion, "try bypass hard dep"));
        Assert.Equal(HttpStatusCode.Conflict, filesExec.StatusCode);
        Assert.Equal("MODULE_DEPENDENCY_BLOCKED", await ReadProblemCodeAsync(filesExec));

        // 3. In-flight job draining + schedule pause + MODULE_DRAINING write block -> auto-transition Draining -> Disabled
        var transSched = (await (await admin.PostAsJsonAsync(
            "/api/v1/schedules",
            new CreateScheduleRequest(
                "V07 Transfers 定时导出",
                TransfersModule.ScheduledPositionsExport,
                1, "{}", "Cron", "0 2 * * *", null, "UTC", null, "Skip", "Skip")))
            .EnsureSuccessStatusCode().Content.ReadFromJsonAsync<JobScheduleDto>())!;

        var inFlightExport = (await (await admin.PostAsJsonAsync(
            "/api/v1/exports",
            new PositionExport("all", null, null, null, null, null, null)))
            .EnsureSuccessStatusCode().Content.ReadFromJsonAsync<EnqueuedJobResponse>())!;

        var transPreview = (await (await admin.PostAsJsonAsync(
            "/api/v1/modules/transfers/preview",
            new PreviewModuleStateRequest("Disabled"))).EnsureSuccessStatusCode().Content.ReadFromJsonAsync<ModuleStateChangePreviewDto>())!;
        Assert.True(transPreview.CanExecute);
        Assert.True(transPreview.InFlightJobCount >= 1);
        Assert.True(transPreview.WillDrain);
        Assert.Equal(1, transPreview.ActiveScheduleCount);

        var drainingState = (await (await admin.PutAsJsonAsync(
            "/api/v1/modules/transfers/state",
            new UpdateModuleStateRequest("Disabled", transPreview.RowVersion, "V07 drain test")))
            .EnsureSuccessStatusCode().Content.ReadFromJsonAsync<ModuleStatusDto>())!;
        Assert.Equal("Draining", drainingState.Status);

        // Concurrent stale version update -> 409 MODULE_VERSION_CONFLICT
        var staleUpdate = await admin.PutAsJsonAsync(
            "/api/v1/modules/transfers/state",
            new UpdateModuleStateRequest("Enabled", transPreview.RowVersion, "stale rowVersion"));
        Assert.Equal(HttpStatusCode.Conflict, staleUpdate.StatusCode);
        Assert.Equal("MODULE_VERSION_CONFLICT", await ReadProblemCodeAsync(staleUpdate));

        // Draining rejects new writes with 409 MODULE_DRAINING & paused module schedules with MODULE_DISABLED
        var writeWhileDraining = await admin.PostAsJsonAsync(
            "/api/v1/exports",
            new PositionExport("all", null, null, null, null, null, null));
        Assert.Equal(HttpStatusCode.Conflict, writeWhileDraining.StatusCode);
        Assert.Equal("MODULE_DRAINING", await ReadProblemCodeAsync(writeWhileDraining));

        var pausedSched = (await admin.GetFromJsonAsync<JobScheduleDto>($"/api/v1/schedules/{transSched.Id}"))!;
        Assert.Equal("Paused", pausedSched.Status);
        Assert.Equal("MODULE_DISABLED", pausedSched.PauseReason);

        // Let active in-flight job finish -> automatically transitions Draining -> Disabled + invalidates AuthCache!
        Assert.Equal(1, await DrainJobsAsync(app));

        var modulesAfterDrain = (await admin.GetFromJsonAsync<List<ModuleStatusDto>>("/api/v1/modules"))!;
        var disabledTrans = modulesAfterDrain.Single(m => m.Key == "transfers");
        Assert.Equal("Disabled", disabledTrans.Status);

        // 4. Full enforcement while Disabled: API 403 MODULE_DISABLED, /auth/me updated, historical jobs readable but /result 403 MODULE_DISABLED
        var blockedApi = await admin.GetAsync("/api/v1/transfers/positions/template");
        Assert.Equal(HttpStatusCode.Forbidden, blockedApi.StatusCode);
        Assert.Equal("MODULE_DISABLED", await ReadProblemCodeAsync(blockedApi));

        var meWhileDisabled = (await admin.GetFromJsonAsync<CurrentUserDto>("/api/v1/auth/me"))!;
        Assert.DoesNotContain("transfers", meWhileDisabled.EnabledModules!);
        Assert.Equal("Disabled", meWhileDisabled.ModuleStates!["transfers"]);
        Assert.DoesNotContain("btn.positions.import", meWhileDisabled.ButtonCodes);
        Assert.DoesNotContain("btn.positions.export", meWhileDisabled.ButtonCodes);

        // Historical job remains visible with canDownloadResult=false, direct /result blocked 403 MODULE_DISABLED
        var jobDto = (await admin.GetFromJsonAsync<BackgroundJobDto>($"/api/v1/jobs/{inFlightExport.JobId}"))!;
        Assert.Equal("Succeeded", jobDto.Status);
        Assert.False(jobDto.CanDownloadResult);
        var blockedResult = await admin.GetAsync($"/api/v1/jobs/{inFlightExport.JobId}/result");
        Assert.Equal(HttpStatusCode.Forbidden, blockedResult.StatusCode);
        Assert.Equal("MODULE_DISABLED", await ReadProblemCodeAsync(blockedResult));

        // Core login / org / preferences remain healthy while optional module is disabled
        (await admin.GetAsync("/api/v1/users")).EnsureSuccessStatusCode();
        (await admin.GetAsync("/api/v1/me/preferences")).EnsureSuccessStatusCode();

        // 5. Re-enable `transfers`: access restored, previously paused schedule remains Paused (NEVER auto-resumes!)
        var reenablePreview = (await (await admin.PostAsJsonAsync(
            "/api/v1/modules/transfers/preview",
            new PreviewModuleStateRequest("Enabled"))).EnsureSuccessStatusCode().Content.ReadFromJsonAsync<ModuleStateChangePreviewDto>())!;
        Assert.True(reenablePreview.CanExecute);

        var reenabled = (await (await admin.PutAsJsonAsync(
            "/api/v1/modules/transfers/state",
            new UpdateModuleStateRequest("Enabled", reenablePreview.RowVersion, "V07 re-enable")))
            .EnsureSuccessStatusCode().Content.ReadFromJsonAsync<ModuleStatusDto>())!;
        Assert.Equal("Enabled", reenabled.Status);

        var schedAfterReenable = (await admin.GetFromJsonAsync<JobScheduleDto>($"/api/v1/schedules/{transSched.Id}"))!;
        Assert.Equal("Paused", schedAfterReenable.Status);

        // Result download works again for authorized owner after re-enable
        var csv = await admin.GetStringAsync($"/api/v1/jobs/{inFlightExport.JobId}/result");
        Assert.Contains("V07-POS", csv);

        // 6. Disabling `schedules` itself counts & pauses active schedules owned by other job modules (e.g., `jobs.file_cleanup`),
        //    and re-enabling `schedules` MUST keep them Paused with PauseReason = MODULE_DISABLED (never auto-resumes!).
        var cleanupSched = (await (await admin.PostAsJsonAsync(
            "/api/v1/schedules",
            new CreateScheduleRequest(
                "V07 过期文件清理定时计划",
                FileCleanupJobHandler.JobType,
                1, "{}", "Cron", "0 3 * * *", null, "UTC", null, "Skip", "Skip")))
            .EnsureSuccessStatusCode().Content.ReadFromJsonAsync<JobScheduleDto>())!;
        Assert.Equal("Active", cleanupSched.Status);

        var disableSchedulesPreview = (await (await admin.PostAsJsonAsync(
            "/api/v1/modules/schedules/preview",
            new PreviewModuleStateRequest("Disabled"))).EnsureSuccessStatusCode().Content.ReadFromJsonAsync<ModuleStateChangePreviewDto>())!;
        Assert.True(disableSchedulesPreview.CanExecute);
        Assert.True(disableSchedulesPreview.ActiveScheduleCount >= 1);

        var disabledSchedules = (await (await admin.PutAsJsonAsync(
            "/api/v1/modules/schedules/state",
            new UpdateModuleStateRequest("Disabled", disableSchedulesPreview.RowVersion, "V07 disable schedules module")))
            .EnsureSuccessStatusCode().Content.ReadFromJsonAsync<ModuleStatusDto>())!;
        Assert.Equal("Disabled", disabledSchedules.Status);

        var reenableSchedulesPreview = (await (await admin.PostAsJsonAsync(
            "/api/v1/modules/schedules/preview",
            new PreviewModuleStateRequest("Enabled"))).EnsureSuccessStatusCode().Content.ReadFromJsonAsync<ModuleStateChangePreviewDto>())!;
        Assert.True(reenableSchedulesPreview.CanExecute);
        var reenabledSchedules = (await (await admin.PutAsJsonAsync(
            "/api/v1/modules/schedules/state",
            new UpdateModuleStateRequest("Enabled", reenableSchedulesPreview.RowVersion, "V07 re-enable schedules module")))
            .EnsureSuccessStatusCode().Content.ReadFromJsonAsync<ModuleStatusDto>())!;
        Assert.Equal("Enabled", reenabledSchedules.Status);

        var cleanupAfterReenable = (await admin.GetFromJsonAsync<JobScheduleDto>($"/api/v1/schedules/{cleanupSched.Id}"))!;
        Assert.Equal("Paused", cleanupAfterReenable.Status);
        Assert.Equal("MODULE_DISABLED", cleanupAfterReenable.PauseReason);
        Assert.Null(cleanupAfterReenable.NextRunAtUtc);

        output.WriteLine("V07 required/dependency/draining/enforcement/re-enable + schedules-disable pause passed.");
    }

    [PostgresFact]
    public async Task V07_PendingRestart_AndMissingConfigPreconditionBlock()
    {
        var blocker = new ToggleablePreconditionCheck("announcements");
        await using var app = new PostgresApp
        {
            RequireRestartKeys = "schedules",
            ExtraPreconditionChecks = [blocker]
        };
        using var admin = await app.LoginAsync("sysadmin");

        // 1. PendingRestart on `schedules`: disable -> PendingRestart -> simulate host restart -> Disabled
        var schedPreview = (await (await admin.PostAsJsonAsync(
            "/api/v1/modules/schedules/preview",
            new PreviewModuleStateRequest("Disabled"))).EnsureSuccessStatusCode().Content.ReadFromJsonAsync<ModuleStateChangePreviewDto>())!;
        Assert.True(schedPreview.WillRequireRestart);

        var pending = (await (await admin.PutAsJsonAsync(
            "/api/v1/modules/schedules/state",
            new UpdateModuleStateRequest("Disabled", schedPreview.RowVersion, "V07 pending restart disable")))
            .EnsureSuccessStatusCode().Content.ReadFromJsonAsync<ModuleStatusDto>())!;
        Assert.Equal("PendingRestart", pending.Status);
        Assert.Equal("Disabled", pending.DesiredStatus);

        // Simulate host restart reconciliation -> PendingRestart settles to Disabled
        var reconciler = app.Services.GetRequiredService<ModuleStartupReconciler>();
        await reconciler.ReconcileAsync(default);

        var afterRestart = (await admin.GetFromJsonAsync<List<ModuleStatusDto>>("/api/v1/modules"))!
            .Single(m => m.Key == "schedules");
        Assert.Equal("Disabled", afterRestart.Status);
        var schedApi = await admin.GetAsync("/api/v1/schedules");
        Assert.Equal(HttpStatusCode.Forbidden, schedApi.StatusCode);
        Assert.Equal("MODULE_DISABLED", await ReadProblemCodeAsync(schedApi));

        // 2. Missing config precondition blocks enabling `announcements` (409 MODULE_PRECONDITION_FAILED)
        var annDisablePreview = (await (await admin.PostAsJsonAsync(
            "/api/v1/modules/announcements/preview",
            new PreviewModuleStateRequest("Disabled"))).EnsureSuccessStatusCode().Content.ReadFromJsonAsync<ModuleStateChangePreviewDto>())!;
        var annDisabled = (await (await admin.PutAsJsonAsync(
            "/api/v1/modules/announcements/state",
            new UpdateModuleStateRequest("Disabled", annDisablePreview.RowVersion, "disable before precondition test")))
            .EnsureSuccessStatusCode().Content.ReadFromJsonAsync<ModuleStatusDto>())!;
        Assert.Equal("Disabled", annDisabled.Status);

        blocker.ShouldFail = true;
        var blockedEnablePreview = (await (await admin.PostAsJsonAsync(
            "/api/v1/modules/announcements/preview",
            new PreviewModuleStateRequest("Enabled"))).EnsureSuccessStatusCode().Content.ReadFromJsonAsync<ModuleStateChangePreviewDto>())!;
        Assert.False(blockedEnablePreview.CanExecute);
        Assert.Contains(blockedEnablePreview.Blockers, b => b.Contains("CONFIG_MISSING", StringComparison.Ordinal));

        var blockedEnableExec = await admin.PutAsJsonAsync(
            "/api/v1/modules/announcements/state",
            new UpdateModuleStateRequest("Enabled", blockedEnablePreview.RowVersion, "try enable with missing config"));
        Assert.Equal(HttpStatusCode.Conflict, blockedEnableExec.StatusCode);
        Assert.Equal("MODULE_PRECONDITION_FAILED", await ReadProblemCodeAsync(blockedEnableExec));

        // Fix config precondition -> enable succeeds cleanly
        blocker.ShouldFail = false;
        var fixedEnable = (await (await admin.PutAsJsonAsync(
            "/api/v1/modules/announcements/state",
            new UpdateModuleStateRequest("Enabled", blockedEnablePreview.RowVersion, "config restored")))
            .EnsureSuccessStatusCode().Content.ReadFromJsonAsync<ModuleStatusDto>())!;
        Assert.Equal("Enabled", fixedEnable.Status);
        output.WriteLine("V07 PendingRestart + PreconditionCheck passed.");
    }

    private sealed class ToggleablePreconditionCheck(string moduleKey) : IModulePreconditionCheck
    {
        public string ModuleKey => moduleKey;
        public bool ShouldFail { get; set; }

        public Task<IReadOnlyList<ModulePreconditionResult>> EvaluateEnableAsync(CancellationToken ct)
        {
            IReadOnlyList<ModulePreconditionResult> results = ShouldFail
                ? [new ModulePreconditionResult(false, "CONFIG_MISSING", "缺少必需的模块配置项")]
                : [new ModulePreconditionResult(true, "CONFIG_OK", "模块配置校验通过")];
            return Task.FromResult(results);
        }
    }
}
