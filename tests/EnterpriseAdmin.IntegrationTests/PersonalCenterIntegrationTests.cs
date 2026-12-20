using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using EnterpriseAdmin.Api.Modules.Auth.Dtos;
using EnterpriseAdmin.Api.Modules.Jobs.Dtos;
using EnterpriseAdmin.Api.Modules.Jobs.Services;
using EnterpriseAdmin.Api.Modules.Profile.Dtos;
using EnterpriseAdmin.Api.Modules.System.Controllers;
using EnterpriseAdmin.Api.Modules.System.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace EnterpriseAdmin.IntegrationTests;

public sealed class PersonalCenterIntegrationTests
{
    // Valid minimal 1x1 PNG file bytes
    private static readonly byte[] ValidPngBytes = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+X2dIAAAAASUVORK5CYII=");

    [PostgresFact]
    public async Task F01A_CrossDevicePreferenceSyncAndAccountIsolation()
    {
        await using var app = new PostgresApp();
        using var device1A = await app.LoginAsync("emp.a");
        using var device2A = await app.LoginAsync("emp.a");
        using var userB = await app.LoginAsync("emp.b");

        // Device 1 sets dark theme for A
        var initialA = await device1A.GetFromJsonAsync<UserPreferencesDto>("/api/v1/me/preferences");
        Assert.Equal("light", initialA!.Appearance.Effective["navTheme"].GetString());

        var patchRes = await device1A.PatchAsJsonAsync("/api/v1/me/preferences/appearance", new
        {
            rowVersion = initialA.Appearance.RowVersion,
            values = new { navTheme = "realDark", layout = "side" }
        });
        Assert.Equal(HttpStatusCode.OK, patchRes.StatusCode);

        // Device 2 logs in as A -> sees persisted dark theme
        var reloadedA = await device2A.GetFromJsonAsync<UserPreferencesDto>("/api/v1/me/preferences");
        Assert.Equal("realDark", reloadedA!.Appearance.Effective["navTheme"].GetString());
        Assert.Equal("side", reloadedA.Appearance.Effective["layout"].GetString());

        // User B sees default light theme (zero leakage from A)
        var prefsB = await userB.GetFromJsonAsync<UserPreferencesDto>("/api/v1/me/preferences");
        Assert.Equal("light", prefsB!.Appearance.Effective["navTheme"].GetString());
        Assert.Empty(prefsB.Appearance.Overrides);
    }

    [PostgresFact]
    public async Task F01B_GroupIsolationAndResetFollowsAdminSiteDefaults()
    {
        await using var app = new PostgresApp();
        using var admin = await app.LoginAsync("sysadmin");
        using var userA = await app.LoginAsync("emp.a");
        using var userB = await app.LoginAsync("emp.b");

        // User A configures dark theme + zh-CN explicitly, then updates ONLY timezone
        var prefs0 = await userA.GetFromJsonAsync<UserPreferencesDto>("/api/v1/me/preferences");
        var appPatch = await userA.PatchAsJsonAsync("/api/v1/me/preferences/appearance", new
        {
            rowVersion = prefs0!.Appearance.RowVersion,
            values = new { navTheme = "realDark" }
        });
        Assert.Equal(HttpStatusCode.OK, appPatch.StatusCode);

        var locPatch1 = await userA.PatchAsJsonAsync("/api/v1/me/preferences/locale", new
        {
            rowVersion = prefs0.Locale.RowVersion,
            values = new { locale = "en-US" }
        });
        Assert.Equal(HttpStatusCode.OK, locPatch1.StatusCode);
        var locGroup1 = await locPatch1.Content.ReadFromJsonAsync<PreferenceGroupDto>();

        var locPatch2 = await userA.PatchAsJsonAsync("/api/v1/me/preferences/locale", new
        {
            rowVersion = locGroup1!.RowVersion,
            values = new { timezone = "America/New_York" }
        });
        Assert.Equal(HttpStatusCode.OK, locPatch2.StatusCode);
        var locGroup2 = await locPatch2.Content.ReadFromJsonAsync<PreferenceGroupDto>();

        // Verify language & dark theme remained intact
        var checkA = await userA.GetFromJsonAsync<UserPreferencesDto>("/api/v1/me/preferences");
        Assert.Equal("realDark", checkA!.Appearance.Effective["navTheme"].GetString());
        Assert.Equal("en-US", checkA.Locale.Effective["locale"].GetString());
        Assert.Equal("America/New_York", checkA.Locale.Effective["timezone"].GetString());

        // User B keeps an explicit UTC override
        var prefsB0 = await userB.GetFromJsonAsync<UserPreferencesDto>("/api/v1/me/preferences");
        var patchB = await userB.PatchAsJsonAsync("/api/v1/me/preferences/locale", new
        {
            rowVersion = prefsB0!.Locale.RowVersion,
            values = new { timezone = "UTC" }
        });
        Assert.Equal(HttpStatusCode.OK, patchB.StatusCode);

        // User A resets locale to follow system
        var resetA = await userA.PatchAsJsonAsync("/api/v1/me/preferences/locale", new
        {
            rowVersion = locGroup2!.RowVersion,
            resetToDefault = true
        });
        Assert.Equal(HttpStatusCode.OK, resetA.StatusCode);

        // Admin changes site default timezone to Asia/Tokyo
        var settings = await admin.GetFromJsonAsync<SystemSettingDto[]>("/api/v1/settings");
        var tzSetting = settings!.Single(s => s.Key == SystemSettingValidator.DefaultTimezone);
        var updateSetting = await admin.PatchAsJsonAsync("/api/v1/settings", new
        {
            settings = new Dictionary<string, string> { [SystemSettingValidator.DefaultTimezone] = "Asia/Tokyo" },
            rowVersions = new Dictionary<string, string?> { [SystemSettingValidator.DefaultTimezone] = tzSetting.RowVersion }
        });
        Assert.Equal(HttpStatusCode.OK, updateSetting.StatusCode);

        // User A follows new site default Asia/Tokyo while User B keeps explicit UTC override
        var finalA = await userA.GetFromJsonAsync<UserPreferencesDto>("/api/v1/me/preferences");
        var finalB = await userB.GetFromJsonAsync<UserPreferencesDto>("/api/v1/me/preferences");
        Assert.Equal("Asia/Tokyo", finalA!.Locale.Effective["timezone"].GetString());
        Assert.Equal("realDark", finalA.Appearance.Effective["navTheme"].GetString());
        Assert.Equal("UTC", finalB!.Locale.Effective["timezone"].GetString());
    }

    private static async Task<StoredFileDto> UploadPngAsync(HttpClient client, string fileName)
    {
        using var form = new MultipartFormDataContent();
        var content = new ByteArrayContent(ValidPngBytes);
        content.Headers.ContentType = MediaTypeHeaderValue.Parse("image/png");
        form.Add(content, "file", fileName);
        using var res = await client.PostAsync("/api/v1/files?purpose=avatar", form);
        Assert.Equal(HttpStatusCode.Created, res.StatusCode);
        return (await res.Content.ReadFromJsonAsync<StoredFileDto>())!;
    }

    [PostgresFact]
    public async Task ConcurrentFirstAvatar_OnlyOneSaveCommits() => await RaceAvatarWritesAsync(false);

    [PostgresFact]
    public async Task ConcurrentAvatarReplacementAndDeletion_OnlyOneChangeCommits() => await RaceAvatarWritesAsync(true);

    private static async Task RaceAvatarWritesAsync(bool replace)
    {
        await using var app = new PostgresApp();
        using var client = await app.LoginAsync("emp.a");
        var profile = (await client.GetFromJsonAsync<UserProfileDto>("/api/v1/me/profile"))!;
        Task<HttpResponseMessage> SaveAsync(Guid fileId) =>
            client.PutAsJsonAsync("/api/v1/me/avatar", new { fileId, rowVersion = profile.AvatarRowVersion });

        var first = await UploadPngAsync(client, "first.png");
        var second = await UploadPngAsync(client, "second.png");
        if (replace)
        {
            using var initial = await SaveAsync(first.Id);
            initial.EnsureSuccessStatusCode();
            profile = (await initial.Content.ReadFromJsonAsync<UserProfileDto>())!;
        }

        app.SynchronizeAvatarWrites();
        var results = await Task.WhenAll(SaveAsync(second.Id), replace
            ? client.DeleteAsync($"/api/v1/me/avatar?rowVersion={profile.AvatarRowVersion}")
            : SaveAsync(first.Id));
        var success = Assert.Single(results, r => r.StatusCode == HttpStatusCode.OK);
        Assert.Single(results, r => r.StatusCode == HttpStatusCode.Conflict);
        var saved = (await success.Content.ReadFromJsonAsync<UserProfileDto>())!;
        var current = (await client.GetFromJsonAsync<UserProfileDto>("/api/v1/me/profile"))!;
        Assert.Equal(saved.AvatarRowVersion, current.AvatarRowVersion);
        Assert.Equal(saved.AvatarFileId, current.AvatarFileId);
        await using var db = app.CreateDb();
        var expected = current.AvatarFileId is Guid id ? new[] { id } : Array.Empty<Guid>();
        Assert.Equal(expected, await db.FileLinks.Select(l => l.FileId).ToArrayAsync());
        Assert.Equal(expected, await db.Files.Where(f => f.ExpiresAtUtc == null).Select(f => f.Id).ToArrayAsync());
        var expectedAvatarAudits = replace ? 2 : 1;
        await PostgresApp.WaitUntilAsync(async () =>
            await db.AuditEvents.CountAsync(a => a.Outcome == "Success" && (a.Action == "me.updateavatar" || a.Action == "me.deleteavatar")) == expectedAvatarAudits);
        Assert.Equal(expectedAvatarAudits, await db.AuditEvents.CountAsync(a => a.Outcome == "Success" && (a.Action == "me.updateavatar" || a.Action == "me.deleteavatar")));
        Assert.Equal(2 - expected.Length, await MaintenanceJobs.CleanupExpiredFilesAsync(db,
            app.Services.GetRequiredService<IFileStorage>(), DateTime.UtcNow.AddDays(2), default));
    }

    [PostgresFact]
    public async Task F01C_AvatarUploadConflictProtectionAndFileLinkCleanup()
    {
        await using var app = new PostgresApp();
        using var client = await app.LoginAsync("emp.a");

        // 1. Unsupported avatar format returns 415
        using (var badForm = new MultipartFormDataContent())
        {
            var badContent = new ByteArrayContent("not-an-image"u8.ToArray());
            badContent.Headers.ContentType = MediaTypeHeaderValue.Parse("text/plain");
            badForm.Add(badContent, "file", "notes.txt");
            var badRes = await client.PostAsync("/api/v1/files?purpose=avatar", badForm);
            Assert.Equal(HttpStatusCode.UnsupportedMediaType, badRes.StatusCode);
        }

        // 2. Upload & save first avatar
        var profile0 = await client.GetFromJsonAsync<UserProfileDto>("/api/v1/me/profile");
        var file1 = await UploadPngAsync(client, "avatar1.png");
        var save1Res = await client.PutAsJsonAsync("/api/v1/me/avatar", new
        {
            fileId = file1.Id,
            rowVersion = profile0!.AvatarRowVersion
        });
        Assert.Equal(HttpStatusCode.OK, save1Res.StatusCode);
        var profile1 = await save1Res.Content.ReadFromJsonAsync<UserProfileDto>();
        Assert.Equal(file1.Id, profile1!.AvatarFileId);
        Assert.Equal($"/api/v1/files/{file1.Id}/preview", profile1.AvatarUrl);

        // GET /auth/me reflects updated avatarUrl and preview serves image/png
        var me = await client.GetFromJsonAsync<CurrentUserDto>("/api/v1/auth/me");
        Assert.Equal(profile1.AvatarUrl, me!.AvatarUrl);
        var preview1 = await client.GetAsync(profile1.AvatarUrl);
        Assert.Equal(HttpStatusCode.OK, preview1.StatusCode);
        Assert.Equal("image/png", preview1.Content.Headers.ContentType?.MediaType);

        // 3. Stage second avatar, simulate 409 conflict using stale rowVersion -> old avatar still active
        var file2 = await UploadPngAsync(client, "avatar2.png");
        var staleSave = await client.PutAsJsonAsync("/api/v1/me/avatar", new
        {
            fileId = file2.Id,
            rowVersion = profile0.AvatarRowVersion
        });
        Assert.Equal(HttpStatusCode.Conflict, staleSave.StatusCode);
        Assert.Equal("AVATAR_VERSION_CONFLICT", (await staleSave.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());

        // 4. Cleanup after 25h removes unreferenced file2 while linked file1 remains readable
        await using (var db = app.CreateDb())
        {
            var storage = app.Services.GetRequiredService<IFileStorage>();
            var future = DateTime.UtcNow.AddHours(25);
            var cleaned = await MaintenanceJobs.CleanupExpiredFilesAsync(db, storage, future, default);
            Assert.Equal(1, cleaned);
            Assert.Equal("Active", (await db.Files.AsNoTracking().SingleAsync(f => f.Id == file1.Id)).Status);
            Assert.Equal("Expired", (await db.Files.AsNoTracking().SingleAsync(f => f.Id == file2.Id)).Status);
        }

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(profile1.AvatarUrl)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/v1/files/{file2.Id}/preview")).StatusCode);

        // 5. Delete avatar -> removes link and schedules file1 cleanup (idempotent across repeated sweeps)
        Assert.Equal(HttpStatusCode.BadRequest, (await client.DeleteAsync("/api/v1/me/avatar")).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await client.DeleteAsync($"/api/v1/me/avatar?rowVersion={profile0.AvatarRowVersion}")).StatusCode);
        var delRes = await client.DeleteAsync($"/api/v1/me/avatar?rowVersion={profile1.AvatarRowVersion}");
        Assert.Equal(HttpStatusCode.OK, delRes.StatusCode);
        var profileAfterDel = await delRes.Content.ReadFromJsonAsync<UserProfileDto>();
        Assert.Null(profileAfterDel!.AvatarFileId);

        await using (var db = app.CreateDb())
        {
            var storage = app.Services.GetRequiredService<IFileStorage>();
            var future = DateTime.UtcNow.AddHours(48);
            Assert.Equal(1, await MaintenanceJobs.CleanupExpiredFilesAsync(db, storage, future, default));
            Assert.Equal(0, await MaintenanceJobs.CleanupExpiredFilesAsync(db, storage, future, default));
            Assert.Equal("Expired", (await db.Files.AsNoTracking().SingleAsync(f => f.Id == file1.Id)).Status);
        }
    }
}
