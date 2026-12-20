using EnterpriseAdmin.Api.Modules.Jobs.Contracts;
using System.Text.Json;
using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Common.Extensions;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Audit.Services;
using EnterpriseAdmin.Api.Modules.Jobs.Controllers;
using EnterpriseAdmin.Api.Modules.Jobs.Entities;
using EnterpriseAdmin.Api.Modules.Jobs.Persistence;
using EnterpriseAdmin.Api.Modules.Jobs.Services;
using EnterpriseAdmin.Api.Modules.Organization.Entities;
using EnterpriseAdmin.Api.Modules.Organization.Persistence;
using EnterpriseAdmin.Api.Modules.Permissions.Services;
using EnterpriseAdmin.Api.Modules.Profile.Dtos;
using EnterpriseAdmin.Api.Modules.Profile.Services;
using EnterpriseAdmin.Api.Modules.System.Domain;
using EnterpriseAdmin.Api.Modules.System.Entities;
using EnterpriseAdmin.Api.Modules.System.Services;
using EnterpriseAdmin.Api.Modules.System.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace EnterpriseAdmin.UnitTests;

public sealed class PersonalCenterAndDefaultsUnitTests
{
    private static AppDbContext CreateDb() =>
        new(new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase($"ProfileTests_{Guid.NewGuid()}")
            .Options);

    private static SystemSettingValidator CreateValidator()
    {
        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(new ConfigurationManager());
        services.AddEnterpriseAdminModules();
        using var provider = services.BuildServiceProvider();
        return provider.GetRequiredService<SystemSettingValidator>();
    }

    [Fact]
    public async Task Preferences_GroupIsolationAndResetToSiteDefaults_WorksAsSpecified()
    {
        await using var db = CreateDb();
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 15, 10, 0, 0, TimeSpan.Zero));
        var user = new ApplicationUser
        {
            Id = Guid.NewGuid(),
            UserName = "alice",
            DisplayName = "Alice",
            Email = "alice@example.local",
            IsActive = true,
            AvatarRowVersion = Guid.NewGuid(),
            CreatedAtUtc = clock.GetUtcNow().UtcDateTime,
            UpdatedAtUtc = clock.GetUtcNow().UtcDateTime
        };
        db.Users.Add(user);
        await db.SaveChangesAsync();

        var service = new ProfileService(
            db,
            new AuthorizationScopeService(db),
            new EfSystemSettingsReader(db, CreateValidator()),
            new AuditWriter(db, timeProvider: clock),
            new EfAvatarFileManager(db),
            new EfProfileAccountAccess(db),
            fileStorage: null,
            timeProvider: clock);

        // 1. Set dark theme in appearance group
        var appearance = await service.PatchPreferenceGroupAsync(
            new PatchPreferenceGroupCommand(user.Id, ProfileService.GroupAppearance, new PatchPreferenceGroupRequest(
                RowVersion: null,
                Values: new Dictionary<string, JsonElement?>
                {
                    ["navTheme"] = JsonSerializer.SerializeToElement("realDark")
                })),
            default);
        Assert.Equal("realDark", appearance.Effective["navTheme"].GetString());

        // 2. Set timezone only in locale group -> language and dark theme remain intact (F01-B)
        var locale = await service.PatchPreferenceGroupAsync(
            new PatchPreferenceGroupCommand(user.Id, ProfileService.GroupLocale, new PatchPreferenceGroupRequest(
                RowVersion: null,
                Values: new Dictionary<string, JsonElement?>
                {
                    ["timezone"] = JsonSerializer.SerializeToElement("America/New_York")
                })),
            default);
        Assert.Equal("America/New_York", locale.Effective["timezone"].GetString());
        Assert.Equal("zh-CN", locale.Effective["locale"].GetString());

        var afterTimezone = await service.GetPreferencesAsync(user.Id, default);
        Assert.Equal("realDark", afterTimezone.Appearance.Effective["navTheme"].GetString());
        Assert.Equal("America/New_York", afterTimezone.Locale.Effective["timezone"].GetString());

        // 3. Stale rowVersion on same group returns 409 Conflict
        var conflict = await Assert.ThrowsAsync<ApiException>(() => service.PatchPreferenceGroupAsync(
            new PatchPreferenceGroupCommand(user.Id, ProfileService.GroupLocale, new PatchPreferenceGroupRequest(
                RowVersion: Guid.NewGuid(),
                Values: new Dictionary<string, JsonElement?>
                {
                    ["timezone"] = JsonSerializer.SerializeToElement("UTC")
                })),
            default));
        Assert.Equal(409, conflict.StatusCode);
        Assert.Equal("PREFERENCE_VERSION_CONFLICT", conflict.Code);

        // 4. Reset locale to follow system -> admin changes site default -> user immediately sees new default
        await service.PatchPreferenceGroupAsync(new PatchPreferenceGroupCommand(
            user.Id,
            ProfileService.GroupLocale,
            new PatchPreferenceGroupRequest(RowVersion: locale.RowVersion, ResetToDefault: true)), default);

        db.SystemSettings.Add(new SystemSetting
        {
            Key = SystemSettingValidator.DefaultTimezone,
            Value = "Asia/Tokyo",
            Description = "默认显示时区",
            UpdatedAtUtc = clock.GetUtcNow().UtcDateTime
        });
        await db.SaveChangesAsync();

        var afterSiteUpdate = await service.GetPreferencesAsync(user.Id, default);
        Assert.Equal("Asia/Tokyo", afterSiteUpdate.Locale.Effective["timezone"].GetString());
        Assert.Empty(afterSiteUpdate.Locale.Overrides);
        // Appearance dark theme still preserved
        Assert.Equal("realDark", afterSiteUpdate.Appearance.Effective["navTheme"].GetString());
        // Preference edits must not write to global audit_events
        Assert.Empty(await db.AuditEvents.ToListAsync());
    }

    [Fact]
    public async Task AvatarLifecycle_ConflictPreservesOldAvatarAndCleanupRespectsFileLinks()
    {
        await using var db = CreateDb();
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 15, 10, 0, 0, TimeSpan.Zero));
        var storage = new FakeFileStorage();
        var user = new ApplicationUser
        {
            Id = Guid.NewGuid(),
            UserName = "bob",
            DisplayName = "Bob",
            Email = "bob@example.local",
            IsActive = true,
            AvatarRowVersion = Guid.NewGuid(),
            CreatedAtUtc = clock.GetUtcNow().UtcDateTime,
            UpdatedAtUtc = clock.GetUtcNow().UtcDateTime
        };
        var file1 = new StoredFile
        {
            Id = Guid.NewGuid(),
            StorageKey = "20261215/avatar1.png",
            OriginalFileName = "avatar1.png",
            ContentType = "image/png",
            SizeBytes = 128,
            OwnerId = user.Id,
            Purpose = FilePurpose.Avatar,
            Status = "Active",
            CreatedAtUtc = clock.GetUtcNow().UtcDateTime,
            ExpiresAtUtc = clock.GetUtcNow().UtcDateTime.AddHours(24)
        };
        var file2 = new StoredFile
        {
            Id = Guid.NewGuid(),
            StorageKey = "20261215/avatar2.png",
            OriginalFileName = "avatar2.png",
            ContentType = "image/png",
            SizeBytes = 128,
            OwnerId = user.Id,
            Purpose = FilePurpose.Avatar,
            Status = "Active",
            CreatedAtUtc = clock.GetUtcNow().UtcDateTime,
            ExpiresAtUtc = clock.GetUtcNow().UtcDateTime.AddHours(24)
        };
        storage.Files[file1.StorageKey] = [1, 2, 3];
        storage.Files[file2.StorageKey] = [4, 5, 6];
        db.Users.Add(user);
        db.Files.AddRange(file1, file2);
        await db.SaveChangesAsync();

        var service = new ProfileService(
            db,
            new AuthorizationScopeService(db),
            new EfSystemSettingsReader(db, CreateValidator()),
            new AuditWriter(db, timeProvider: clock),
            new EfAvatarFileManager(db),
            new EfProfileAccountAccess(db),
            storage,
            clock);

        // 1. Save file1 as avatar -> linked, ExpiresAtUtc cleared, audit written
        var saved1 = await service.UpdateAvatarAsync(
            new UpdateAvatarCommand(user.Id, new UpdateAvatarRequest(file1.Id, user.AvatarRowVersion), "trace-1"), default);
        Assert.Equal(file1.Id, saved1.AvatarFileId);
        Assert.Single(await db.FileLinks.ToListAsync());
        Assert.Null((await db.Files.SingleAsync(f => f.Id == file1.Id)).ExpiresAtUtc);
        Assert.Single(await db.AuditEvents.Where(a => a.Action == "me.avatar.update").ToListAsync());

        // 2. Stale rowVersion conflict keeps file1 intact and leaves file2 unlinked (F01-C)
        var conflict = await Assert.ThrowsAsync<ApiException>(() =>
            service.UpdateAvatarAsync(
                new UpdateAvatarCommand(user.Id, new UpdateAvatarRequest(file2.Id, Guid.NewGuid()), "trace-2"), default));
        Assert.Equal(409, conflict.StatusCode);
        Assert.Equal("AVATAR_VERSION_CONFLICT", conflict.Code);
        Assert.Equal(file1.Id, (await db.Users.SingleAsync(u => u.Id == user.Id)).AvatarFileId);
        Assert.Single(await db.FileLinks.Where(l => l.FileId == file1.Id).ToListAsync());

        // 3. Even if file1 had an expiry date, an active file_link blocks cleanup (F03-B), while unlinked file2 is cleaned after 24h
        clock.Advance(TimeSpan.FromHours(25));
        var cleaned1 = await MaintenanceJobs.CleanupExpiredFilesAsync(db, storage, clock.GetUtcNow().UtcDateTime, default);
        Assert.Equal(1, cleaned1);
        Assert.Equal("Active", (await db.Files.SingleAsync(f => f.Id == file1.Id)).Status);
        Assert.Equal("Expired", (await db.Files.SingleAsync(f => f.Id == file2.Id)).Status);
        Assert.True(storage.Files.ContainsKey(file1.StorageKey));
        Assert.False(storage.Files.ContainsKey(file2.StorageKey));

        // 4. Delete avatar removes last link and schedules file1 for cleanup; repeated cleanup after retention is idempotent
        var deleted = await service.DeleteAvatarAsync(new DeleteAvatarCommand(user.Id, saved1.AvatarRowVersion, "trace-3"), default);
        Assert.Null(deleted.AvatarFileId);
        Assert.Empty(await db.FileLinks.ToListAsync());

        clock.Advance(TimeSpan.FromHours(25));
        var cleaned2 = await MaintenanceJobs.CleanupExpiredFilesAsync(db, storage, clock.GetUtcNow().UtcDateTime, default);
        var cleaned3 = await MaintenanceJobs.CleanupExpiredFilesAsync(db, storage, clock.GetUtcNow().UtcDateTime, default);
        Assert.Equal(1, cleaned2);
        Assert.Equal(0, cleaned3);
        Assert.Equal("Expired", (await db.Files.SingleAsync(f => f.Id == file1.Id)).Status);
    }

    [Fact]
    public async Task FileCenter_DegradesGracefully_WhenFileStorageIsDisabled()
    {
        await using var db = CreateDb();
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 15, 0, 0, 0, TimeSpan.Zero));
        var user = new ApplicationUser
        {
            Id = Guid.CreateVersion7(),
            UserName = "nostorage",
            DisplayName = "无文件用户",
            IsActive = true,
            CreatedAtUtc = clock.GetUtcNow().UtcDateTime,
            UpdatedAtUtc = clock.GetUtcNow().UtcDateTime
        };
        db.Users.Add(user);
        await db.SaveChangesAsync();

        var fileCenter = new FileCenterService(db, new AuthorizationScopeService(db), new EfUserDirectoryReader(db), new AuditWriter(db, timeProvider: clock), [], fileStorage: null, timeProvider: clock);
        var purposes = fileCenter.GetPurposes();
        Assert.False(purposes.FileStorageEnabled);

        var restoreEx = await Assert.ThrowsAsync<ApiException>(() =>
            fileCenter.RestoreMineAsync(new UserFileCommand(user.Id, Guid.CreateVersion7(), "trace-disabled"), default));
        Assert.Equal(409, restoreEx.StatusCode);
        Assert.Equal("FILE_STORAGE_DISABLED", restoreEx.Code);

        // Profile preferences still work without IFileStorage
        var profileService = new ProfileService(db, new AuthorizationScopeService(db), new EfSystemSettingsReader(db, CreateValidator()), new AuditWriter(db, timeProvider: clock), new EfAvatarFileManager(db), new EfProfileAccountAccess(db), fileStorage: null, timeProvider: clock);
        var profile = await profileService.GetProfileAsync(user.Id, default);
        Assert.False(profile.FileStorageEnabled);
        var patched = await profileService.PatchPreferenceGroupAsync(new PatchPreferenceGroupCommand(
            user.Id, ProfileService.GroupLocale, new PatchPreferenceGroupRequest(
                Values: new Dictionary<string, JsonElement?> { ["timezone"] = JsonSerializer.SerializeToElement("UTC") })), default);
        Assert.Equal("UTC", patched.Effective["timezone"].GetString());
    }

    [Fact]
    public async Task Timezone_RejectsNonIanaWindowsIds_AndTablesGroupEnforcesCaps_AndRestoreRejectsExpired()
    {
        Assert.True(SystemSettingValidator.TryNormalizeIanaTimezone("Asia/Shanghai", out var sh));
        Assert.Equal("Asia/Shanghai", sh);
        Assert.True(SystemSettingValidator.TryNormalizeIanaTimezone("UTC", out _));
        Assert.False(SystemSettingValidator.TryNormalizeIanaTimezone("China Standard Time", out _));
        Assert.False(SystemSettingValidator.TryNormalizeIanaTimezone("Not/A_Zone", out _));

        await using var db = CreateDb();
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 15, 0, 0, 0, TimeSpan.Zero));
        var storage = new FakeFileStorage();
        var user = new ApplicationUser
        {
            Id = Guid.CreateVersion7(),
            UserName = "validator_user",
            DisplayName = "校验用户",
            IsActive = true,
            CreatedAtUtc = clock.GetUtcNow().UtcDateTime,
            UpdatedAtUtc = clock.GetUtcNow().UtcDateTime
        };
        var expiredDeleted = new StoredFile
        {
            Id = Guid.CreateVersion7(),
            StorageKey = "20261215/expired-deleted.png",
            OriginalFileName = "expired.png",
            ContentType = "image/png",
            SizeBytes = 128,
            OwnerId = user.Id,
            Purpose = FilePurpose.General,
            Status = "Deleted",
            CreatedAtUtc = clock.GetUtcNow().UtcDateTime.AddHours(-30),
            DeletedAtUtc = clock.GetUtcNow().UtcDateTime.AddHours(-25),
            ExpiresAtUtc = clock.GetUtcNow().UtcDateTime.AddHours(-1)
        };
        storage.Files[expiredDeleted.StorageKey] = [1, 2, 3];
        db.Users.Add(user);
        db.Files.Add(expiredDeleted);
        await db.SaveChangesAsync();

        var profileService = new ProfileService(db, new AuthorizationScopeService(db), new EfSystemSettingsReader(db, CreateValidator()), new AuditWriter(db, timeProvider: clock), new EfAvatarFileManager(db), new EfProfileAccountAccess(db), storage, clock);

        // Windows timezone ID must be rejected
        var tzEx = await Assert.ThrowsAsync<ApiException>(() =>
            profileService.PatchPreferenceGroupAsync(new PatchPreferenceGroupCommand(
                user.Id, ProfileService.GroupLocale, new PatchPreferenceGroupRequest(
                    Values: new Dictionary<string, JsonElement?> { ["timezone"] = JsonSerializer.SerializeToElement("China Standard Time") })), default));
        Assert.Equal(400, tzEx.StatusCode);

        // Tables group accepts valid columnWidths and rejects out-of-range widths
        var validWidths = await profileService.PatchPreferenceGroupAsync(new PatchPreferenceGroupCommand(
            user.Id, ProfileService.GroupTables, new PatchPreferenceGroupRequest(
            Values: new Dictionary<string, JsonElement?>
            {
                ["organization.users"] = JsonSerializer.SerializeToElement(new
                {
                    density = "middle",
                    columnWidths = new Dictionary<string, double> { ["name"] = 240.4 }
                })
            })), default);
        Assert.Equal(240, validWidths.Effective["organization.users"].GetProperty("columnWidths").GetProperty("name").GetInt32());

        var badWidthEx = await Assert.ThrowsAsync<ApiException>(() =>
            profileService.PatchPreferenceGroupAsync(new PatchPreferenceGroupCommand(
                user.Id, ProfileService.GroupTables, new PatchPreferenceGroupRequest(
                RowVersion: validWidths.RowVersion,
                Values: new Dictionary<string, JsonElement?>
                {
                    ["organization.users"] = JsonSerializer.SerializeToElement(new
                    {
                        columnWidths = new Dictionary<string, int> { ["name"] = 20 }
                    })
                })), default));
        Assert.Equal(400, badWidthEx.StatusCode);

        // Tables group rejects > MaxTablePreferenceEntries
        var tooMany = new Dictionary<string, JsonElement?>();
        for (var i = 0; i <= ProfileService.MaxTablePreferenceEntries; i++)
        {
            tooMany[$"table.key_{i}"] = JsonSerializer.SerializeToElement(new { density = "small" });
        }
        var capEx = await Assert.ThrowsAsync<ApiException>(() =>
            profileService.PatchPreferenceGroupAsync(new PatchPreferenceGroupCommand(
                user.Id, ProfileService.GroupTables, new PatchPreferenceGroupRequest(RowVersion: validWidths.RowVersion, Values: tooMany)), default));
        Assert.Equal(400, capEx.StatusCode);

        // Restore rejects recycled file past its 24h retention window
        var fileCenter = new FileCenterService(db, new AuthorizationScopeService(db), new EfUserDirectoryReader(db), new AuditWriter(db, timeProvider: clock), [], storage, clock);
        var expEx = await Assert.ThrowsAsync<ApiException>(() =>
            fileCenter.RestoreMineAsync(new UserFileCommand(user.Id, expiredDeleted.Id, "trace-expired-restore"), default));
        Assert.Equal(409, expEx.StatusCode);
        Assert.Equal("FILE_EXPIRED", expEx.Code);
    }

    private sealed class FakeFileStorage : IFileStorage
    {
        public Dictionary<string, byte[]> Files { get; } = new(StringComparer.Ordinal);
        public long MaxUploadSizeBytes => 10 * 1024 * 1024;
        public string CreateKey(string extension) => throw new NotSupportedException();
        public Task WriteAsync(string storageKey, Stream content, CancellationToken ct) => throw new NotSupportedException();
        public Task<Stream?> OpenReadAsync(string storageKey, CancellationToken ct) =>
            Task.FromResult<Stream?>(Files.TryGetValue(storageKey, out var bytes) ? new MemoryStream(bytes) : null);
        public Task DeleteAsync(string storageKey, CancellationToken ct)
        {
            Files.Remove(storageKey);
            return Task.CompletedTask;
        }
    }
}
