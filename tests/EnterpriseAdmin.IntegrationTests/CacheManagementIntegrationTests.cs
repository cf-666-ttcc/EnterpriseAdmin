using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using EnterpriseAdmin.Api.Modules.Auth.Dtos;
using EnterpriseAdmin.Api.Modules.CacheManagement.Dtos;
using Microsoft.EntityFrameworkCore;

namespace EnterpriseAdmin.IntegrationTests;

public sealed class CacheManagementIntegrationTests
{
    private static async Task<string?> ReadProblemCodeAsync(HttpResponseMessage response)
    {
        var doc = await response.Content.ReadFromJsonAsync<JsonElement>();
        return doc.TryGetProperty("code", out var code) ? code.GetString() : null;
    }

    [PostgresFact]
    public async Task CacheManagement_Permissions_Preview_TargetedEviction_Warmup_EvictAll_AndAudit()
    {
        await using var app = new PostgresApp();
        using var anon = app.CreateClient();
        using var employeeA = await app.LoginAsync("emp.a");
        using var employeeB = await app.LoginAsync("emp.b");
        using var sysadmin = await app.LoginAsync("sysadmin");
        await using var db = app.CreateDb();

        // 1. Authorization gates: anon -> 401, non-admin -> 403, sysadmin -> 200
        Assert.Equal(HttpStatusCode.Unauthorized, (await anon.GetAsync("/api/v1/cache/overview")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await employeeA.GetAsync("/api/v1/cache/overview")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await employeeA.PostAsync("/api/v1/cache/evict-all", null)).StatusCode);

        var overview = await sysadmin.GetFromJsonAsync<CacheOverviewDto>("/api/v1/cache/overview");
        Assert.NotNull(overview);
        Assert.Equal("InMemory", overview.Backend.Provider);
        Assert.Equal(9, overview.Regions.Count);

        // 2. Preview: sensitive regions blocked (400), public region returns sanitized summary (200)
        var usersPreview = await sysadmin.GetAsync("/api/v1/cache/regions/auth.users/preview");
        Assert.Equal(HttpStatusCode.BadRequest, usersPreview.StatusCode);
        Assert.Equal("CACHE_PREVIEW_NOT_SUPPORTED", await ReadProblemCodeAsync(usersPreview));

        var dictPreview = await sysadmin.GetFromJsonAsync<CacheRegionPreviewDto>("/api/v1/cache/regions/system.dictionaries/preview");
        Assert.NotNull(dictPreview);
        Assert.Equal("system.dictionaries", dictPreview.RegionKey);

        // 3. Targeted user eviction invalidates emp.a's cached /auth/me while leaving emp.b warm
        var meA = await employeeA.GetFromJsonAsync<CurrentUserDto>("/api/v1/auth/me");
        var meB = await employeeB.GetFromJsonAsync<CurrentUserDto>("/api/v1/auth/me");
        Assert.NotNull(meA);
        Assert.NotNull(meB);

        // Ensure second read is warm
        var warmCommands = app.CommandCount;
        Assert.Equal(meA.Id, (await employeeA.GetFromJsonAsync<CurrentUserDto>("/api/v1/auth/me"))!.Id);
        Assert.Equal(meB.Id, (await employeeB.GetFromJsonAsync<CurrentUserDto>("/api/v1/auth/me"))!.Id);
        Assert.Equal(warmCommands, app.CommandCount);

        var evictTargetRes = await sysadmin.PostAsJsonAsync(
            "/api/v1/cache/regions/auth.users/evict-target",
            new EvictCacheTargetRequest(meA.Id.ToString()));
        Assert.Equal(HttpStatusCode.OK, evictTargetRes.StatusCode);

        var afterTargetCommands = app.CommandCount;
        Assert.Equal(meB.Id, (await employeeB.GetFromJsonAsync<CurrentUserDto>("/api/v1/auth/me"))!.Id);
        Assert.Equal(afterTargetCommands, app.CommandCount); // Peer user remains warm

        Assert.Equal(meA.Id, (await employeeA.GetFromJsonAsync<CurrentUserDto>("/api/v1/auth/me"))!.Id);
        Assert.True(app.CommandCount > afterTargetCommands); // Target user reloaded from PostgreSQL

        // 4. Warmup-all and Evict-all persist audit events and advance AuthGeneration
        var overviewBeforeEvictAll = await sysadmin.GetFromJsonAsync<CacheOverviewDto>("/api/v1/cache/overview");
        var genBefore = overviewBeforeEvictAll!.Backend.AuthGeneration ?? 0;

        var warmupAllRes = await sysadmin.PostAsync("/api/v1/cache/warmup-all", null);
        Assert.Equal(HttpStatusCode.OK, warmupAllRes.StatusCode);

        var evictAllRes = await sysadmin.PostAsync("/api/v1/cache/evict-all", null);
        Assert.Equal(HttpStatusCode.OK, evictAllRes.StatusCode);

        var overviewAfterEvictAll = await sysadmin.GetFromJsonAsync<CacheOverviewDto>("/api/v1/cache/overview");
        Assert.True((overviewAfterEvictAll!.Backend.AuthGeneration ?? 0) > genBefore);

        await PostgresApp.WaitUntilAsync(async () =>
        {
            var recorded = await db.AuditEvents
                .AsNoTracking()
                .Where(a => a.Action.StartsWith("cache.") && a.Outcome == "Success")
                .Select(a => a.Action)
                .ToListAsync();
            return recorded.Contains("cache.evicttarget")
                && recorded.Contains("cache.warmupall")
                && recorded.Contains("cache.evictall");
        });
        var actions = await db.AuditEvents
            .AsNoTracking()
            .Where(a => a.Action.StartsWith("cache.") && a.Outcome == "Success")
            .Select(a => a.Action)
            .ToListAsync();
        Assert.Contains("cache.evicttarget", actions);
        Assert.Contains("cache.warmupall", actions);
        Assert.Contains("cache.evictall", actions);
    }
}
