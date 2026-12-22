import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { App as AntdApp } from 'antd';
import { MemoryRouter } from 'react-router-dom';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import type * as AgentsApiModule from '@/features/agents/api';
import { AgentDigestsPage } from '@/features/agents/pages/AgentDigestsPage';
import type { AgentOpsDigestDetailDto, AgentOpsDigestSummaryDto } from '@/features/agents/types';
import { I18nProvider } from '@/shared/i18n';

const mockListDigests = vi.fn();
const mockGetDigestDetail = vi.fn();
const mockTriggerDigest = vi.fn();

vi.mock('@/features/agents/api', async (importOriginal) => {
  const actual = await importOriginal<typeof AgentsApiModule>();
  return {
    ...actual,
    agentsApi: {
      ...actual.agentsApi,
      listDigests: (...args: unknown[]) => mockListDigests(...args),
      getDigestDetail: (...args: unknown[]) => mockGetDigestDetail(...args),
      triggerDigest: (...args: unknown[]) => mockTriggerDigest(...args),
    },
  };
});

vi.mock('@/app/providers/AuthContext', () => ({
  useAuth: () => ({
    hasPermission: (code: string) => code === 'monitoring.read' || code === 'agents.manage',
  }),
}));

vi.mock('@/app/providers/UserPreferencesContext', () => ({
  useDisplayFormat: () => ({
    formatDateTime: (v: string) => v,
  }),
}));

const sampleSummary: AgentOpsDigestSummaryDto = {
  id: '01950000-0000-7000-8000-000000000401',
  triggerSource: 'Scheduled',
  triggeredByName: 'scheduler',
  status: 'Succeeded',
  title: '定时运维健康巡检日报（2026-12-18 UTC）',
  providerNameSnapshot: 'DeepSeek Prod',
  modelSnapshot: 'deepseek-chat',
  inputTokens: 300,
  outputTokens: 120,
  durationMs: 1850,
  errorCode: null,
  createdAtUtc: '2026-12-18T08:00:00Z',
  completedAtUtc: '2026-12-18T08:00:02Z',
};

const sampleDetail: AgentOpsDigestDetailDto = {
  ...sampleSummary,
  reportMarkdown: '## 总体健康评级\n健康\n核验通过。',
  stages: [
    { stage: 'collect', executorId: 'ops-collector', durationMs: 600, summaryPreview: 'ok' },
    { stage: 'analyze', executorId: 'ops-analyst', durationMs: 700, summaryPreview: 'ok' },
    { stage: 'review', executorId: 'ops-reviewer', durationMs: 550, summaryPreview: 'ok' },
  ],
  errorMessage: null,
  traceId: 'trace-digest-1',
};

describe('AgentDigestsPage', () => {
  beforeEach(() => {
    vi.clearAllMocks();
    mockListDigests.mockResolvedValue([sampleSummary]);
    mockGetDigestDetail.mockResolvedValue(sampleDetail);
    mockTriggerDigest.mockResolvedValue({
      digestId: sampleSummary.id,
      status: 'Pending',
      deduplicated: false,
    });
  });

  it('renders digest list, opens 3-stage workflow report drawer, and triggers manual run', async () => {
    const user = userEvent.setup();
    const qc = new QueryClient({ defaultOptions: { queries: { retry: false } } });

    render(
      <QueryClientProvider client={qc}>
        <I18nProvider locale="zh-CN">
          <AntdApp>
            <MemoryRouter>
              <AgentDigestsPage />
            </MemoryRouter>
          </AntdApp>
        </I18nProvider>
      </QueryClientProvider>,
    );

    await waitFor(() => {
      expect(screen.getByText(sampleSummary.title)).toBeInTheDocument();
    });

    await user.click(screen.getByTestId(`digest-view-btn-${sampleSummary.id}`));
    await waitFor(() => {
      expect(screen.getByText('数据采集 (ops-collector)')).toBeInTheDocument();
      expect(screen.getByText('证据审校 (ops-reviewer)')).toBeInTheDocument();
      expect(screen.getByText(/核验通过/)).toBeInTheDocument();
    });

    await user.click(screen.getByTestId('digest-trigger-btn'));
    await waitFor(() => {
      expect(mockTriggerDigest).toHaveBeenCalledTimes(1);
    });
  });
});
