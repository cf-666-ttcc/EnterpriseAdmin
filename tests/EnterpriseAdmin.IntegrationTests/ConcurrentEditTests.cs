using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using EnterpriseAdmin.Api.Modules.Jobs.Configuration;
using EnterpriseAdmin.Api.Modules.Organization.Dtos;
using EnterpriseAdmin.Api.Modules.System.Controllers;
using EnterpriseAdmin.Api.Modules.System.Dtos;
using Microsoft.EntityFrameworkCore;

namespace EnterpriseAdmin.IntegrationTests;

public sealed class ConcurrentEditTests(PostgresApp app) : IClassFixture<PostgresApp>
{
    [PostgresFact]
    public async Task Department_RequiresCurrentVersionAndPreservesNewerName()
    {
        using var client = await app.LoginAsync("sysadmin");
        var root = Assert.Single((await client.GetFromJsonAsync<DepartmentNodeDto[]>("/api/v1/departments/tree"))!);
        var url = $"/api/v1/departments/{root.Id}";
        var saved = await client.PatchAsJsonAsync(url, new { name = "New name", root.RowVersion });
        saved.EnsureSuccessStatusCode();
        var updated = (await saved.Content.ReadFromJsonAsync<DepartmentNodeDto>())!;
        Assert.NotEqual(root.RowVersion, updated.RowVersion);

        var stale = await client.PatchAsJsonAsync(url, new { name = "Stale", root.RowVersion });
        await AssertErrorAsync(stale, HttpStatusCode.Conflict, "DEPARTMENT_VERSION_CONFLICT");
        var missing = await client.PatchAsJsonAsync(url, new { name = "Missing" });
        await AssertErrorAsync(missing, HttpStatusCode.BadRequest, "VALIDATION_ERROR");
        await using var db = app.CreateDb();
        var department = await db.Departments.SingleAsync(d => d.Id == root.Id);
        Assert.Equal("New name", department.Name);
        Assert.Equal(updated.RowVersion, department.RowVersion.ToString());
    }

    [PostgresFact]
    public async Task DictionaryItem_RequiresCurrentVersionAndPreservesNewerLabel()
    {
        using var client = await app.LoginAsync("sysadmin");
        var dictCode = $"test_dict_{Guid.NewGuid():N}"[..24];
        var createType = await client.PostAsJsonAsync("/api/v1/dictionaries", new
        {
            code = dictCode,
            name = "并发测试字典",
            description = "用于并发编辑验证"
        });
        createType.EnsureSuccessStatusCode();
        var createItem = await client.PostAsJsonAsync($"/api/v1/dictionaries/{dictCode}/items", new
        {
            value = "item_a",
            label = "初始标签",
            sortOrder = 1,
            isActive = true
        });
        createItem.EnsureSuccessStatusCode();
        var item = (await createItem.Content.ReadFromJsonAsync<DictionaryItemDto>())!;
        var url = $"/api/v1/dictionaries/{dictCode}/items/{item.Id}";
        var saved = await client.PatchAsJsonAsync(url, new { label = "New label", item.RowVersion });
        saved.EnsureSuccessStatusCode();
        var updated = (await saved.Content.ReadFromJsonAsync<DictionaryItemDto>())!;
        Assert.NotEqual(item.RowVersion, updated.RowVersion);

        var stale = await client.PatchAsJsonAsync(url, new { label = "Stale", item.RowVersion });
        await AssertErrorAsync(stale, HttpStatusCode.Conflict, "DICTIONARY_ITEM_VERSION_CONFLICT");
        var missing = await client.PatchAsJsonAsync(url, new { label = "Missing" });
        await AssertErrorAsync(missing, HttpStatusCode.BadRequest, "VALIDATION_ERROR");
        await using var db = app.CreateDb();
        var persisted = await db.DictionaryItems.SingleAsync(i => i.Id == item.Id);
        Assert.Equal("New label", persisted.Label);
        Assert.Equal(updated.RowVersion, persisted.RowVersion.ToString());
    }

    [PostgresFact]
    public async Task Settings_CheckEveryExistingKeyAtomicallyAndAllowFirstWriteOfDefault()
    {
        using var client = await app.LoginAsync("sysadmin");
        const string url = "/api/v1/settings";
        const string days = ExportsOptions.RetentionKey;
        var original = (await client.GetFromJsonAsync<SystemSettingDto[]>(url))!;
        var site = original.Single(s => s.Key == "SiteName");
        Assert.NotNull(site.RowVersion);
        Assert.Null(original.Single(s => s.Key == days).RowVersion);
        var values = new Dictionary<string, string> { [site.Key] = "New site", [days] = "5" };
        var versions = new Dictionary<string, string?> { [site.Key] = site.RowVersion, [days] = null };
        var saved = await client.PatchAsJsonAsync(url, new UpdateSettingsRequest(values, versions));
        saved.EnsureSuccessStatusCode();
        var current = (await saved.Content.ReadFromJsonAsync<SystemSettingDto[]>())!.ToDictionary(s => s.Key);
        Assert.NotEqual(site.RowVersion, current[site.Key].RowVersion);
        Assert.NotNull(current[days].RowVersion);

        values[site.Key] = "Stale";
        values[days] = "6";
        var stale = await client.PatchAsJsonAsync(url, new UpdateSettingsRequest(values, versions));
        await AssertErrorAsync(stale, HttpStatusCode.Conflict, "SETTING_VERSION_CONFLICT");
        versions[site.Key] = current[site.Key].RowVersion;
        var outdatedDefault = await client.PatchAsJsonAsync(url, new UpdateSettingsRequest(values, versions));
        await AssertErrorAsync(outdatedDefault, HttpStatusCode.Conflict, "SETTING_VERSION_CONFLICT");
        versions.Remove(days);
        var partial = await client.PatchAsJsonAsync(url, new UpdateSettingsRequest(values, versions));
        await AssertErrorAsync(partial, HttpStatusCode.BadRequest, "VALIDATION_ERROR");
        var missing = await client.PatchAsJsonAsync(url, new { settings = values });
        await AssertErrorAsync(missing, HttpStatusCode.BadRequest, "VALIDATION_ERROR");

        await using var db = app.CreateDb();
        var persisted = await db.SystemSettings.ToDictionaryAsync(s => s.Key);
        Assert.Equal("New site", persisted[site.Key].Value);
        Assert.Equal("5", persisted[days].Value);
        Assert.Equal(current[site.Key].RowVersion, persisted[site.Key].RowVersion.ToString());
        await PostgresApp.WaitUntilAsync(() =>
            db.AuditEvents.AnyAsync(a => a.Action == "settings.update" && a.Outcome == "Success"));
        Assert.Single(await db.AuditEvents.Where(a => a.Action == "settings.update" && a.Outcome == "Success").ToListAsync());
    }

    private static async Task AssertErrorAsync(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        Assert.Equal(status, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(code, problem.GetProperty("code").GetString());
    }
}
