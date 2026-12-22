import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { App as AntdApp } from 'antd';
import { MemoryRouter } from 'react-router-dom';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import type * as AgentsApiModule from '@/features/agents/api';
import { AgentWorkflowsPage } from '@/features/agents/pages/AgentWorkflowsPage';
import type {
  AgentCatalogResponseDto,
  AgentStreamCallbacks,
  AgentWorkflowDetailDto,
  AgentWorkflowRunDetailDto,
  AgentWorkflowSummaryDto,
} from '@/features/agents/types';
import { I18nProvider } from '@/shared/i18n';

const mockGetCatalog = vi.fn();
const mockListWorkflows = vi.fn();
const mockGetWorkflow = vi.fn();
const mockListWorkflowRuns = vi.fn();
const mockGetWorkflowRun = vi.fn();
const mockStartWorkflowRun = vi.fn();
const mockSubmitWorkflowApproval = vi.fn();
const mockResumeWorkflowCheckpoint = vi.fn();
const mockStreamRunEvents = vi.fn();

vi.mock('@/features/agents/api', async (importOriginal) => {
  const actual = await importOriginal<typeof AgentsApiModule>();
  return {
    ...actual,
    agentsApi: {
      ...actual.agentsApi,
      getCatalog: (...args: unknown[]) => mockGetCatalog(...args),
      listWorkflows: (...args: unknown[]) => mockListWorkflows(...args),
      getWorkflow: (...args: unknown[]) => mockGetWorkflow(...args),
      listWorkflowRuns: (...args: unknown[]) => mockListWorkflowRuns(...args),
      getWorkflowRun: (...args: unknown[]) => mockGetWorkflowRun(...args),
      startWorkflowRun: (...args: unknown[]) => mockStartWorkflowRun(...args),
      submitWorkflowApproval: (...args: unknown[]) => mockSubmitWorkflowApproval(...args),
      resumeWorkflowCheckpoint: (...args: unknown[]) => mockResumeWorkflowCheckpoint(...args),
      streamRunEvents: (...args: unknown[]) => mockStreamRunEvents(...args),
    },
  };
});

vi.mock('@/app/providers/AuthContext', () => ({
  useAuth: () => ({
    hasPermission: (code: string) => code === 'agents.chat' || code === 'agents.manage',
  }),
}));

vi.mock('@/app/providers/UserPreferencesContext', () => ({
  useDisplayFormat: () => ({
    formatDateTime: (v: string) => v,
  }),
}));

const workflowId = '01950000-0000-7000-8000-000000008001';
const runId = '01950000-0000-7000-8000-000000008101';
const bgRunId = '01950000-0000-7000-8000-000000008201';

const sampleCatalog: AgentCatalogResponseDto = {
  enabled: true,
  isConfigured: true,
  providerSource: 'db',
  defaultProviderId: 'prov-1',
  defaultProviderName: 'DeepSeek',
  provider: 'OpenAICompatible',
  model: 'deepseek-chat',
  endpointHost: 'api.deepseek.com',
  unconfiguredReason: null,
  requireApprovalForWriteTools: true,
  contextCompactionEnabled: true,
  compactionTokenBudget: 24000,
  autoDiagnoseAlerts: true,
  outputRedactionEnabled: true,
  dailyUserTokenBudget: 100000,
  dailyGlobalTokenBudget: 500000,
  enabledMcpServerCount: 0,
  enabledSkillCount: 0,
  providers: [
    {
      id: 'prov-1',
      name: 'DeepSeek',
      providerType: 'OpenAICompatible',
      endpointHost: 'api.deepseek.com',
      defaultModel: 'deepseek-chat',
      models: ['deepseek-chat'],
      isDefault: true,
      contextWindowTokens: 64000,
    },
  ],
  agents: [
    {
      name: 'ops-troubleshooter',
      displayName: '系统运维排查助手',
      description: '运维排障助手',
      suggestedPrompts: [],
      availableTools: [],
    },
    {
      name: 'audit-compliance-analyst',
      displayName: '安全与审计合规分析师',
      description: '审计分析助手',
      suggestedPrompts: [],
      availableTools: [],
    },
  ],
};

const sampleWorkflowSummary: AgentWorkflowSummaryDto = {
  id: workflowId,
  slug: 'ops-incident-war-room',
  displayName: '故障应急指挥室',
  description: '运维诊断与合规审核串行协同工作流',
  pattern: 'Sequential',
  nodeCount: 2,
  hasApprovalGate: true,
  requiredPermission: null,
  isBuiltIn: true,
  isEnabled: true,
  sortOrder: 10,
  runCount: 1,
  createdAtUtc: '2026-12-19T08:00:00Z',
  updatedAtUtc: '2026-12-19T08:00:00Z',
  rowVersion: 'rv-wf-1',
};

const sampleWorkflowDetail: AgentWorkflowDetailDto = {
  ...sampleWorkflowSummary,
  graph: {
    nodes: [
      {
        nodeId: 'ops_triage',
        agentSlug: 'ops-troubleshooter',
        displayName: '运维现场诊断',
        requireApprovalBefore: false,
      },
      {
        nodeId: 'audit_review',
        agentSlug: 'audit-compliance-analyst',
        displayName: '安全合规复核',
        requireApprovalBefore: true,
        approvalPrompt: '请确认运维诊断结论后再进入安全合规复核阶段',
      },
    ],
    edges: [],
    maxIterations: 6,
  },
  mermaidPreview: 'flowchart LR\n  ops_triage --> gate_audit_review --> audit_review',
};

const waitingRunDetail: AgentWorkflowRunDetailDto = {
  id: runId,
  workflowId,
  workflowSlug: 'ops-incident-war-room',
  workflowNameSnapshot: '故障应急指挥室',
  patternSnapshot: 'Sequential',
  userId: 'user-1',
  userDisplayName: 'Admin',
  prompt: '排查生产数据库高延迟',
  status: 'WaitingApproval',
  backgroundRunId: bgRunId,
  providerNameSnapshot: 'DeepSeek',
  modelSnapshot: 'deepseek-chat',
  mermaidGraph: sampleWorkflowDetail.mermaidPreview,
  graphSnapshot: sampleWorkflowDetail.graph,
  stages: [
    {
      nodeId: 'ops_triage',
      agentSlug: 'ops-troubleshooter',
      displayName: '运维现场诊断',
      status: 'Completed',
      durationMs: 1200,
      outputPreview: '检测到慢查询堆积',
      fullOutput: '检测到慢查询堆积，建议先复核。',
      startedAtUtc: '2026-12-19T08:01:00Z',
      completedAtUtc: '2026-12-19T08:01:01Z',
    },
    {
      nodeId: 'audit_review',
      agentSlug: 'audit-compliance-analyst',
      displayName: '安全合规复核',
      status: 'WaitingApproval',
      durationMs: null,
      outputPreview: null,
      fullOutput: null,
      startedAtUtc: null,
      completedAtUtc: null,
    },
  ],
  pendingApproval: {
    requestId: 'req-stage-1',
    kind: 'StageGate',
    portId: 'gate_audit_review',
    targetNodeId: 'audit_review',
    targetDisplayName: '安全合规复核',
    prompt: '请确认运维诊断结论后再进入安全合规复核阶段',
    toolName: null,
    argumentsJson: null,
    previousSummary: '检测到慢查询堆积',
    checkpointId: 'cp-0001-abcdef',
    createdAtUtc: '2026-12-19T08:01:02Z',
  },
  checkpoints: [
    {
      id: 'cp-row-1',
      checkpointId: 'cp-0001-abcdef',
      parentCheckpointId: null,
      stepIndex: 1,
      executorId: 'ops_triage',
      createdAtUtc: '2026-12-19T08:01:01Z',
    },
  ],
  latestCheckpointId: 'cp-0001-abcdef',
  finalOutputMarkdown: null,
  totalInputTokens: 500,
  totalOutputTokens: 120,
  durationMs: 1200,
  traceId: 'trace-wf-1',
  errorCode: null,
  errorMessage: null,
  createdAtUtc: '2026-12-19T08:01:00Z',
  completedAtUtc: null,
  updatedAtUtc: '2026-12-19T08:01:02Z',
  rowVersion: 'rv-run-1',
};

function renderPage(initialEntry = '/agents/workflows') {
  const qc = new QueryClient({
    defaultOptions: { queries: { retry: false }, mutations: { retry: false } },
  });
  return render(
    <QueryClientProvider client={qc}>
      <I18nProvider locale="zh-CN">
        <AntdApp>
          <MemoryRouter initialEntries={[initialEntry]}>
            <AgentWorkflowsPage />
          </MemoryRouter>
        </AntdApp>
      </I18nProvider>
    </QueryClientProvider>,
  );
}

describe('AgentWorkflowsPage', () => {
  beforeEach(() => {
    vi.clearAllMocks();
    mockGetCatalog.mockResolvedValue(sampleCatalog);
    mockListWorkflows.mockResolvedValue([sampleWorkflowSummary]);
    mockGetWorkflow.mockResolvedValue(sampleWorkflowDetail);
    mockListWorkflowRuns.mockResolvedValue([]);
    mockGetWorkflowRun.mockResolvedValue(waitingRunDetail);
    mockStartWorkflowRun.mockResolvedValue({
      ...waitingRunDetail,
      status: 'Running',
      pendingApproval: null,
    });
    mockSubmitWorkflowApproval.mockResolvedValue({
      ...waitingRunDetail,
      status: 'Completed',
      pendingApproval: null,
      finalOutputMarkdown: '已完成安全合规复核，无异常。',
    });
    mockResumeWorkflowCheckpoint.mockResolvedValue({
      ...waitingRunDetail,
      status: 'Running',
      pendingApproval: null,
    });
    mockStreamRunEvents.mockImplementation(
      async (_bgId: string, callbacks: AgentStreamCallbacks) => {
        callbacks.onWorkflowStageStarted?.({
          workflowRunId: runId,
          nodeId: 'ops_triage',
          displayName: '运维现场诊断',
          executorId: 'ops_triage',
        });
        callbacks.onTextDelta?.({ nodeId: 'ops_triage', delta: '检测到慢查询堆积' });
        callbacks.onWorkflowApprovalRequired?.(waitingRunDetail.pendingApproval!);
        return 3;
      },
    );
  });

  it('lists workflow templates, starts a background workflow run, and renders live topology', async () => {
    const user = userEvent.setup();
    renderPage();

    const runBtn = await screen.findByTestId('workflow-run-btn-ops-incident-war-room');
    await user.click(runBtn);

    const promptInput = await screen.findByTestId('workflow-run-prompt-input');
    expect(screen.getByTestId('workflow-graph-canvas')).toBeInTheDocument();

    await user.type(promptInput, '排查生产数据库高延迟');
    await user.click(screen.getByTestId('workflow-run-start-btn'));

    await waitFor(() => {
      expect(mockStartWorkflowRun).toHaveBeenCalledWith(
        workflowId,
        expect.objectContaining({ prompt: '排查生产数据库高延迟' }),
      );
      expect(mockStreamRunEvents).toHaveBeenCalledWith(
        bgRunId,
        expect.any(Object),
        expect.objectContaining({ afterSeq: 0 }),
      );
    });
  });

  it('deep-links via ?runId= directly to HITL approval card and approves resume from Checkpoint', async () => {
    const user = userEvent.setup();
    renderPage(`/agents/workflows?runId=${runId}`);

    await waitFor(() => {
      expect(screen.getByTestId('workflow-approval-card')).toBeInTheDocument();
      expect(screen.getByTestId('workflow-node-ops_triage')).toBeInTheDocument();
      expect(screen.getByTestId('workflow-node-audit_review')).toBeInTheDocument();
    });

    await user.click(screen.getByTestId('workflow-approve-btn'));

    await waitFor(() => {
      expect(mockSubmitWorkflowApproval).toHaveBeenCalledWith(
        runId,
        expect.objectContaining({
          requestId: 'req-stage-1',
          approved: true,
          rowVersion: 'rv-run-1',
        }),
      );
    });
  });
});
