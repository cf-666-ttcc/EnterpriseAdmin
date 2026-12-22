import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { App as AntdApp } from 'antd';
import { MemoryRouter } from 'react-router-dom';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import type * as AgentsApiModule from '@/features/agents/api';
import { AgentMarkdownViewer } from '@/features/agents/components/AgentMarkdownViewer';
import { AgentOverviewCard } from '@/features/agents/components/AgentOverviewCard';
import { AgentCopilotProvider } from '@/shared/agent/context';
import { I18nProvider } from '@/shared/i18n';

const mockListSessions = vi.fn();
const mockGetUsage = vi.fn();
const mockListDigests = vi.fn();

vi.mock('@/features/agents/api', async (importOriginal) => {
  const actual = await importOriginal<typeof AgentsApiModule>();
  return {
    ...actual,
    agentsApi: {
      ...actual.agentsApi,
      listSessions: (...args: unknown[]) => mockListSessions(...args),
      getUsage: (...args: unknown[]) => mockGetUsage(...args),
      listDigests: (...args: unknown[]) => mockListDigests(...args),
    },
  };
});

let mockModuleEnabled = true;
vi.mock('@/app/providers/AuthContext', () => ({
  useAuth: () => ({
    isModuleEnabled: (key: string) => (key === 'agents' ? mockModuleEnabled : true),
    hasPermission: (code: string) => code === 'agents.chat' || code === 'monitoring.read',
  }),
}));

vi.mock('@/app/providers/UserPreferencesContext', () => ({
  useDisplayFormat: () => ({
    formatDateTime: (v: string) => v,
  }),
}));

describe('AgentOverviewCard & AgentMarkdownViewer', () => {
  beforeEach(() => {
    vi.clearAllMocks();
    mockModuleEnabled = true;
    mockListSessions.mockResolvedValue([
      {
        id: 'sess-approval-1',
        agentName: 'ops-troubleshooter',
        title: '高风险清理待审批会话',
        providerId: 'prov-1',
        providerSource: 'db',
        providerNameSnapshot: 'DeepSeek',
        providerTypeSnapshot: 'OpenAICompatible',
        endpointHostSnapshot: 'api.deepseek.com',
        modelSnapshot: 'deepseek-chat',
        isProviderAvailable: true,
        providerUnavailableCode: null,
        messageCount: 4,
        hasPendingApproval: true,
        lastMessageAtUtc: '2026-12-20T08:00:00Z',
        createdAtUtc: '2026-12-20T08:00:00Z',
        updatedAtUtc: '2026-12-20T08:00:00Z',
        rowVersion: 'rv-1',
      },
    ]);
    mockGetUsage.mockResolvedValue({
      days: 7,
      scope: 'mine',
      totalSessions: 3,
      totalChatRuns: 8,
      totalDiagnosisRuns: 2,
      totalInputTokens: 4200,
      totalOutputTokens: 1300,
      todayUserTokensUsed: 5500,
      dailyUserTokenBudget: 20000,
      todayGlobalTokensUsed: 8000,
      dailyGlobalTokenBudget: 100000,
      byProviderModel: [],
      dailySeries: [],
    });
    mockListDigests.mockResolvedValue([
      {
        id: 'dig-1',
        triggerSource: 'Scheduled',
        triggeredByName: 'scheduler',
        status: 'Succeeded',
        title: '每日巡检简报 12-20',
        providerNameSnapshot: 'DeepSeek',
        modelSnapshot: 'deepseek-chat',
        inputTokens: 400,
        outputTokens: 150,
        durationMs: 1200,
        errorCode: null,
        createdAtUtc: '2026-12-20T02:00:00Z',
        completedAtUtc: '2026-12-20T02:00:02Z',
      },
    ]);
  });

  it('renders pending approval alert, token usage, and latest digest link on dashboard', async () => {
    const user = userEvent.setup();
    const qc = new QueryClient({ defaultOptions: { queries: { retry: false } } });

    render(
      <QueryClientProvider client={qc}>
        <I18nProvider locale="zh-CN">
          <AntdApp>
            <MemoryRouter>
              <AgentCopilotProvider>
                <AgentOverviewCard />
              </AgentCopilotProvider>
            </MemoryRouter>
          </AntdApp>
        </I18nProvider>
      </QueryClientProvider>,
    );

    await waitFor(() => {
      expect(screen.getByTestId('agent-overview-open-approval-btn')).toBeInTheDocument();
      expect(screen.getByText('每日巡检简报 12-20')).toBeInTheDocument();
    });

    await user.click(screen.getByTestId('agent-overview-open-copilot-btn'));
  });

  it('makes zero API requests when agents module is disabled', () => {
    mockModuleEnabled = false;
    const qc = new QueryClient({ defaultOptions: { queries: { retry: false } } });

    render(
      <QueryClientProvider client={qc}>
        <I18nProvider locale="zh-CN">
          <AntdApp>
            <MemoryRouter>
              <AgentOverviewCard />
            </MemoryRouter>
          </AntdApp>
        </I18nProvider>
      </QueryClientProvider>,
    );

    expect(screen.queryByTestId('agent-overview-card-inner')).not.toBeInTheDocument();
    expect(mockListSessions).not.toHaveBeenCalled();
    expect(mockGetUsage).not.toHaveBeenCalled();
    expect(mockListDigests).not.toHaveBeenCalled();
  });

  it('renders GFM tables and copyable code headers in AgentMarkdownViewer', () => {
    render(
      <I18nProvider locale="zh-CN">
        <AgentMarkdownViewer
          content={'### 巡检结论\n\n| 指标 | 状态 |\n| --- | --- |\n| PostgreSQL | 正常 |\n\n```sql\nSELECT 1;\n```'}
        />
      </I18nProvider>,
    );

    expect(screen.getByRole('heading', { name: '巡检结论' })).toBeInTheDocument();
    expect(screen.getByRole('table')).toBeInTheDocument();
    expect(screen.getByText('sql')).toBeInTheDocument();
    expect(screen.getByText('SELECT 1;')).toBeInTheDocument();
  });
});
