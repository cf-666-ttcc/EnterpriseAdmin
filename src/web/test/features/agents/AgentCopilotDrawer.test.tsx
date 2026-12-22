import React, { useEffect } from 'react';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { App as AntdApp } from 'antd';
import { MemoryRouter } from 'react-router-dom';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import type * as AgentsApiModule from '@/features/agents/api';
import { AgentCopilotDrawer } from '@/features/agents/components/AgentCopilotDrawer';
import type {
  AgentCatalogResponseDto,
  AgentSessionDetailDto,
  AgentStreamCallbacks,
} from '@/features/agents/types';
import {
  AgentCopilotProvider,
  useAgentCopilot,
  useRegisterAgentContext,
  type OpenCopilotRequest,
} from '@/shared/agent/context';
import { I18nProvider } from '@/shared/i18n';

const mockGetCatalog = vi.fn();
const mockListSessions = vi.fn();
const mockCreateSession = vi.fn();
const mockGetSession = vi.fn();
const mockStartSessionRun = vi.fn();
const mockStreamRunEvents = vi.fn();
const mockGetActiveSessionRun = vi.fn();
const mockCancelRun = vi.fn();

vi.mock('@/features/agents/api', async (importOriginal) => {
  const actual = await importOriginal<typeof AgentsApiModule>();
  return {
    ...actual,
    agentsApi: {
      ...actual.agentsApi,
      getCatalog: (...args: unknown[]) => mockGetCatalog(...args),
      listSessions: (...args: unknown[]) => mockListSessions(...args),
      createSession: (...args: unknown[]) => mockCreateSession(...args),
      getSession: (...args: unknown[]) => mockGetSession(...args),
      startSessionRun: (...args: unknown[]) => mockStartSessionRun(...args),
      streamRunEvents: (...args: unknown[]) => mockStreamRunEvents(...args),
      getActiveSessionRun: (...args: unknown[]) => mockGetActiveSessionRun(...args),
      cancelRun: (...args: unknown[]) => mockCancelRun(...args),
    },
  };
});

vi.mock('@/app/providers/UserPreferencesContext', () => ({
  useDisplayFormat: () => ({
    formatDateTime: (v: string) => v,
  }),
}));

const providerId = '01950000-0000-7000-8000-000000000201';
const sessionId = '01950000-0000-7000-8000-000000000301';

const sampleCatalog: AgentCatalogResponseDto = {
  enabled: true,
  isConfigured: true,
  providerSource: 'db',
  defaultProviderId: providerId,
  defaultProviderName: 'DeepSeek',
  provider: 'OpenAICompatible',
  model: 'deepseek-chat',
  endpointHost: 'api.deepseek.com',
  unconfiguredReason: null,
  requireApprovalForWriteTools: true,
  contextCompactionEnabled: true,
  compactionTokenBudget: 24000,
  autoDiagnoseAlerts: false,
  outputRedactionEnabled: true,
  dailyUserTokenBudget: 100000,
  dailyGlobalTokenBudget: 500000,
  enabledMcpServerCount: 0,
  enabledSkillCount: 0,
  providers: [
    {
      id: providerId,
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
      suggestedPrompts: ['检查当前告警'],
      availableTools: [],
    },
  ],
  modulePolicies: {
    monitoring: {
      moduleKey: 'monitoring',
      isAiEnabled: true,
      enableCopilotEntry: true,
      defaultAgentSlug: 'ops-troubleshooter',
    },
  },
  quickActions: [
    {
      moduleKey: 'monitoring',
      code: 'monitoring.ai_triage_alerts',
      titleKey: 'agents.quickActionMonitoringAlerts',
      targetRoutePattern: '/operations/alerts',
      defaultAgentSlug: 'ops-troubleshooter',
      promptTemplate: '排查当前活跃告警并给出根因',
      autoSend: true,
    },
  ],
};

const emptySession: AgentSessionDetailDto = {
  id: sessionId,
  agentName: 'ops-troubleshooter',
  title: '新对话',
  providerId,
  providerSource: 'db',
  providerNameSnapshot: 'DeepSeek',
  providerTypeSnapshot: 'OpenAICompatible',
  endpointHostSnapshot: 'api.deepseek.com',
  modelSnapshot: 'deepseek-chat',
  isProviderAvailable: true,
  providerUnavailableCode: null,
  contextWindowTokens: 64000,
  effectiveCompactionTokenBudget: 24000,
  messageCount: 0,
  pendingApprovals: [],
  todos: [],
  lastMessageAtUtc: null,
  createdAtUtc: '2026-12-19T00:00:00Z',
  updatedAtUtc: '2026-12-19T00:00:00Z',
  rowVersion: 'rv-1',
  messages: [],
};

const CopilotHarness: React.FC<{ initialRequest?: OpenCopilotRequest }> = ({ initialRequest }) => {
  const copilot = useAgentCopilot();
  useRegisterAgentContext({
    moduleKey: 'monitoring',
    routePath: '/operations/alerts',
    entityType: 'AlertIncident',
    entityId: 'alert-42',
    title: 'High CPU Utilization',
  });

  useEffect(() => {
    copilot?.openCopilot(initialRequest);
    // Open once on mount for test harness
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);

  return <AgentCopilotDrawer />;
};

function renderCopilot(initialRequest?: OpenCopilotRequest) {
  const qc = new QueryClient({
    defaultOptions: {
      queries: { retry: false },
      mutations: { retry: false },
    },
  });

  return render(
    <QueryClientProvider client={qc}>
      <I18nProvider locale="zh-CN">
        <AntdApp>
          <MemoryRouter initialEntries={['/operations/alerts']}>
            <AgentCopilotProvider>
              <CopilotHarness initialRequest={initialRequest} />
            </AgentCopilotProvider>
          </MemoryRouter>
        </AntdApp>
      </I18nProvider>
    </QueryClientProvider>,
  );
}

describe('AgentCopilotDrawer', () => {
  beforeEach(() => {
    vi.clearAllMocks();
    mockGetCatalog.mockResolvedValue(sampleCatalog);
    mockListSessions.mockResolvedValue([]);
    mockCreateSession.mockResolvedValue(emptySession);
    mockGetSession.mockResolvedValue(emptySession);
    mockGetActiveSessionRun.mockResolvedValue(null);
    mockStartSessionRun.mockResolvedValue({
      id: '01950000-0000-7000-8000-000000009101',
      runKind: 'ChatMessage',
      sessionId,
      workflowRunId: null,
      userId: 'user-1',
      userDisplayName: 'Admin',
      agentName: 'ops-troubleshooter',
      status: 'Running',
      lastEventSeq: 0,
      errorCode: null,
      errorMessage: null,
      traceId: 'trace-copilot-1',
      createdAtUtc: '2026-12-19T00:00:00Z',
      startedAtUtc: '2026-12-19T00:00:00Z',
      completedAtUtc: null,
      updatedAtUtc: '2026-12-19T00:00:00Z',
      rowVersion: 'rv-run-1',
    });
    mockStreamRunEvents.mockImplementation(
      async (_runId: string, callbacks: AgentStreamCallbacks) => {
        callbacks.onTextDelta?.({ delta: '已完成告警根因分析' });
        callbacks.onRunCompleted?.({
          sessionId,
          rowVersion: 'rv-2',
          messageId: 'm-1',
          inputTokens: 100,
          outputTokens: 40,
          pendingApprovals: [],
          completedAtUtc: '2026-12-19T00:00:02Z',
        });
        return 2;
      },
    );
  });

  it('displays registered page context and sends pageContext when invoking a route quick action', async () => {
    const user = userEvent.setup();
    renderCopilot();

    await waitFor(() => {
      expect(screen.getByTestId('copilot-context-pill')).toHaveTextContent('High CPU Utilization');
      expect(screen.getByTestId('copilot-quick-action-monitoring.ai_triage_alerts')).toBeInTheDocument();
    });

    await user.click(screen.getByTestId('copilot-quick-action-monitoring.ai_triage_alerts'));

    await waitFor(() => {
      expect(mockCreateSession).toHaveBeenCalledWith(
        expect.objectContaining({ agentName: 'ops-troubleshooter' }),
      );
      expect(mockStartSessionRun).toHaveBeenCalledWith(
        sessionId,
        expect.objectContaining({
          message: '排查当前活跃告警并给出根因',
          pageContext: expect.objectContaining({
            moduleKey: 'monitoring',
            routePath: '/operations/alerts',
            entityType: 'AlertIncident',
            entityId: 'alert-42',
            titleHint: 'High CPU Utilization',
          }),
        }),
      );
      expect(mockStreamRunEvents).toHaveBeenCalledWith(
        '01950000-0000-7000-8000-000000009101',
        expect.any(Object),
        expect.objectContaining({ afterSeq: 0 }),
      );
    });
  });

  it('shows pending prompt banner when opened with autoSend=false and sends on click', async () => {
    const user = userEvent.setup();
    renderCopilot({
      agentSlug: 'ops-troubleshooter',
      prompt: '请深度排查告警 alert-42',
      autoSend: false,
    });

    await waitFor(() => {
      expect(screen.getByTestId('copilot-pending-prompt')).toBeInTheDocument();
    });

    await user.click(screen.getByTestId('copilot-send-pending-btn'));

    await waitFor(() => {
      expect(mockStartSessionRun).toHaveBeenCalledWith(
        sessionId,
        expect.objectContaining({
          message: '请深度排查告警 alert-42',
          pageContext: expect.objectContaining({
            entityType: 'AlertIncident',
            entityId: 'alert-42',
          }),
        }),
      );
    });
  });

  it('auto-expands live todos during streaming and lets user switch to a recent session', async () => {
    const user = userEvent.setup();
    const recentSessionId = '01950000-0000-7000-8000-000000000399';
    mockListSessions.mockResolvedValue([
      {
        id: recentSessionId,
        agentName: 'ops-troubleshooter',
        title: '历史慢查询排查会话',
        providerId,
        providerSource: 'db',
        providerNameSnapshot: 'DeepSeek',
        providerTypeSnapshot: 'OpenAICompatible',
        endpointHostSnapshot: 'api.deepseek.com',
        modelSnapshot: 'deepseek-chat',
        isProviderAvailable: true,
        providerUnavailableCode: null,
        messageCount: 2,
        hasPendingApproval: true,
        lastMessageAtUtc: '2026-12-19T00:00:00Z',
        createdAtUtc: '2026-12-19T00:00:00Z',
        updatedAtUtc: '2026-12-19T00:00:00Z',
        rowVersion: 'rv-recent',
      },
    ]);
    mockGetSession.mockImplementation(async (id: string) =>
      id === recentSessionId
        ? {
            ...emptySession,
            id: recentSessionId,
            title: '历史慢查询排查会话',
            todos: [{ id: 1, title: '检查连接数峰值', description: null, isComplete: false }],
          }
        : emptySession,
    );

    renderCopilot();

    const recentBtn = await screen.findByTestId('copilot-recent-sessions-btn');
    await user.click(recentBtn);

    const menuOption = await screen.findByText('历史慢查询排查会话');
    await user.click(menuOption);

    await waitFor(() => {
      expect(mockGetSession).toHaveBeenCalledWith(recentSessionId, expect.anything());
      expect(screen.getByTestId('agent-todo-panel')).toHaveTextContent('检查连接数峰值');
      expect(screen.getByTestId('copilot-todo-toggle-btn')).toBeInTheDocument();
    });
  });
});
