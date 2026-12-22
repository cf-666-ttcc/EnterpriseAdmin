using EnterpriseAdmin.Api.Modules.Agents.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace EnterpriseAdmin.Api.Modules.Agents.Persistence;

internal sealed class AgentProviderConfiguration : IEntityTypeConfiguration<AgentProviderRecord>
{
    public void Configure(EntityTypeBuilder<AgentProviderRecord> entity)
    {
        entity.ToTable("agent_providers");
        entity.HasKey(x => x.Id);

        entity.Property(x => x.Name).HasMaxLength(100).IsRequired();
        entity.Property(x => x.ProviderType).HasMaxLength(32).IsRequired();
        entity.Property(x => x.Endpoint).HasMaxLength(500);
        entity.Property(x => x.ApiKeyMask).HasMaxLength(32);
        entity.Property(x => x.OrganizationId).HasMaxLength(128);
        entity.Property(x => x.ModelsJson).HasColumnType("jsonb").IsRequired();
        entity.Property(x => x.DefaultModel).HasMaxLength(128).IsRequired();
        entity.Property(x => x.RowVersion).IsConcurrencyToken();

        entity.HasIndex(x => x.Name).IsUnique();
        entity.HasIndex(x => new { x.IsEnabled, x.SortOrder, x.Name });
        entity.HasIndex(x => x.IsDefault)
            .IsUnique()
            .HasFilter("\"IsDefault\" = true");
    }
}

internal sealed class AgentSessionConfiguration : IEntityTypeConfiguration<AgentSessionRecord>
{
    public void Configure(EntityTypeBuilder<AgentSessionRecord> entity)
    {
        entity.ToTable("agent_sessions");
        entity.HasKey(x => x.Id);

        entity.Property(x => x.AgentName).HasMaxLength(64).IsRequired();
        entity.Property(x => x.Title).HasMaxLength(200).IsRequired();
        entity.Property(x => x.ProviderSource)
            .HasMaxLength(16)
            .IsRequired()
            .HasDefaultValue(AgentProviderSources.Environment);
        entity.Property(x => x.ProviderNameSnapshot).HasMaxLength(100);
        entity.Property(x => x.ProviderTypeSnapshot).HasMaxLength(32);
        entity.Property(x => x.EndpointHostSnapshot).HasMaxLength(255);
        entity.Property(x => x.SessionStateJson).HasColumnType("jsonb");
        entity.Property(x => x.PendingApprovalsJson).HasColumnType("jsonb");
        entity.Property(x => x.LastFollowUpSuggestionsJson).HasColumnType("jsonb");
        entity.Property(x => x.ModelSnapshot).HasMaxLength(128);
        entity.Property(x => x.RowVersion).IsConcurrencyToken();

        entity.HasOne(x => x.Provider)
            .WithMany()
            .HasForeignKey(x => x.ProviderId)
            .OnDelete(DeleteBehavior.SetNull);

        entity.HasIndex(x => x.ProviderId);
        entity.HasIndex(x => new { x.OwnerUserId, x.UpdatedAtUtc, x.Id });
        entity.HasIndex(x => new { x.OwnerUserId, x.AgentName });
    }
}

internal sealed class AgentMessageConfiguration : IEntityTypeConfiguration<AgentMessageRecord>
{
    public void Configure(EntityTypeBuilder<AgentMessageRecord> entity)
    {
        entity.ToTable("agent_messages");
        entity.HasKey(x => x.Id);

        entity.Property(x => x.Role).HasMaxLength(24).IsRequired();
        entity.Property(x => x.Content).IsRequired();
        entity.Property(x => x.Status)
            .HasMaxLength(24)
            .IsRequired()
            .HasDefaultValue(AgentMessageStatuses.Completed);
        entity.Property(x => x.StatusDetailJson).HasColumnType("jsonb");
        entity.Property(x => x.TimingJson).HasColumnType("jsonb");
        entity.Property(x => x.ToolCallsJson).HasColumnType("jsonb");
        entity.Property(x => x.AttachmentsJson).HasColumnType("jsonb");
        entity.Property(x => x.ProviderNameSnapshot).HasMaxLength(100);
        entity.Property(x => x.ModelSnapshot).HasMaxLength(128);
        entity.Property(x => x.TraceId).HasMaxLength(128).IsRequired();

        entity.HasOne(x => x.Session)
            .WithMany(s => s.Messages)
            .HasForeignKey(x => x.SessionId)
            .OnDelete(DeleteBehavior.Cascade);

        entity.HasIndex(x => new { x.SessionId, x.CreatedAtUtc, x.Id });
        entity.HasIndex(x => new { x.SessionId, x.ParentMessageId });
        entity.HasIndex(x => new { x.SessionId, x.TurnId });
        entity.HasIndex(x => new { x.OwnerUserId, x.SessionId });
    }
}

internal sealed class AgentMessageFeedbackConfiguration : IEntityTypeConfiguration<AgentMessageFeedbackRecord>
{
    public void Configure(EntityTypeBuilder<AgentMessageFeedbackRecord> entity)
    {
        entity.ToTable("agent_message_feedbacks");
        entity.HasKey(x => x.Id);

        entity.Property(x => x.Rating).HasMaxLength(16).IsRequired();
        entity.Property(x => x.Category).HasMaxLength(64);
        entity.Property(x => x.Comment).HasMaxLength(1000);
        entity.Property(x => x.AgentNameSnapshot).HasMaxLength(64).IsRequired();
        entity.Property(x => x.ProviderNameSnapshot).HasMaxLength(100);
        entity.Property(x => x.ModelSnapshot).HasMaxLength(128);

        entity.HasOne(x => x.Message)
            .WithMany()
            .HasForeignKey(x => x.MessageId)
            .OnDelete(DeleteBehavior.Cascade);

        entity.HasIndex(x => new { x.MessageId, x.UserId }).IsUnique();
        entity.HasIndex(x => new { x.SessionId, x.CreatedAtUtc });
        entity.HasIndex(x => new { x.ProviderNameSnapshot, x.ModelSnapshot, x.Rating, x.CreatedAtUtc });
    }
}

internal sealed class AgentSessionHistoryItemConfiguration : IEntityTypeConfiguration<AgentSessionHistoryItemRecord>
{
    public void Configure(EntityTypeBuilder<AgentSessionHistoryItemRecord> entity)
    {
        entity.ToTable("agent_session_history_items");
        entity.HasKey(x => x.Id);

        entity.Property(x => x.Role).HasMaxLength(32).IsRequired();
        entity.Property(x => x.SerializedMessageJson).IsRequired();

        entity.HasOne(x => x.Session)
            .WithMany(s => s.HistoryItems)
            .HasForeignKey(x => x.SessionId)
            .OnDelete(DeleteBehavior.Cascade);

        entity.HasIndex(x => new { x.SessionId, x.Sequence }).IsUnique();
        entity.HasIndex(x => new { x.SessionId, x.TurnId, x.Sequence });
    }
}

internal sealed class AgentAlertDiagnosisConfiguration : IEntityTypeConfiguration<AgentAlertDiagnosisRecord>
{
    public void Configure(EntityTypeBuilder<AgentAlertDiagnosisRecord> entity)
    {
        entity.ToTable("agent_alert_diagnoses");
        entity.HasKey(x => x.Id);

        entity.Property(x => x.TriggerSource).HasMaxLength(24).IsRequired();
        entity.Property(x => x.TriggeredByName).HasMaxLength(100);
        entity.Property(x => x.Status).HasMaxLength(24).IsRequired();
        entity.Property(x => x.ProviderNameSnapshot).HasMaxLength(100);
        entity.Property(x => x.ModelSnapshot).HasMaxLength(128);
        entity.Property(x => x.Summary).HasMaxLength(2000);
        entity.Property(x => x.ProbableRootCause).HasMaxLength(2000);
        entity.Property(x => x.Confidence).HasMaxLength(24);
        entity.Property(x => x.ReportJson).HasColumnType("jsonb");
        entity.Property(x => x.ErrorCode).HasMaxLength(64);
        entity.Property(x => x.ErrorMessage).HasMaxLength(1000);
        entity.Property(x => x.TraceId).HasMaxLength(128).IsRequired();

        entity.HasIndex(x => new { x.AlertIncidentId, x.CreatedAtUtc, x.Id });
        entity.HasIndex(x => new { x.Status, x.CreatedAtUtc });
    }
}

internal sealed class AgentMcpServerConfiguration : IEntityTypeConfiguration<AgentMcpServerRecord>
{
    public void Configure(EntityTypeBuilder<AgentMcpServerRecord> entity)
    {
        entity.ToTable("agent_mcp_servers");
        entity.HasKey(x => x.Id);

        entity.Property(x => x.Name).HasMaxLength(100).IsRequired();
        entity.Property(x => x.Slug).HasMaxLength(48).IsRequired();
        entity.Property(x => x.Description).HasMaxLength(500);
        entity.Property(x => x.TransportType).HasMaxLength(32).IsRequired();
        entity.Property(x => x.Endpoint).HasMaxLength(500).IsRequired();
        entity.Property(x => x.AuthType).HasMaxLength(24).IsRequired();
        entity.Property(x => x.AuthHeaderName).HasMaxLength(64);
        entity.Property(x => x.AuthSecretMask).HasMaxLength(32);
        entity.Property(x => x.AllowedToolsJson).HasColumnType("jsonb").IsRequired();
        entity.Property(x => x.ReadOnlyToolsJson).HasColumnType("jsonb").IsRequired();
        entity.Property(x => x.RequiredPermission).HasMaxLength(100);
        entity.Property(x => x.LastDiscoveredToolsJson).HasColumnType("jsonb");
        entity.Property(x => x.RowVersion).IsConcurrencyToken();

        entity.HasIndex(x => x.Name).IsUnique();
        entity.HasIndex(x => x.Slug).IsUnique();
        entity.HasIndex(x => new { x.IsEnabled, x.SortOrder, x.Name });
    }
}

internal sealed class AgentOpsDigestConfiguration : IEntityTypeConfiguration<AgentOpsDigestRecord>
{
    public void Configure(EntityTypeBuilder<AgentOpsDigestRecord> entity)
    {
        entity.ToTable("agent_ops_digests");
        entity.HasKey(x => x.Id);

        entity.Property(x => x.TriggerSource).HasMaxLength(24).IsRequired();
        entity.Property(x => x.TriggeredByName).HasMaxLength(100);
        entity.Property(x => x.Status).HasMaxLength(24).IsRequired();
        entity.Property(x => x.ProviderNameSnapshot).HasMaxLength(100);
        entity.Property(x => x.ModelSnapshot).HasMaxLength(128);
        entity.Property(x => x.Title).HasMaxLength(200).IsRequired();
        entity.Property(x => x.StageSummaryJson).HasColumnType("jsonb");
        entity.Property(x => x.ErrorCode).HasMaxLength(64);
        entity.Property(x => x.ErrorMessage).HasMaxLength(1000);
        entity.Property(x => x.TraceId).HasMaxLength(128).IsRequired();

        entity.HasIndex(x => new { x.CreatedAtUtc, x.Id });
        entity.HasIndex(x => new { x.Status, x.CreatedAtUtc });
    }
}

internal sealed class AgentSkillConfiguration : IEntityTypeConfiguration<AgentSkillRecord>
{
    public void Configure(EntityTypeBuilder<AgentSkillRecord> entity)
    {
        entity.ToTable("agent_skills");
        entity.HasKey(x => x.Id);

        entity.Property(x => x.Name).HasMaxLength(100).IsRequired();
        entity.Property(x => x.Slug).HasMaxLength(64).IsRequired();
        entity.Property(x => x.Category).HasMaxLength(48).IsRequired();
        entity.Property(x => x.Description).HasMaxLength(500).IsRequired();
        entity.Property(x => x.ContentMarkdown).IsRequired();
        entity.Property(x => x.RequiredPermission).HasMaxLength(100);
        entity.Property(x => x.RowVersion).IsConcurrencyToken();

        entity.HasIndex(x => x.Name).IsUnique();
        entity.HasIndex(x => x.Slug).IsUnique();
        entity.HasIndex(x => new { x.IsEnabled, x.SortOrder, x.Name });
    }
}

internal sealed class AgentDefinitionConfiguration : IEntityTypeConfiguration<AgentDefinitionRecord>
{
    public void Configure(EntityTypeBuilder<AgentDefinitionRecord> entity)
    {
        entity.ToTable("agent_definitions");
        entity.HasKey(x => x.Id);

        entity.Property(x => x.Slug).HasMaxLength(64).IsRequired();
        entity.Property(x => x.DisplayName).HasMaxLength(100).IsRequired();
        entity.Property(x => x.Description).HasMaxLength(500).IsRequired();
        entity.Property(x => x.Icon).HasMaxLength(48).IsRequired();
        entity.Property(x => x.Category).HasMaxLength(48).IsRequired();
        entity.Property(x => x.OwnerModuleKey).HasMaxLength(64);
        entity.Property(x => x.RequiredPermission).HasMaxLength(100);
        entity.Property(x => x.SystemInstructions).IsRequired();
        entity.Property(x => x.SuggestedPromptsJson).HasColumnType("jsonb").IsRequired();
        entity.Property(x => x.DefaultModel).HasMaxLength(128);
        entity.Property(x => x.DefaultReasoningEffort).HasMaxLength(16);
        entity.Property(x => x.BuiltinToolMode).HasMaxLength(16).IsRequired();
        entity.Property(x => x.AllowedBuiltinToolsJson).HasColumnType("jsonb").IsRequired();
        entity.Property(x => x.McpBindingMode).HasMaxLength(16).IsRequired();
        entity.Property(x => x.AllowedMcpServerIdsJson).HasColumnType("jsonb").IsRequired();
        entity.Property(x => x.SkillBindingMode).HasMaxLength(16).IsRequired();
        entity.Property(x => x.AllowedSkillIdsJson).HasColumnType("jsonb").IsRequired();
        entity.Property(x => x.KnowledgeBindingMode)
            .HasMaxLength(16)
            .IsRequired()
            .HasDefaultValue(AgentToolBindingModes.None);
        entity.Property(x => x.AllowedKnowledgeCollectionIdsJson)
            .HasColumnType("jsonb")
            .IsRequired()
            .HasDefaultValue("[]");
        entity.Property(x => x.KnowledgeSearchMode)
            .HasMaxLength(32)
            .IsRequired()
            .HasDefaultValue(AgentKnowledgeSearchModes.BeforeAIInvoke);
        entity.Property(x => x.AllowLongTermMemory).HasDefaultValue(true);
        entity.Property(x => x.SubAgentSlugsJson).HasColumnType("jsonb").IsRequired();
        entity.Property(x => x.RowVersion).IsConcurrencyToken();

        entity.HasOne(x => x.DefaultProvider)
            .WithMany()
            .HasForeignKey(x => x.DefaultProviderId)
            .OnDelete(DeleteBehavior.SetNull);

        entity.HasIndex(x => x.Slug).IsUnique();
        entity.HasIndex(x => x.DisplayName).IsUnique();
        entity.HasIndex(x => x.DefaultProviderId);
        entity.HasIndex(x => new { x.IsEnabled, x.SortOrder, x.DisplayName });
    }
}

internal sealed class AgentDefinitionRevisionConfiguration : IEntityTypeConfiguration<AgentDefinitionRevisionRecord>
{
    public void Configure(EntityTypeBuilder<AgentDefinitionRevisionRecord> entity)
    {
        entity.ToTable("agent_definition_revisions");
        entity.HasKey(x => x.Id);

        entity.Property(x => x.ChangeSummary).HasMaxLength(200).IsRequired();
        entity.Property(x => x.SnapshotJson).HasColumnType("jsonb").IsRequired();
        entity.Property(x => x.OperatorName).HasMaxLength(100);

        entity.HasOne(x => x.AgentDefinition)
            .WithMany(d => d.Revisions)
            .HasForeignKey(x => x.AgentDefinitionId)
            .OnDelete(DeleteBehavior.Cascade);

        entity.HasIndex(x => new { x.AgentDefinitionId, x.Version }).IsUnique();
        entity.HasIndex(x => new { x.AgentDefinitionId, x.CreatedAtUtc });
    }
}

internal sealed class AgentBackgroundRunConfiguration : IEntityTypeConfiguration<AgentBackgroundRunRecord>
{
    public void Configure(EntityTypeBuilder<AgentBackgroundRunRecord> entity)
    {
        entity.ToTable("agent_background_runs");
        entity.HasKey(x => x.Id);

        entity.Property(x => x.RunKind).HasMaxLength(32).IsRequired();
        entity.Property(x => x.UserDisplayName).HasMaxLength(100).IsRequired();
        entity.Property(x => x.AgentName).HasMaxLength(64).IsRequired();
        entity.Property(x => x.Status).HasMaxLength(32).IsRequired();
        entity.Property(x => x.ErrorCode).HasMaxLength(64);
        entity.Property(x => x.ErrorMessage).HasMaxLength(1000);
        entity.Property(x => x.TraceId).HasMaxLength(128).IsRequired();
        entity.Property(x => x.RowVersion).IsConcurrencyToken();

        entity.HasIndex(x => new { x.UserId, x.CreatedAtUtc });
        entity.HasIndex(x => new { x.SessionId, x.CreatedAtUtc });
        entity.HasIndex(x => new { x.WorkflowRunId, x.CreatedAtUtc });
        entity.HasIndex(x => new { x.Status, x.UpdatedAtUtc });
        entity.HasIndex(x => x.SessionId)
            .HasDatabaseName("IX_agent_background_runs_active_session")
            .IsUnique()
            .HasFilter("\"SessionId\" IS NOT NULL AND \"Status\" IN ('Queued', 'Running')");
    }
}

internal sealed class AgentRunEventConfiguration : IEntityTypeConfiguration<AgentRunEventRecord>
{
    public void Configure(EntityTypeBuilder<AgentRunEventRecord> entity)
    {
        entity.ToTable("agent_run_events");
        entity.HasKey(x => x.Id);
        entity.Property(x => x.Id).ValueGeneratedOnAdd();

        entity.Property(x => x.EventType).HasMaxLength(64).IsRequired();
        entity.Property(x => x.PayloadJson).HasColumnType("jsonb").IsRequired();

        entity.HasOne(x => x.Run)
            .WithMany(r => r.Events)
            .HasForeignKey(x => x.RunId)
            .OnDelete(DeleteBehavior.Cascade);

        entity.HasIndex(x => new { x.RunId, x.Seq }).IsUnique();
    }
}

internal sealed class AgentWorkflowDefinitionConfiguration : IEntityTypeConfiguration<AgentWorkflowDefinitionRecord>
{
    public void Configure(EntityTypeBuilder<AgentWorkflowDefinitionRecord> entity)
    {
        entity.ToTable("agent_workflows");
        entity.HasKey(x => x.Id);

        entity.Property(x => x.Slug).HasMaxLength(64).IsRequired();
        entity.Property(x => x.DisplayName).HasMaxLength(120).IsRequired();
        entity.Property(x => x.Description).HasMaxLength(500).IsRequired();
        entity.Property(x => x.Pattern).HasMaxLength(32).IsRequired();
        entity.Property(x => x.DefinitionJson).HasColumnType("jsonb").IsRequired();
        entity.Property(x => x.RequiredPermission).HasMaxLength(100);
        entity.Property(x => x.RowVersion).IsConcurrencyToken();

        entity.HasIndex(x => x.Slug).IsUnique();
        entity.HasIndex(x => x.DisplayName).IsUnique();
        entity.HasIndex(x => new { x.IsEnabled, x.SortOrder, x.DisplayName });
    }
}

internal sealed class AgentWorkflowRunConfiguration : IEntityTypeConfiguration<AgentWorkflowRunRecord>
{
    public void Configure(EntityTypeBuilder<AgentWorkflowRunRecord> entity)
    {
        entity.ToTable("agent_workflow_runs");
        entity.HasKey(x => x.Id);

        entity.Property(x => x.WorkflowSlug).HasMaxLength(64).IsRequired();
        entity.Property(x => x.WorkflowNameSnapshot).HasMaxLength(120).IsRequired();
        entity.Property(x => x.PatternSnapshot).HasMaxLength(32).IsRequired();
        entity.Property(x => x.UserDisplayName).HasMaxLength(100).IsRequired();
        entity.Property(x => x.Prompt).HasMaxLength(4000).IsRequired();
        entity.Property(x => x.Status).HasMaxLength(32).IsRequired();
        entity.Property(x => x.ProviderNameSnapshot).HasMaxLength(100);
        entity.Property(x => x.ModelSnapshot).HasMaxLength(128);
        entity.Property(x => x.StagesJson).HasColumnType("jsonb").IsRequired();
        entity.Property(x => x.LedgersJson).HasColumnType("jsonb");
        entity.Property(x => x.PendingApprovalJson).HasColumnType("jsonb");
        entity.Property(x => x.LatestCheckpointId).HasMaxLength(64);
        entity.Property(x => x.TraceId).HasMaxLength(128).IsRequired();
        entity.Property(x => x.ErrorCode).HasMaxLength(64);
        entity.Property(x => x.ErrorMessage).HasMaxLength(1000);
        entity.Property(x => x.RowVersion).IsConcurrencyToken();

        entity.HasOne(x => x.Workflow)
            .WithMany(w => w.Runs)
            .HasForeignKey(x => x.WorkflowId)
            .OnDelete(DeleteBehavior.Cascade);

        entity.HasIndex(x => new { x.UserId, x.CreatedAtUtc });
        entity.HasIndex(x => new { x.WorkflowId, x.CreatedAtUtc });
        entity.HasIndex(x => x.BackgroundRunId);
        entity.HasIndex(x => new { x.Status, x.UpdatedAtUtc });
    }
}

internal sealed class AgentWorkflowCheckpointConfiguration : IEntityTypeConfiguration<AgentWorkflowCheckpointRecord>
{
    public void Configure(EntityTypeBuilder<AgentWorkflowCheckpointRecord> entity)
    {
        entity.ToTable("agent_workflow_checkpoints");
        entity.HasKey(x => x.Id);

        entity.Property(x => x.CheckpointId).HasMaxLength(64).IsRequired();
        entity.Property(x => x.ParentCheckpointId).HasMaxLength(64);
        entity.Property(x => x.ExecutorId).HasMaxLength(128);
        entity.Property(x => x.PayloadJson).HasColumnType("jsonb").IsRequired();

        entity.HasOne(x => x.WorkflowRun)
            .WithMany(r => r.Checkpoints)
            .HasForeignKey(x => x.WorkflowRunId)
            .OnDelete(DeleteBehavior.Cascade);

        entity.HasIndex(x => new { x.WorkflowRunId, x.CheckpointId }).IsUnique();
        entity.HasIndex(x => new { x.WorkflowRunId, x.StepIndex });
    }
}

internal sealed class AgentMemoryConfiguration : IEntityTypeConfiguration<AgentMemoryRecord>
{
    public void Configure(EntityTypeBuilder<AgentMemoryRecord> entity)
    {
        entity.ToTable("agent_memories");
        entity.HasKey(x => x.Id);

        entity.Property(x => x.Scope).HasMaxLength(16).IsRequired();
        entity.Property(x => x.ModuleKey).HasMaxLength(64);
        entity.Property(x => x.RequiredPermission).HasMaxLength(100);
        entity.Property(x => x.Category).HasMaxLength(32).IsRequired();
        entity.Property(x => x.Content).HasMaxLength(2000).IsRequired();
        entity.Property(x => x.Keywords).HasMaxLength(400).IsRequired();
        entity.Property(x => x.RowVersion).IsConcurrencyToken();

        entity.HasIndex(x => new { x.Scope, x.OwnerUserId, x.IsPinned, x.Importance, x.UpdatedAtUtc });
        entity.HasIndex(x => new { x.Scope, x.ModuleKey, x.UpdatedAtUtc });
    }
}

internal sealed class AgentGuardrailRuleConfiguration : IEntityTypeConfiguration<AgentGuardrailRuleRecord>
{
    public void Configure(EntityTypeBuilder<AgentGuardrailRuleRecord> entity)
    {
        entity.ToTable("agent_guardrail_rules");
        entity.HasKey(x => x.Id);

        entity.Property(x => x.Name).HasMaxLength(120).IsRequired();
        entity.Property(x => x.Description).HasMaxLength(500).IsRequired();
        entity.Property(x => x.Phase).HasMaxLength(24).IsRequired();
        entity.Property(x => x.TargetAgentSlug).HasMaxLength(64);
        entity.Property(x => x.ToolNamePattern).HasMaxLength(128);
        entity.Property(x => x.ConditionJson).HasColumnType("jsonb").IsRequired();
        entity.Property(x => x.Verdict).HasMaxLength(24).IsRequired();
        entity.Property(x => x.EnforcementMode).HasMaxLength(16).IsRequired();
        entity.Property(x => x.MessageTemplate).HasMaxLength(500);
        entity.Property(x => x.RowVersion).IsConcurrencyToken();

        entity.HasIndex(x => x.Name).IsUnique();
        entity.HasIndex(x => new { x.IsEnabled, x.Phase, x.Priority });
    }
}

internal sealed class AgentGuardrailLogConfiguration : IEntityTypeConfiguration<AgentGuardrailLogRecord>
{
    public void Configure(EntityTypeBuilder<AgentGuardrailLogRecord> entity)
    {
        entity.ToTable("agent_guardrail_logs");
        entity.HasKey(x => x.Id);

        entity.Property(x => x.RuleNameSnapshot).HasMaxLength(120).IsRequired();
        entity.Property(x => x.Phase).HasMaxLength(24).IsRequired();
        entity.Property(x => x.Verdict).HasMaxLength(24).IsRequired();
        entity.Property(x => x.EnforcementMode).HasMaxLength(16).IsRequired();
        entity.Property(x => x.UserDisplayName).HasMaxLength(100);
        entity.Property(x => x.AgentName).HasMaxLength(64).IsRequired();
        entity.Property(x => x.ToolName).HasMaxLength(128);
        entity.Property(x => x.MatchedDetail).HasMaxLength(1000).IsRequired();
        entity.Property(x => x.TraceId).HasMaxLength(128).IsRequired();

        entity.HasIndex(x => new { x.CreatedAtUtc, x.Id });
        entity.HasIndex(x => new { x.Phase, x.Verdict, x.CreatedAtUtc });
        entity.HasIndex(x => new { x.SessionId, x.CreatedAtUtc });
    }
}
