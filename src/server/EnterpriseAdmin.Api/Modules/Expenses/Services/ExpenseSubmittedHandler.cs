using System.Globalization;
using DotNetCore.CAP;
using EnterpriseAdmin.Agents.Contracts;
using EnterpriseAdmin.Api.Common.IntegrationEvents;
using EnterpriseAdmin.Api.Common.Security;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Expenses.Contracts;
using EnterpriseAdmin.Api.Modules.Expenses.Entities;
using EnterpriseAdmin.Api.Modules.Permissions;
using EnterpriseAdmin.Api.Modules.Permissions.Services;
using EnterpriseAdmin.Api.Modules.System.Contracts;
using Microsoft.EntityFrameworkCore;

namespace EnterpriseAdmin.Api.Modules.Expenses.Services;

internal sealed partial class ExpenseSubmittedHandler(
    AppDbContext db,
    IAuthorizationScopeService authorization,
    IInbox notifications,
    TimeProvider clock,
    IAgentBackgroundRunner? backgroundRunner = null,
    ILogger<ExpenseSubmittedHandler>? logger = null)
    : IIntegrationEventSubscriber<ExpenseSubmitted>, ICapSubscribe
{
    private const decimal HighAmountReviewThreshold = 10_000m;
    [CapSubscribe(ExpenseSubmitted.EventType)]
    public Task HandleCapAsync(ExpenseSubmitted submitted, [FromCap] CapHeader headers, CancellationToken ct) =>
        HandleAsync(submitted, IntegrationEventScope.FromCapHeaders(ExpenseSubmitted.EventName, headers), ct);

    [AllowUnscopedQuery("Background integration event handler checking pending expense status before computing scoped recipients")]
    public async Task HandleAsync(ExpenseSubmitted submitted, IntegrationEventContext context, CancellationToken ct)
    {
        using var activity = IntegrationEventScope.StartConsumerActivity(context);

        // Ignore a delayed event if the application has already left this approval round.
        if (!await db.ExpenseRequests.AnyAsync(e => e.Id == submitted.ExpenseId && e.RowVersion == submitted.Version
                && e.Status == ExpenseStatus.PendingApproval, ct))
        {
            return;
        }

        var recipients = await authorization.FindAuthorizedUsersAsync(
            new AuthorizedUsersQuery(ExpensesModule.Approve,
            submitted.ApplicantId,
            submitted.DepartmentId,
            []),
            ct);

        var key = $"expense-submitted-{submitted.ExpenseId}-{submitted.Version:N}";
        var notified = await notifications.GetRecipientsAsync(key, ct);
        var message = new NotificationMessage("expense.submitted", new()
        {
            ["applicantName"] = submitted.ApplicantName,
            ["amount"] = submitted.Amount,
            ["currency"] = submitted.Currency
        });

        var createdAtUtc = clock.GetUtcNow().UtcDateTime;
        var staged = false;
        var targetRecipients = recipients.Except(notified).Where(id => id != submitted.ApplicantId).ToList();
        foreach (var id in targetRecipients)
        {
            notifications.Stage(new StageNotificationCommand(
                id,
                string.Empty,
                message,
                $"/expenses/{submitted.ExpenseId}",
                key,
                createdAtUtc));
            staged = true;
        }

        if (staged)
        {
            await db.SaveChangesAsync(ct);
        }

        // Optional non-blocking AI compliance pre-check for high-amount expenses via generic IAgentBackgroundRunner
        if (backgroundRunner is not null
            && targetRecipients.Count > 0
            && decimal.TryParse(submitted.Amount, NumberStyles.Number, CultureInfo.InvariantCulture, out var parsedAmount)
            && parsedAmount >= HighAmountReviewThreshold)
        {
            try
            {
                await backgroundRunner.RunReadOnlyAsync(
                    new AgentBackgroundRunRequest(
                        OwnerModuleKey: "expenses",
                        Purpose: "high-amount-expense-precheck",
                        Instructions: "你是费用合规初审只读助手，请针对大额费用申请给出简短（3条以内）的审批关注点，禁止虚构事实。",
                        Prompt: $"收到一笔大额费用申请（ID: {submitted.ExpenseId:D}，申请人: {submitted.ApplicantName}，金额: {submitted.Amount} {submitted.Currency}），请生成审批核查要点。",
                        PreferredAgentSlug: "expense-assistant",
                        AllowedToolNames: [],
                        MaxToolRounds: 1,
                        TraceId: context.CorrelationId),
                    ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                if (logger is not null)
                {
                    LogPrecheckFailed(logger, ex, submitted.ExpenseId);
                }
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Optional high-amount expense AI pre-check failed for {ExpenseId}")]
    private static partial void LogPrecheckFailed(ILogger logger, Exception ex, Guid expenseId);
}
