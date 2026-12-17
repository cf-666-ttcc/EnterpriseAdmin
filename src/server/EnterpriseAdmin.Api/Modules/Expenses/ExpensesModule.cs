using EnterpriseAdmin.Api.Modules.Expenses.Contracts;
using EnterpriseAdmin.Api.Modules.Jobs.Contracts;
using EnterpriseAdmin.Api.Modules.Expenses.Jobs;
using EnterpriseAdmin.Api.Modules.Expenses.Persistence;
using EnterpriseAdmin.Api.Modules.Expenses.Services;
using EnterpriseAdmin.Api.Modules.Jobs.Services;
using EnterpriseAdmin.Api.Modules.Permissions.Entities;
using Microsoft.EntityFrameworkCore;

namespace EnterpriseAdmin.Api.Modules.Expenses;

public static class ExpensesModule
{
    public const string Read = "expenses.read";
    public const string Create = "expenses.create";
    public const string Approve = "expenses.approve";
    public const string Export = "expenses.export";

    public static readonly ModuleManifest Manifest = new(
        Key: "expenses",
        DisplayName: "费用管理（回归样例）",
        Permissions:
        [
            new(Read, "expenses", "read", "查看费用申请", true),
            new(Create, "expenses", "create", "创建和提交费用申请", true),
            new(Approve, "expenses", "approve", "审批费用申请", true),
            new(Export, "expenses", "export", "导出费用申请", true),
        ],
        Menus:
        [
            new("dir.expenses", MenuType.Directory, "费用管理", null, null, null, "AccountBookOutlined", null, 20),
            new("menu.expenses", MenuType.Menu, "费用申请", "dir.expenses", "/expenses", "ExpenseListPage", "FileTextOutlined", Read, 10),
            new("menu.expenses.detail", MenuType.Menu, "申请详情", "menu.expenses", "/expenses/:id", "ExpenseDetailPage", null, Read, 1, IsVisible: false),
            new("btn.expenses.create", MenuType.Button, "新建费用", "menu.expenses", null, null, null, Create, 10),
            new("btn.expenses.edit", MenuType.Button, "编辑草稿", "menu.expenses", null, null, null, Create, 20),
            new("btn.expenses.submit", MenuType.Button, "提交审批", "menu.expenses", null, null, null, Create, 30),
            new("btn.expenses.withdraw", MenuType.Button, "撤回申请", "menu.expenses", null, null, null, Create, 40),
            new("btn.expenses.delete", MenuType.Button, "删除草稿", "menu.expenses", null, null, null, Create, 45),
            new("btn.expenses.copy", MenuType.Button, "复制为草稿", "menu.expenses", null, null, null, Create, 50),
            new("btn.expenses.export", MenuType.Button, "导出 CSV", "menu.expenses", null, null, null, Export, 60),
            new("menu.expenses.pending", MenuType.Menu, "待我审批", "dir.expenses", "/expenses/pending", "PendingApprovalPage", "AuditOutlined", Approve, 20),
            new("btn.expenses.approve", MenuType.Button, "审批通过", "menu.expenses.pending", null, null, null, Approve, 10),
            new("btn.expenses.reject", MenuType.Button, "审批驳回", "menu.expenses.pending", null, null, null, Approve, 20),
        ],
        RegisterServices: services =>
        {
            services.AddKeyedScoped<IOutboxHandler, ExpenseSubmittedHandler>(ExpenseSubmitted.EventType);
            services.AddScoped<IExpenseService, ExpenseService>();
            services.AddScoped<ExpenseQueries>();
            services.AddScoped<DashboardQuery>();
            services.AddSingleton(new HeavyJobType(ExpenseExportHandler.JobType));
            services.AddSingleton(new HeavyJobType(ExpenseImportHandler.JobType));
            services.AddJobHandler<ExpenseExportHandler>(ExpenseExportHandler.JobType);
            services.AddJobHandler<ExpenseImportHandler>(ExpenseImportHandler.JobType);
        },
        ConfigureModel: model =>
        {
            model.ApplyConfiguration(new ExpenseRequestConfiguration());
            model.ApplyConfiguration(new ExpenseActionConfiguration());
        },
        BuiltInRoleMenus: new Dictionary<string, string[]>(StringComparer.Ordinal)
        {
            ["EMPLOYEE"] = ["dir.expenses", "menu.expenses", "menu.expenses.detail", "btn.expenses.create", "btn.expenses.edit", "btn.expenses.submit", "btn.expenses.withdraw", "btn.expenses.delete", "btn.expenses.copy"],
            ["DEPTMANAGER"] = ["dir.expenses", "menu.expenses", "menu.expenses.detail", "btn.expenses.create", "btn.expenses.edit", "btn.expenses.submit", "btn.expenses.withdraw", "btn.expenses.delete", "btn.expenses.copy", "menu.expenses.pending", "btn.expenses.approve", "btn.expenses.reject"],
            ["FINANCE"] = ["dir.expenses", "menu.expenses", "menu.expenses.detail", "btn.expenses.export"]
        },
        AuditMetadataKeys: ["amount", "currency", "fromStatus", "toStatus"],
        IsRequired: false,
        Dependencies: ["core", "organization", "permissions", "jobs", "system", "audit"],
        JobTypes: [ExpenseExportHandler.JobType, ExpenseImportHandler.JobType]);
}
