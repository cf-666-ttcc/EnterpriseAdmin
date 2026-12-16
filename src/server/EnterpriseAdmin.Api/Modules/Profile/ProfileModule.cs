using EnterpriseAdmin.Api.Modules.Permissions.Entities;
using EnterpriseAdmin.Api.Modules.Profile.Persistence;
using EnterpriseAdmin.Api.Modules.Profile.Services;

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
        RegisterServices: services => services.AddScoped<ProfileService>(),
        ConfigureModel: model => model.ApplyConfiguration(new UserPreferenceConfiguration()),
        AuditMetadataKeys: ["avatarFileId", "previousAvatarFileId"],
        IsRequired: true,
        Dependencies: ["core", "system", "audit"]);
}
