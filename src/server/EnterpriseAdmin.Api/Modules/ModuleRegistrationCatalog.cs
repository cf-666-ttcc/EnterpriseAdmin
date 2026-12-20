using EnterpriseAdmin.Api.Modules.Announcements;
using EnterpriseAdmin.Api.Modules.Audit;
using EnterpriseAdmin.Api.Modules.Files;
using EnterpriseAdmin.Api.Modules.Jobs;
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
    public static void RegisterServices(string moduleKey, IServiceCollection services)
    {
        switch (moduleKey)
        {
            case "core": return;
            case "announcements": AnnouncementsModule.RegisterServices(services); break;
            case "audit": AuditModule.RegisterServices(services); break;
            case "files": FilesModule.RegisterServices(services); break;
            case "jobs": JobsModule.RegisterServices(services); break;
            case "monitoring": MonitoringModule.RegisterServices(services); break;
            case "organization": OrganizationModule.RegisterServices(services); break;
            case "permissions": PermissionsModule.RegisterServices(services); break;
            case "profile": ProfileModule.RegisterServices(services); break;
            case "system": SystemModule.RegisterServices(services); break;
            case "transfers": TransfersModule.RegisterServices(services); break;
#if INCLUDE_EXAMPLE_MODULES
            case "assets": Assets.AssetsModule.RegisterServices(services); break;
            case "expenses": Expenses.ExpensesModule.RegisterServices(services); break;
#endif
            default: throw new InvalidOperationException($"No service registration exists for module '{moduleKey}'.");
        }
    }

    public static void ConfigureModel(string moduleKey, ModelBuilder model)
    {
        switch (moduleKey)
        {
            case "core":
                break;
            case "announcements": AnnouncementsModule.ConfigureModel(model); break;
            case "audit": AuditModule.ConfigureModel(model); break;
            case "jobs": JobsModule.ConfigureModel(model); break;
            case "monitoring": MonitoringModule.ConfigureModel(model); break;
            case "organization": OrganizationModule.ConfigureModel(model); break;
            case "permissions": PermissionsModule.ConfigureModel(model); break;
            case "profile": ProfileModule.ConfigureModel(model); break;
            case "system": SystemModule.ConfigureModel(model); break;
#if INCLUDE_EXAMPLE_MODULES
            case "assets": Assets.AssetsModule.ConfigureModel(model); break;
            case "expenses": Expenses.ExpensesModule.ConfigureModel(model); break;
#endif
            case "files":
                break;
            case "transfers":
                TransfersModule.ConfigureModel(model);
                break;
            default: throw new InvalidOperationException($"No model registration exists for module '{moduleKey}'.");
        }
    }
}
