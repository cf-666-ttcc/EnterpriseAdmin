using System.ComponentModel;
using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using EnterpriseAdmin.Agents.Contracts;
using EnterpriseAdmin.Agents.Factory;
using EnterpriseAdmin.Agents.Security;
using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Modules.Expenses.Dtos;
using EnterpriseAdmin.Api.Modules.Expenses.Services;
using EnterpriseAdmin.Api.Modules.Permissions.Services;
using Microsoft.Extensions.AI;

namespace EnterpriseAdmin.Api.Modules.Expenses.Agents;

public sealed class ExpensesAgentTools(
    IAuthorizationScopeService authScope,
    ExpenseQueries queries,
    IExpenseService expenseService)
{
    private static readonly JsonSerializerOptions CompactJson = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public async Task<string> ListExpensesAsync(
        IAgentUserContext user,
        string? status,
        bool? pendingApproval,
        string? keyword,
        int limit,
        CancellationToken ct)
    {
        var requiredPerm = pendingApproval == true ? ExpensesModule.Approve : ExpensesModule.Read;
        if (!await HasLivePermissionAsync(user.UserId, requiredPerm, ct))
        {
            return $"Access denied: missing required permission '{requiredPerm}'.";
        }

        try
        {
            var paged = await queries.ListAsync(
                new ExpenseListCommand(
                    user.UserId,
                    new ExpenseListQuery(
                        Page: 1,
                        PageSize: Math.Clamp(limit <= 0 ? 10 : limit, 1, 20),
                        Status: status,
                        Keyword: keyword,
                        PendingApproval: pendingApproval)),
                ct);
            return JsonSerializer.Serialize(new
            {
                paged.Total,
                ReturnedCount = paged.Items.Count,
                paged.Items
            }, CompactJson);
        }
        catch (ApiException ex)
        {
            return $"Tool error ({ex.Code}): {ex.Title}";
        }
    }

    public async Task<string> GetExpenseDetailAsync(
        IAgentUserContext user,
        string expenseId,
        CancellationToken ct)
    {
        if (!await HasLivePermissionAsync(user.UserId, ExpensesModule.Read, ct))
        {
            return $"Access denied: missing required permission '{ExpensesModule.Read}'.";
        }

        if (!Guid.TryParse(expenseId?.Trim(), out var parsedId))
        {
            return "Invalid argument: expenseId must be a valid GUID.";
        }

        try
        {
            var detail = await queries.GetByIdAsync(new ExpenseLookupQuery(user.UserId, parsedId), ct);
            var timeline = await queries.GetTimelineAsync(new ExpenseLookupQuery(user.UserId, parsedId), ct);
            return JsonSerializer.Serialize(new { Detail = detail, Timeline = timeline }, CompactJson);
        }
        catch (ApiException ex)
        {
            return $"Tool error ({ex.Code}): {ex.Title}";
        }
    }

    public async Task<string> ApproveExpenseAsync(
        IAgentUserContext user,
        string expenseId,
        string rowVersion,
        string? reason,
        CancellationToken ct)
    {
        if (!await HasLivePermissionAsync(user.UserId, ExpensesModule.Approve, ct))
        {
            return $"Access denied: missing required permission '{ExpensesModule.Approve}'.";
        }

        if (!Guid.TryParse(expenseId?.Trim(), out var parsedId))
        {
            return "Invalid argument: expenseId must be a valid GUID.";
        }

        if (string.IsNullOrWhiteSpace(rowVersion))
        {
            return "Invalid argument: rowVersion is required. Call get_expense_detail first to obtain the latest rowVersion.";
        }

        try
        {
            var updated = await expenseService.ApproveAsync(
                new ExpenseActionCommand(
                    user.UserId,
                    parsedId,
                    new ExpenseActionRequest(rowVersion.Trim(), reason),
                    user.TraceId),
                ct);
            return JsonSerializer.Serialize(updated, CompactJson);
        }
        catch (ApiException ex)
        {
            return $"Tool error ({ex.Code}): {ex.Title}";
        }
    }

    private async Task<bool> HasLivePermissionAsync(Guid userId, string permissionCode, CancellationToken ct)
    {
        var live = await authScope.GetCurrentUserContextAsync(userId, ct);
        return live.PermissionCodes.Contains(permissionCode, StringComparer.Ordinal);
    }
}

public sealed class ExpensesAgentToolProvider(ExpensesAgentTools tools) : IAgentToolCatalogProvider
{
    public const string ModuleKey = "expenses";
    public const string AssistantAgentSlug = "expense-assistant";

    internal static readonly IReadOnlyList<ModuleAgentToolSpec> DeclaredSpecs =
    [
        new("list_expenses", "expenses", ExpensesModule.Read, false, "按当前用户数据范围检索费用申请单（支持状态、待审批与关键字过滤，最多 20 条）。"),
        new("get_expense_detail", "expenses", ExpensesModule.Read, false, "按申请单 ID 查询费用详情、金额、事由与完整审批时间线。"),
        new("approve_expense", "expenses", ExpensesModule.Approve, true, "审批通过一条待审批的费用申请单（写操作，默认需在模块管理开启写工具且受 HITL 审批保护）。")
    ];

    private static readonly IReadOnlyList<AgentToolCatalogItem> CatalogItems = DeclaredSpecs
        .Select(s => new AgentToolCatalogItem(s.Name, s.Description ?? s.Name, s.RequiredPermission, s.IsWriteOperation, s.Category, ModuleKey))
        .ToList();

    public string OwnerModuleKey => ModuleKey;

    public IReadOnlyList<AgentToolCatalogItem> DescribeTools() => CatalogItems;

    public IReadOnlyList<AgentToolDescriptor> CreateTools(
        IAgentUserContext userContext,
        IReadOnlySet<string>? allowedToolNames,
        bool requireApprovalForWriteTools)
    {
        bool IsAllowed(string name) => allowedToolNames is null || allowedToolNames.Contains(name);
        var list = new List<AgentToolDescriptor>();

        if ((userContext.HasPermission(ExpensesModule.Read) || userContext.HasPermission(ExpensesModule.Approve))
            && IsAllowed("list_expenses"))
        {
            list.Add(new AgentToolDescriptor(
                AIFunctionFactory.Create(
                    (
                        [Description("Optional status filter: Draft, PendingApproval, Approved, Rejected, Withdrawn.")] string? status = null,
                        [Description("Set true to list items awaiting the caller's approval.")] bool? pendingApproval = null,
                        [Description("Optional keyword matching reason or applicant display name.")] string? keyword = null,
                        [Description("Max rows to return (1-20, default 10).")] int limit = 10,
                        CancellationToken ct = default) =>
                        tools.ListExpensesAsync(userContext, status, pendingApproval, keyword, limit, ct),
                    name: "list_expenses",
                    description: "Lists expense requests within the caller's real-time data scope."),
                new AgentToolMetadata("list_expenses", DeclaredSpecs[0].Description!, ExpensesModule.Read, false, "expenses")));
        }

        if (userContext.HasPermission(ExpensesModule.Read) && IsAllowed("get_expense_detail"))
        {
            list.Add(new AgentToolDescriptor(
                AIFunctionFactory.Create(
                    ([Description("The GUID of the expense request.")] string expenseId, CancellationToken ct) =>
                        tools.GetExpenseDetailAsync(userContext, expenseId, ct),
                    name: "get_expense_detail",
                    description: "Gets expense request details and approval timeline within caller's scope."),
                new AgentToolMetadata("get_expense_detail", DeclaredSpecs[1].Description!, ExpensesModule.Read, false, "expenses")));
        }

        if (userContext.HasPermission(ExpensesModule.Approve) && IsAllowed("approve_expense"))
        {
            var approveFn = AIFunctionFactory.Create(
                (
                    [Description("The GUID of the pending expense request.")] string expenseId,
                    [Description("Latest concurrency RowVersion from get_expense_detail.")] string rowVersion,
                    [Description("Optional approval note.")] string? reason = null,
                    CancellationToken ct = default) =>
                    tools.ApproveExpenseAsync(userContext, expenseId, rowVersion, reason, ct),
                name: "approve_expense",
                description: "Approves a pending expense request. Requires expenses.approve and latest rowVersion.");

            list.Add(new AgentToolDescriptor(
                EnterpriseAgentFactory.WrapWriteTool(approveFn, requireApprovalForWriteTools),
                new AgentToolMetadata("approve_expense", DeclaredSpecs[2].Description!, ExpensesModule.Approve, requireApprovalForWriteTools, "expenses")));
        }

        return list;
    }
}

public sealed class ExpensesAgentContextEnricher(
    IAuthorizationScopeService authScope,
    ExpenseQueries queries) : IAgentContextEnricher
{
    public string ModuleKey => ExpensesAgentToolProvider.ModuleKey;

    public bool CanHandle(string? entityType) =>
        string.Equals(entityType, "ExpenseRequest", StringComparison.OrdinalIgnoreCase);

    public async Task<AgentContextSnippet?> EnrichAsync(
        AgentPageContext pageContext,
        IAgentUserContext userContext,
        CancellationToken ct)
    {
        if (!Guid.TryParse(pageContext.EntityId?.Trim(), out var expenseId))
        {
            return null;
        }

        var live = await authScope.GetCurrentUserContextAsync(userContext.UserId, ct);
        if (!live.PermissionCodes.Contains(ExpensesModule.Read, StringComparer.Ordinal))
        {
            return null;
        }

        ExpenseRequestDto detail;
        try
        {
            detail = await queries.GetByIdAsync(new ExpenseLookupQuery(userContext.UserId, expenseId), ct);
        }
        catch (ApiException)
        {
            return null;
        }

        var sb = new StringBuilder();
        sb.AppendLine(CultureInfo.InvariantCulture, $"- ExpenseId: {detail.Id:D}");
        sb.AppendLine(CultureInfo.InvariantCulture, $"- Applicant / Department: {detail.ApplicantName} / {detail.DepartmentNameSnapshot}");
        sb.AppendLine(CultureInfo.InvariantCulture, $"- Amount: {detail.Amount} {detail.Currency}");
        sb.AppendLine(CultureInfo.InvariantCulture, $"- Status: {detail.Status}");
        sb.AppendLine(CultureInfo.InvariantCulture, $"- Reason: {detail.Reason}");
        sb.AppendLine(CultureInfo.InvariantCulture, $"- RowVersion: {detail.RowVersion}");

        return new AgentContextSnippet(
            ModuleKey: ModuleKey,
            EntityType: "ExpenseRequest",
            Title: $"费用申请 {detail.Amount} {detail.Currency} ({detail.Status})",
            SummaryMarkdown: sb.ToString().TrimEnd());
    }
}
