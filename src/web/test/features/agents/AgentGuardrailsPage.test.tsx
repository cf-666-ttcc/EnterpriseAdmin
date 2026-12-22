import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { App as AntdApp } from 'antd';
import { MemoryRouter } from 'react-router-dom';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import type * as AgentsApiModule from '@/features/agents/api';
import { AgentGuardrailsPage } from '@/features/agents/pages/AgentGuardrailsPage';
import { I18nProvider } from '@/shared/i18n';

const mockListGuardrailRules = vi.fn();
const mockListGuardrailLogs = vi.fn();
const mockEvaluateGuardrail = vi.fn();

vi.mock('@/features/agents/api', async (importOriginal) => {
  const actual = await importOriginal<typeof AgentsApiModule>();
  return {
    ...actual,
    agentsApi: {
      ...actual.agentsApi,
      listGuardrailRules: (...args: unknown[]) => mockListGuardrailRules(...args),
      listGuardrailLogs: (...args: unknown[]) => mockListGuardrailLogs(...args),
      evaluateGuardrail: (...args: unknown[]) => mockEvaluateGuardrail(...args),
    },
  };
});

vi.mock('@/app/providers/UserPreferencesContext', () => ({
  useDisplayFormat: () => ({
    formatDateTime: (v: string) => v,
  }),
}));

function renderPage() {
  const qc = new QueryClient({
    defaultOptions: { queries: { retry: false } },
  });
  return render(
    <QueryClientProvider client={qc}>
      <I18nProvider locale="zh-CN">
        <AntdApp>
          <MemoryRouter>
            <AgentGuardrailsPage />
          </MemoryRouter>
        </AntdApp>
      </I18nProvider>
    </QueryClientProvider>,
  );
}

describe('AgentGuardrailsPage', () => {
  beforeEach(() => {
    vi.clearAllMocks();
    mockListGuardrailRules.mockResolvedValue([
      {
        id: 'rule-1',
        name: '高风险认证缓存清理阻断',
        description: '禁止直接清理 auth 缓存区域',
        phase: 'PreToolCall',
        targetAgentSlug: null,
        toolNamePattern: 'evict_cache_region',
        condition: {
          matchMode: 'all',
          textRegex: null,
          keywords: [],
          argumentAssertions: [{ path: 'region', operator: '==', value: 'auth' }],
        },
        verdict: 'Deny',
        enforcementMode: 'Enforce',
        messageTemplate: '禁止自动清理认证缓存',
        priority: 10,
        isBuiltIn: true,
        isEnabled: true,
        createdAtUtc: '2026-12-19T08:00:00Z',
        updatedAtUtc: '2026-12-19T08:00:00Z',
        rowVersion: 'rv-1',
      },
    ]);
    mockListGuardrailLogs.mockResolvedValue([
      {
        id: 'log-1',
        ruleId: 'rule-1',
        ruleNameSnapshot: '高风险认证缓存清理阻断',
        phase: 'PreToolCall',
        verdict: 'Deny',
        enforcementMode: 'Enforce',
        wasEnforced: true,
        userId: 'u-1',
        userDisplayName: 'Admin',
        sessionId: 's-1',
        agentName: 'ops-troubleshooter',
        toolName: 'evict_cache_region',
        matchedDetail: 'region == auth',
        traceId: 'trace-1',
        createdAtUtc: '2026-12-19T08:05:00Z',
      },
    ]);
    mockEvaluateGuardrail.mockResolvedValue({
      matched: true,
      matchedRuleId: 'rule-1',
      matchedRuleName: '高风险认证缓存清理阻断',
      verdict: 'Deny',
      enforcementMode: 'Enforce',
      wouldEnforce: true,
      message: '禁止自动清理认证缓存',
      matchedDetail: 'region == auth',
    });
  });

  it('renders policy rules and runs simulator sandbox evaluation', async () => {
    const user = userEvent.setup();
    renderPage();

    expect(await screen.findByText('高风险认证缓存清理阻断')).toBeInTheDocument();

    await user.click(screen.getByRole('tab', { name: /模拟沙盒|Simulator/ }));
    await user.click(screen.getByTestId('guardrail-sim-run-btn'));

    await waitFor(() => {
      expect(mockEvaluateGuardrail).toHaveBeenCalledTimes(1);
    });
    expect(await screen.findByTestId('guardrail-sim-result')).toHaveTextContent('高风险认证缓存清理阻断');
  });
});
