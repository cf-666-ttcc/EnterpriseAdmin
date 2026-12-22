using EnterpriseAdmin.Api.Modules.Profile.Persistence;
using EnterpriseAdmin.Api.Modules.Profile.Services;
using Microsoft.EntityFrameworkCore;

namespace EnterpriseAdmin.Api.Modules.Profile;

public static class ProfileModule
{
    public static readonly ModuleManifest Manifest = new(
        Key: "profile",
        DisplayName: "个人中心",
        Permissions: [],
        Menus:
        [
            new("menu.profile", MenuType.Menu, "个人中心", null, "/profile", "ProfilePage", "UserOutlined", null, 38, IsVisible: false, IsPublic: true),
        ],

AuditMetadataKeys: ["avatarFileId", "previousAvatarFileId"],
        IsRequired: true,
        Dependencies: ["core", "system", "logging", "organization", "jobs"]);
    public static void RegisterServices(IServiceCollection services) => services.AddScoped<ProfileService>();

    public static void ConfigureModel(ModelBuilder model) => model.ApplyConfiguration(new UserPreferenceConfiguration());
}
