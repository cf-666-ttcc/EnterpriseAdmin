using EnterpriseAdmin.Api.Modules.Agents;
using EnterpriseAdmin.Api.Modules.Announcements;
using EnterpriseAdmin.Api.Modules.Files;
using EnterpriseAdmin.Api.Modules.Jobs;
using EnterpriseAdmin.Api.Modules.Logging;
using EnterpriseAdmin.Api.Modules.Monitoring;
using EnterpriseAdmin.Api.Modules.Organization;
using EnterpriseAdmin.Api.Modules.Permissions;
using EnterpriseAdmin.Api.Modules.Profile;
using EnterpriseAdmin.Api.Modules.System;
using EnterpriseAdmin.Api.Modules.Transfers;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace EnterpriseAdmin.Api.Modules;

/// <summary>Static composition registry. Kept separate from business-only module manifests.</summary>
public static class ModuleRegistrationCatalog
{
    private sealed record ModuleRegistration(
        Action<IServiceCollection> RegisterServices,
        Action<ModelBuilder> ConfigureModel);

    private static readonly IReadOnlyDictionary<string, ModuleRegistration> Registrations =
        new Dictionary<string, ModuleRegistration>(StringComparer.Ordinal)
        {
            ["core"] = new(static _ => { }, static _ => { }),
            ["agents"] = new(AgentsModule.RegisterServices, AgentsModule.ConfigureModel),
            ["announcements"] = new(AnnouncementsModule.RegisterServices, AnnouncementsModule.ConfigureModel),
            ["logging"] = new(LoggingModule.RegisterServices, LoggingModule.ConfigureModel),
            ["files"] = new(FilesModule.RegisterServices, static _ => { }),
            ["jobs"] = new(JobsModule.RegisterServices, JobsModule.ConfigureModel),
            ["monitoring"] = new(MonitoringModule.RegisterServices, MonitoringModule.ConfigureModel),
            ["organization"] = new(OrganizationModule.RegisterServices, OrganizationModule.ConfigureModel),
            ["permissions"] = new(PermissionsModule.RegisterServices, PermissionsModule.ConfigureModel),
            ["profile"] = new(ProfileModule.RegisterServices, ProfileModule.ConfigureModel),
            ["system"] = new(SystemModule.RegisterServices, SystemModule.ConfigureModel),
            ["transfers"] = new(TransfersModule.RegisterServices, TransfersModule.ConfigureModel),
#if INCLUDE_EXAMPLE_MODULES
            ["assets"] = new(Assets.AssetsModule.RegisterServices, Assets.AssetsModule.ConfigureModel),
            ["expenses"] = new(Expenses.ExpensesModule.RegisterServices, Expenses.ExpensesModule.ConfigureModel),
#endif
        };

    public static IReadOnlyCollection<string> RegisteredModuleKeys { get; } =
        Array.AsReadOnly(Registrations.Keys.ToArray());

    public static void RegisterServices(string moduleKey, IServiceCollection services) =>
        GetRegistration(moduleKey).RegisterServices(services);

    public static void ConfigureModel(string moduleKey, ModelBuilder model) =>
        GetRegistration(moduleKey).ConfigureModel(model);

    private static ModuleRegistration GetRegistration(string moduleKey) =>
        Registrations.TryGetValue(moduleKey, out var registration)
            ? registration
            : throw new InvalidOperationException($"No module registration exists for '{moduleKey}'.");
}
