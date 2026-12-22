using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace EnterpriseAdmin.Api.Data.FrameworkMigrations
{
    /// <inheritdoc />
    public partial class FrameworkAddAgentPlatform : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "agent_alert_diagnoses",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    AlertIncidentId = table.Column<Guid>(type: "uuid", nullable: false),
                    TriggerSource = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    TriggeredByUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    TriggeredByName = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    Status = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    ProviderId = table.Column<Guid>(type: "uuid", nullable: true),
                    ProviderNameSnapshot = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    ModelSnapshot = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    Summary = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    ProbableRootCause = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    Confidence = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: true),
                    ReportJson = table.Column<string>(type: "jsonb", nullable: true),
                    ErrorCode = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    ErrorMessage = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    InputTokens = table.Column<long>(type: "bigint", nullable: true),
                    OutputTokens = table.Column<long>(type: "bigint", nullable: true),
                    DurationMs = table.Column<long>(type: "bigint", nullable: true),
                    TraceId = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CompletedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_agent_alert_diagnoses", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "agent_background_runs",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    RunKind = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    SessionId = table.Column<Guid>(type: "uuid", nullable: true),
                    WorkflowRunId = table.Column<Guid>(type: "uuid", nullable: true),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    UserDisplayName = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    AgentName = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    LastEventSeq = table.Column<int>(type: "integer", nullable: false),
                    ErrorCode = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    ErrorMessage = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    TraceId = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    StartedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    CompletedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    RowVersion = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_agent_background_runs", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "agent_guardrail_logs",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    RuleId = table.Column<Guid>(type: "uuid", nullable: true),
                    RuleNameSnapshot = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    Phase = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    Verdict = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    EnforcementMode = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    WasEnforced = table.Column<bool>(type: "boolean", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: true),
                    UserDisplayName = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    SessionId = table.Column<Guid>(type: "uuid", nullable: true),
                    AgentName = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    ToolName = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    MatchedDetail = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    TraceId = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_agent_guardrail_logs", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "agent_guardrail_rules",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    Description = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    Phase = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    TargetAgentSlug = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    ToolNamePattern = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    ConditionJson = table.Column<string>(type: "jsonb", nullable: false),
                    Verdict = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    EnforcementMode = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    MessageTemplate = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    Priority = table.Column<int>(type: "integer", nullable: false),
                    IsBuiltIn = table.Column<bool>(type: "boolean", nullable: false),
                    IsEnabled = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    RowVersion = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_agent_guardrail_rules", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "agent_mcp_servers",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Slug = table.Column<string>(type: "character varying(48)", maxLength: 48, nullable: false),
                    Description = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    TransportType = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    Endpoint = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    AuthType = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    AuthHeaderName = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    EncryptedAuthSecret = table.Column<string>(type: "text", nullable: true),
                    AuthSecretMask = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    AllowedToolsJson = table.Column<string>(type: "jsonb", nullable: false),
                    ReadOnlyToolsJson = table.Column<string>(type: "jsonb", nullable: false),
                    RequireApprovalForAllTools = table.Column<bool>(type: "boolean", nullable: false),
                    RequiredPermission = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    TimeoutSeconds = table.Column<int>(type: "integer", nullable: false),
                    IsEnabled = table.Column<bool>(type: "boolean", nullable: false),
                    SortOrder = table.Column<int>(type: "integer", nullable: false),
                    LastDiscoveredToolsJson = table.Column<string>(type: "jsonb", nullable: true),
                    LastSyncedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    RowVersion = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_agent_mcp_servers", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "agent_memories",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Scope = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    OwnerUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    ModuleKey = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    RequiredPermission = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    Category = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    Content = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                    Keywords = table.Column<string>(type: "character varying(400)", maxLength: 400, nullable: false),
                    SourceSessionId = table.Column<Guid>(type: "uuid", nullable: true),
                    Importance = table.Column<int>(type: "integer", nullable: false),
                    IsPinned = table.Column<bool>(type: "boolean", nullable: false),
                    LastAccessedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    RowVersion = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_agent_memories", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "agent_ops_digests",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    TriggerSource = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    TriggeredByUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    TriggeredByName = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    Status = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    ProviderId = table.Column<Guid>(type: "uuid", nullable: true),
                    ProviderNameSnapshot = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    ModelSnapshot = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    Title = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    ReportMarkdown = table.Column<string>(type: "text", nullable: true),
                    StageSummaryJson = table.Column<string>(type: "jsonb", nullable: true),
                    ErrorCode = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    ErrorMessage = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    InputTokens = table.Column<long>(type: "bigint", nullable: true),
                    OutputTokens = table.Column<long>(type: "bigint", nullable: true),
                    DurationMs = table.Column<long>(type: "bigint", nullable: true),
                    TraceId = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CompletedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_agent_ops_digests", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "agent_providers",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    ProviderType = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    Endpoint = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    EncryptedApiKey = table.Column<string>(type: "text", nullable: true),
                    ApiKeyMask = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    OrganizationId = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    ModelsJson = table.Column<string>(type: "jsonb", nullable: false),
                    DefaultModel = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    RequestTimeoutSeconds = table.Column<int>(type: "integer", nullable: true),
                    Temperature = table.Column<double>(type: "double precision", nullable: true),
                    MaxOutputTokens = table.Column<int>(type: "integer", nullable: true),
                    ContextWindowTokens = table.Column<int>(type: "integer", nullable: true),
                    IsEnabled = table.Column<bool>(type: "boolean", nullable: false),
                    IsDefault = table.Column<bool>(type: "boolean", nullable: false),
                    SortOrder = table.Column<int>(type: "integer", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    RowVersion = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_agent_providers", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "agent_skills",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Slug = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Category = table.Column<string>(type: "character varying(48)", maxLength: 48, nullable: false),
                    Description = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    ContentMarkdown = table.Column<string>(type: "text", nullable: false),
                    RequiredPermission = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    IsEnabled = table.Column<bool>(type: "boolean", nullable: false),
                    SortOrder = table.Column<int>(type: "integer", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    RowVersion = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_agent_skills", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "agent_workflows",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Slug = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    DisplayName = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    Description = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    Pattern = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    DefinitionJson = table.Column<string>(type: "jsonb", nullable: false),
                    RequiredPermission = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    PublishAsAgent = table.Column<bool>(type: "boolean", nullable: false),
                    IsBuiltIn = table.Column<bool>(type: "boolean", nullable: false),
                    IsEnabled = table.Column<bool>(type: "boolean", nullable: false),
                    SortOrder = table.Column<int>(type: "integer", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    RowVersion = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_agent_workflows", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "module_agent_policies",
                columns: table => new
                {
                    ModuleKey = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    IsAiEnabled = table.Column<bool>(type: "boolean", nullable: false),
                    AllowReadTools = table.Column<bool>(type: "boolean", nullable: false),
                    AllowWriteTools = table.Column<bool>(type: "boolean", nullable: false),
                    ForceApprovalForWriteTools = table.Column<bool>(type: "boolean", nullable: false),
                    EnableCopilotEntry = table.Column<bool>(type: "boolean", nullable: false),
                    DefaultAgentSlug = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    DisabledToolNamesJson = table.Column<string>(type: "jsonb", nullable: false, defaultValue: "[]"),
                    PromptInstructions = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: true),
                    PromptInjectionMode = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false, defaultValue: "ActiveContextAndTools"),
                    UpdatedById = table.Column<Guid>(type: "uuid", nullable: true),
                    UpdatedByName = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    RowVersion = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_module_agent_policies", x => x.ModuleKey);
                });

            migrationBuilder.CreateTable(
                name: "agent_run_events",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    RunId = table.Column<Guid>(type: "uuid", nullable: false),
                    Seq = table.Column<int>(type: "integer", nullable: false),
                    EventType = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    PayloadJson = table.Column<string>(type: "jsonb", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_agent_run_events", x => x.Id);
                    table.ForeignKey(
                        name: "FK_agent_run_events_agent_background_runs_RunId",
                        column: x => x.RunId,
                        principalTable: "agent_background_runs",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "agent_definitions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Slug = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    DisplayName = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Description = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    Icon = table.Column<string>(type: "character varying(48)", maxLength: 48, nullable: false),
                    Category = table.Column<string>(type: "character varying(48)", maxLength: 48, nullable: false),
                    OwnerModuleKey = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    IsBuiltIn = table.Column<bool>(type: "boolean", nullable: false),
                    IsEnabled = table.Column<bool>(type: "boolean", nullable: false),
                    SortOrder = table.Column<int>(type: "integer", nullable: false),
                    RequiredPermission = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    SystemInstructions = table.Column<string>(type: "text", nullable: false),
                    SuggestedPromptsJson = table.Column<string>(type: "jsonb", nullable: false),
                    DefaultProviderId = table.Column<Guid>(type: "uuid", nullable: true),
                    DefaultModel = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    DefaultReasoningEffort = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                    TemperatureOverride = table.Column<double>(type: "double precision", nullable: true),
                    MaxOutputTokensOverride = table.Column<int>(type: "integer", nullable: true),
                    MaxToolRoundsOverride = table.Column<int>(type: "integer", nullable: true),
                    BuiltinToolMode = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    AllowedBuiltinToolsJson = table.Column<string>(type: "jsonb", nullable: false),
                    McpBindingMode = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    AllowedMcpServerIdsJson = table.Column<string>(type: "jsonb", nullable: false),
                    SkillBindingMode = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    AllowedSkillIdsJson = table.Column<string>(type: "jsonb", nullable: false),
                    KnowledgeBindingMode = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false, defaultValue: "None"),
                    AllowedKnowledgeCollectionIdsJson = table.Column<string>(type: "jsonb", nullable: false, defaultValue: "[]"),
                    KnowledgeSearchMode = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false, defaultValue: "BeforeAIInvoke"),
                    SubAgentSlugsJson = table.Column<string>(type: "jsonb", nullable: false),
                    AllowHistoricalKnowledgeRag = table.Column<bool>(type: "boolean", nullable: false),
                    AllowLongTermMemory = table.Column<bool>(type: "boolean", nullable: false, defaultValue: true),
                    AllowTodoTracking = table.Column<bool>(type: "boolean", nullable: false),
                    AllowContextCompaction = table.Column<bool>(type: "boolean", nullable: false),
                    ForceApprovalForWriteTools = table.Column<bool>(type: "boolean", nullable: false),
                    CurrentVersion = table.Column<int>(type: "integer", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    RowVersion = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_agent_definitions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_agent_definitions_agent_providers_DefaultProviderId",
                        column: x => x.DefaultProviderId,
                        principalTable: "agent_providers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "agent_sessions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    OwnerUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    AgentName = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Title = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    ProviderId = table.Column<Guid>(type: "uuid", nullable: true),
                    ProviderSource = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false, defaultValue: "env"),
                    ProviderNameSnapshot = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    ProviderTypeSnapshot = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    EndpointHostSnapshot = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true),
                    SessionStateJson = table.Column<string>(type: "jsonb", nullable: true),
                    PendingApprovalsJson = table.Column<string>(type: "jsonb", nullable: true),
                    ModelSnapshot = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    MessageCount = table.Column<int>(type: "integer", nullable: false),
                    LastContextTokens = table.Column<long>(type: "bigint", nullable: true),
                    ActiveLeafMessageId = table.Column<Guid>(type: "uuid", nullable: true),
                    LastFollowUpSuggestionsJson = table.Column<string>(type: "jsonb", nullable: true),
                    LastMessageAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    RowVersion = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_agent_sessions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_agent_sessions_agent_providers_ProviderId",
                        column: x => x.ProviderId,
                        principalTable: "agent_providers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "agent_workflow_runs",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    WorkflowId = table.Column<Guid>(type: "uuid", nullable: false),
                    WorkflowSlug = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    WorkflowNameSnapshot = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    PatternSnapshot = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    UserDisplayName = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Prompt = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: false),
                    Status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    BackgroundRunId = table.Column<Guid>(type: "uuid", nullable: true),
                    ProviderId = table.Column<Guid>(type: "uuid", nullable: true),
                    ProviderNameSnapshot = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    ModelSnapshot = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    MermaidGraph = table.Column<string>(type: "text", nullable: true),
                    StagesJson = table.Column<string>(type: "jsonb", nullable: false),
                    LedgersJson = table.Column<string>(type: "jsonb", nullable: true),
                    PendingApprovalJson = table.Column<string>(type: "jsonb", nullable: true),
                    LatestCheckpointId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    FinalOutputMarkdown = table.Column<string>(type: "text", nullable: true),
                    TotalInputTokens = table.Column<long>(type: "bigint", nullable: true),
                    TotalOutputTokens = table.Column<long>(type: "bigint", nullable: true),
                    DurationMs = table.Column<long>(type: "bigint", nullable: true),
                    TraceId = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    ErrorCode = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    ErrorMessage = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CompletedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    RowVersion = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_agent_workflow_runs", x => x.Id);
                    table.ForeignKey(
                        name: "FK_agent_workflow_runs_agent_workflows_WorkflowId",
                        column: x => x.WorkflowId,
                        principalTable: "agent_workflows",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "agent_definition_revisions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    AgentDefinitionId = table.Column<Guid>(type: "uuid", nullable: false),
                    Version = table.Column<int>(type: "integer", nullable: false),
                    ChangeSummary = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    SnapshotJson = table.Column<string>(type: "jsonb", nullable: false),
                    OperatorUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    OperatorName = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_agent_definition_revisions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_agent_definition_revisions_agent_definitions_AgentDefinitio~",
                        column: x => x.AgentDefinitionId,
                        principalTable: "agent_definitions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "agent_messages",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    SessionId = table.Column<Guid>(type: "uuid", nullable: false),
                    OwnerUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    ParentMessageId = table.Column<Guid>(type: "uuid", nullable: true),
                    TurnId = table.Column<Guid>(type: "uuid", nullable: true),
                    Role = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    Content = table.Column<string>(type: "text", nullable: false),
                    Status = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false, defaultValue: "completed"),
                    StatusDetailJson = table.Column<string>(type: "jsonb", nullable: true),
                    TimingJson = table.Column<string>(type: "jsonb", nullable: true),
                    ToolCallsJson = table.Column<string>(type: "jsonb", nullable: true),
                    AttachmentsJson = table.Column<string>(type: "jsonb", nullable: true),
                    ProviderNameSnapshot = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    ModelSnapshot = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    TraceId = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    InputTokens = table.Column<long>(type: "bigint", nullable: true),
                    OutputTokens = table.Column<long>(type: "bigint", nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_agent_messages", x => x.Id);
                    table.ForeignKey(
                        name: "FK_agent_messages_agent_sessions_SessionId",
                        column: x => x.SessionId,
                        principalTable: "agent_sessions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "agent_session_history_items",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    SessionId = table.Column<Guid>(type: "uuid", nullable: false),
                    TurnId = table.Column<Guid>(type: "uuid", nullable: true),
                    Sequence = table.Column<int>(type: "integer", nullable: false),
                    Role = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    SerializedMessageJson = table.Column<string>(type: "text", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_agent_session_history_items", x => x.Id);
                    table.ForeignKey(
                        name: "FK_agent_session_history_items_agent_sessions_SessionId",
                        column: x => x.SessionId,
                        principalTable: "agent_sessions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "agent_workflow_checkpoints",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    WorkflowRunId = table.Column<Guid>(type: "uuid", nullable: false),
                    CheckpointId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    ParentCheckpointId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    StepIndex = table.Column<int>(type: "integer", nullable: false),
                    ExecutorId = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    PayloadJson = table.Column<string>(type: "jsonb", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_agent_workflow_checkpoints", x => x.Id);
                    table.ForeignKey(
                        name: "FK_agent_workflow_checkpoints_agent_workflow_runs_WorkflowRunId",
                        column: x => x.WorkflowRunId,
                        principalTable: "agent_workflow_runs",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "agent_message_feedbacks",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    MessageId = table.Column<Guid>(type: "uuid", nullable: false),
                    SessionId = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    Rating = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    Category = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    Comment = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    AgentNameSnapshot = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    ProviderNameSnapshot = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    ModelSnapshot = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_agent_message_feedbacks", x => x.Id);
                    table.ForeignKey(
                        name: "FK_agent_message_feedbacks_agent_messages_MessageId",
                        column: x => x.MessageId,
                        principalTable: "agent_messages",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_agent_alert_diagnoses_AlertIncidentId_CreatedAtUtc_Id",
                table: "agent_alert_diagnoses",
                columns: new[] { "AlertIncidentId", "CreatedAtUtc", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_agent_alert_diagnoses_Status_CreatedAtUtc",
                table: "agent_alert_diagnoses",
                columns: new[] { "Status", "CreatedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_agent_background_runs_active_session",
                table: "agent_background_runs",
                column: "SessionId",
                unique: true,
                filter: "\"SessionId\" IS NOT NULL AND \"Status\" IN ('Queued', 'Running')");

            migrationBuilder.CreateIndex(
                name: "IX_agent_background_runs_SessionId_CreatedAtUtc",
                table: "agent_background_runs",
                columns: new[] { "SessionId", "CreatedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_agent_background_runs_Status_UpdatedAtUtc",
                table: "agent_background_runs",
                columns: new[] { "Status", "UpdatedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_agent_background_runs_UserId_CreatedAtUtc",
                table: "agent_background_runs",
                columns: new[] { "UserId", "CreatedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_agent_background_runs_WorkflowRunId_CreatedAtUtc",
                table: "agent_background_runs",
                columns: new[] { "WorkflowRunId", "CreatedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_agent_definition_revisions_AgentDefinitionId_CreatedAtUtc",
                table: "agent_definition_revisions",
                columns: new[] { "AgentDefinitionId", "CreatedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_agent_definition_revisions_AgentDefinitionId_Version",
                table: "agent_definition_revisions",
                columns: new[] { "AgentDefinitionId", "Version" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_agent_definitions_DefaultProviderId",
                table: "agent_definitions",
                column: "DefaultProviderId");

            migrationBuilder.CreateIndex(
                name: "IX_agent_definitions_DisplayName",
                table: "agent_definitions",
                column: "DisplayName",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_agent_definitions_IsEnabled_SortOrder_DisplayName",
                table: "agent_definitions",
                columns: new[] { "IsEnabled", "SortOrder", "DisplayName" });

            migrationBuilder.CreateIndex(
                name: "IX_agent_definitions_Slug",
                table: "agent_definitions",
                column: "Slug",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_agent_guardrail_logs_CreatedAtUtc_Id",
                table: "agent_guardrail_logs",
                columns: new[] { "CreatedAtUtc", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_agent_guardrail_logs_Phase_Verdict_CreatedAtUtc",
                table: "agent_guardrail_logs",
                columns: new[] { "Phase", "Verdict", "CreatedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_agent_guardrail_logs_SessionId_CreatedAtUtc",
                table: "agent_guardrail_logs",
                columns: new[] { "SessionId", "CreatedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_agent_guardrail_rules_IsEnabled_Phase_Priority",
                table: "agent_guardrail_rules",
                columns: new[] { "IsEnabled", "Phase", "Priority" });

            migrationBuilder.CreateIndex(
                name: "IX_agent_guardrail_rules_Name",
                table: "agent_guardrail_rules",
                column: "Name",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_agent_mcp_servers_IsEnabled_SortOrder_Name",
                table: "agent_mcp_servers",
                columns: new[] { "IsEnabled", "SortOrder", "Name" });

            migrationBuilder.CreateIndex(
                name: "IX_agent_mcp_servers_Name",
                table: "agent_mcp_servers",
                column: "Name",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_agent_mcp_servers_Slug",
                table: "agent_mcp_servers",
                column: "Slug",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_agent_memories_Scope_ModuleKey_UpdatedAtUtc",
                table: "agent_memories",
                columns: new[] { "Scope", "ModuleKey", "UpdatedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_agent_memories_Scope_OwnerUserId_IsPinned_Importance_Update~",
                table: "agent_memories",
                columns: new[] { "Scope", "OwnerUserId", "IsPinned", "Importance", "UpdatedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_agent_message_feedbacks_MessageId_UserId",
                table: "agent_message_feedbacks",
                columns: new[] { "MessageId", "UserId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_agent_message_feedbacks_ProviderNameSnapshot_ModelSnapshot_~",
                table: "agent_message_feedbacks",
                columns: new[] { "ProviderNameSnapshot", "ModelSnapshot", "Rating", "CreatedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_agent_message_feedbacks_SessionId_CreatedAtUtc",
                table: "agent_message_feedbacks",
                columns: new[] { "SessionId", "CreatedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_agent_messages_OwnerUserId_SessionId",
                table: "agent_messages",
                columns: new[] { "OwnerUserId", "SessionId" });

            migrationBuilder.CreateIndex(
                name: "IX_agent_messages_SessionId_CreatedAtUtc_Id",
                table: "agent_messages",
                columns: new[] { "SessionId", "CreatedAtUtc", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_agent_messages_SessionId_ParentMessageId",
                table: "agent_messages",
                columns: new[] { "SessionId", "ParentMessageId" });

            migrationBuilder.CreateIndex(
                name: "IX_agent_messages_SessionId_TurnId",
                table: "agent_messages",
                columns: new[] { "SessionId", "TurnId" });

            migrationBuilder.CreateIndex(
                name: "IX_agent_ops_digests_CreatedAtUtc_Id",
                table: "agent_ops_digests",
                columns: new[] { "CreatedAtUtc", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_agent_ops_digests_Status_CreatedAtUtc",
                table: "agent_ops_digests",
                columns: new[] { "Status", "CreatedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_agent_providers_IsDefault",
                table: "agent_providers",
                column: "IsDefault",
                unique: true,
                filter: "\"IsDefault\" = true");

            migrationBuilder.CreateIndex(
                name: "IX_agent_providers_IsEnabled_SortOrder_Name",
                table: "agent_providers",
                columns: new[] { "IsEnabled", "SortOrder", "Name" });

            migrationBuilder.CreateIndex(
                name: "IX_agent_providers_Name",
                table: "agent_providers",
                column: "Name",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_agent_run_events_RunId_Seq",
                table: "agent_run_events",
                columns: new[] { "RunId", "Seq" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_agent_session_history_items_SessionId_Sequence",
                table: "agent_session_history_items",
                columns: new[] { "SessionId", "Sequence" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_agent_session_history_items_SessionId_TurnId_Sequence",
                table: "agent_session_history_items",
                columns: new[] { "SessionId", "TurnId", "Sequence" });

            migrationBuilder.CreateIndex(
                name: "IX_agent_sessions_OwnerUserId_AgentName",
                table: "agent_sessions",
                columns: new[] { "OwnerUserId", "AgentName" });

            migrationBuilder.CreateIndex(
                name: "IX_agent_sessions_OwnerUserId_UpdatedAtUtc_Id",
                table: "agent_sessions",
                columns: new[] { "OwnerUserId", "UpdatedAtUtc", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_agent_sessions_ProviderId",
                table: "agent_sessions",
                column: "ProviderId");

            migrationBuilder.CreateIndex(
                name: "IX_agent_skills_IsEnabled_SortOrder_Name",
                table: "agent_skills",
                columns: new[] { "IsEnabled", "SortOrder", "Name" });

            migrationBuilder.CreateIndex(
                name: "IX_agent_skills_Name",
                table: "agent_skills",
                column: "Name",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_agent_skills_Slug",
                table: "agent_skills",
                column: "Slug",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_agent_workflow_checkpoints_WorkflowRunId_CheckpointId",
                table: "agent_workflow_checkpoints",
                columns: new[] { "WorkflowRunId", "CheckpointId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_agent_workflow_checkpoints_WorkflowRunId_StepIndex",
                table: "agent_workflow_checkpoints",
                columns: new[] { "WorkflowRunId", "StepIndex" });

            migrationBuilder.CreateIndex(
                name: "IX_agent_workflow_runs_BackgroundRunId",
                table: "agent_workflow_runs",
                column: "BackgroundRunId");

            migrationBuilder.CreateIndex(
                name: "IX_agent_workflow_runs_Status_UpdatedAtUtc",
                table: "agent_workflow_runs",
                columns: new[] { "Status", "UpdatedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_agent_workflow_runs_UserId_CreatedAtUtc",
                table: "agent_workflow_runs",
                columns: new[] { "UserId", "CreatedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_agent_workflow_runs_WorkflowId_CreatedAtUtc",
                table: "agent_workflow_runs",
                columns: new[] { "WorkflowId", "CreatedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_agent_workflows_DisplayName",
                table: "agent_workflows",
                column: "DisplayName",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_agent_workflows_IsEnabled_SortOrder_DisplayName",
                table: "agent_workflows",
                columns: new[] { "IsEnabled", "SortOrder", "DisplayName" });

            migrationBuilder.CreateIndex(
                name: "IX_agent_workflows_Slug",
                table: "agent_workflows",
                column: "Slug",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "agent_alert_diagnoses");

            migrationBuilder.DropTable(
                name: "agent_definition_revisions");

            migrationBuilder.DropTable(
                name: "agent_guardrail_logs");

            migrationBuilder.DropTable(
                name: "agent_guardrail_rules");

            migrationBuilder.DropTable(
                name: "agent_mcp_servers");

            migrationBuilder.DropTable(
                name: "agent_memories");

            migrationBuilder.DropTable(
                name: "agent_message_feedbacks");

            migrationBuilder.DropTable(
                name: "agent_ops_digests");

            migrationBuilder.DropTable(
                name: "agent_run_events");

            migrationBuilder.DropTable(
                name: "agent_session_history_items");

            migrationBuilder.DropTable(
                name: "agent_skills");

            migrationBuilder.DropTable(
                name: "agent_workflow_checkpoints");

            migrationBuilder.DropTable(
                name: "module_agent_policies");

            migrationBuilder.DropTable(
                name: "agent_definitions");

            migrationBuilder.DropTable(
                name: "agent_messages");

            migrationBuilder.DropTable(
                name: "agent_background_runs");

            migrationBuilder.DropTable(
                name: "agent_workflow_runs");

            migrationBuilder.DropTable(
                name: "agent_sessions");

            migrationBuilder.DropTable(
                name: "agent_workflows");

            migrationBuilder.DropTable(
                name: "agent_providers");
        }
    }
}
