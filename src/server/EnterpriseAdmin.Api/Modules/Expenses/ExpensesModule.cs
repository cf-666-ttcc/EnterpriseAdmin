using EnterpriseAdmin.Agents.Contracts;
using EnterpriseAdmin.Api.Common.IntegrationEvents;
using EnterpriseAdmin.Api.Modules.Expenses.Agents;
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

BuiltInRoleMenus: new Dictionary<string, string[]>(StringComparer.Ordinal)
        {
            ["EMPLOYEE"] = ["dir.expenses", "menu.expenses", "menu.expenses.detail", "btn.expenses.create", "btn.expenses.edit", "btn.expenses.submit", "btn.expenses.withdraw", "btn.expenses.delete", "btn.expenses.copy"],
            ["DEPTMANAGER"] = ["dir.expenses", "menu.expenses", "menu.expenses.detail", "btn.expenses.create", "btn.expenses.edit", "btn.expenses.submit", "btn.expenses.withdraw", "btn.expenses.delete", "btn.expenses.copy", "menu.expenses.pending", "btn.expenses.approve", "btn.expenses.reject"],
            ["FINANCE"] = ["dir.expenses", "menu.expenses", "menu.expenses.detail", "btn.expenses.export"]
        },
        AuditMetadataKeys: ["amount", "currency", "fromStatus", "toStatus"],
        IsRequired: false,
        Dependencies: ["core", "organization", "permissions", "jobs", "system"],
        JobTypes: [ExpenseExportJob.JobType, ExpenseImportJob.JobType],
        Agent: new ModuleAgentSpec(
            Tools: ExpensesAgentToolProvider.DeclaredSpecs,
            BuiltInAgentSlugs: [ExpensesAgentToolProvider.AssistantAgentSlug],
            QuickActions:
            [
                new(
                    Code: "expenses.ai_review_pending",
                    TitleKey: "agents.quickActionExpensesReview",
                    TargetRoutePattern: "/expenses/pending",
                    DefaultAgentSlug: ExpensesAgentToolProvider.AssistantAgentSlug,
                    PromptTemplate: "请列出当前待我审批的费用申请单，按金额与事由清晰度标注需要重点复核的风险项。",
                    RequiredPermission: Approve,
                    AutoSend: true),
                new(
                    Code: "expenses.ai_summarize_list",
                    TitleKey: "agents.quickActionExpensesSummary",
                    TargetRoutePattern: "/expenses",
                    DefaultAgentSlug: ExpensesAgentToolProvider.AssistantAgentSlug,
                    PromptTemplate: "请汇总我权限范围内近期费用申请的状态分布与金额概况。",
                    RequiredPermission: Read,
                    AutoSend: true),
            ],
            DefaultAgentSlug: ExpensesAgentToolProvider.AssistantAgentSlug,
            AllowWriteToolsByDefault: false,
            DefaultPromptGuidance:
                "费用报销业务规范：复核费用单时需重点核对金额、币种、申请人所属部门、事由完整性与历史审批轨迹；" +
                "对高额申请或事由模糊项必须显式提示人工复核要点；申请人本人不得审批自己的报销单。"));
    public static void RegisterServices(IServiceCollection services)
    {
        services.AddIntegrationEventHandler<ExpenseSubmittedHandler>();
        services.AddScoped<IExpenseService, ExpenseService>();
        services.AddScoped<ExpenseQueries>();
        services.AddScoped<DashboardQuery>();
        services.AddScoped<ExpenseExportJob>();
        services.AddScoped<ExpenseImportJob>();
        services.AddJobResultAccess<ExpenseExportJob>(ExpenseExportJob.JobType);
        services.AddScoped<ExpensesAgentTools>();
        services.AddAgentToolCatalogProvider<ExpensesAgentToolProvider>();
        services.AddAgentContextEnricher<ExpensesAgentContextEnricher>();
        services.AddEnterpriseAgent(
            new AgentDefinition(
                Name: ExpensesAgentToolProvider.AssistantAgentSlug,
                DisplayName: "费用合规与审批助手",
                Description: "基于当前用户部门数据范围查询费用申请、核查报销合规风险并辅助审批决策。",
                SystemInstructions:
                    "你是 EnterpriseAdmin 费用管理模块的专属智能助手（expense-assistant）。" +
                    "请严格依据工具返回的真实报销单与审批时间线进行分析，严禁凭空编造金额、申请人或审批记录。" +
                    "执行任何审批写操作前必须先核对最新详情与 RowVersion，且不得尝试审批申请人本人的单据。",
                SkillSubdirectory: null,
                SuggestedPrompts:
                [
                    "汇总当前我可见范围内的待审批费用申请，按金额从高到低给出核查重点。",
                    "检查近期费用申请的事由完整性与异常大额支出趋势。"
                ],
                Icon: "FileTextOutlined",
                Category: "expenses",
                RequiredPermission: Read,
                DefaultAllowedTools: ["list_expenses", "get_expense_detail", "approve_expense"]),
            new AgentCapabilities(
                AllowMcpTools: false,
                AllowHistoricalKnowledgeRag: false,
                AllowDatabaseSkills: true,
                AllowTodoTracking: true,
                AllowContextCompaction: true),
            ownerModuleKey: ExpensesAgentToolProvider.ModuleKey);
    }

    public static void ConfigureModel(ModelBuilder model)
    {
        model.ApplyConfiguration(new ExpenseRequestConfiguration());
        model.ApplyConfiguration(new ExpenseActionConfiguration());
    }
}
