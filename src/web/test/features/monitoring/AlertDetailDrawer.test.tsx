import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { App as AntdApp } from 'antd';
import { MemoryRouter } from 'react-router-dom';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import type * as AgentsApiModule from '@/features/agents/api';
import type { AgentAlertDiagnosisDto } from '@/features/agents/types';
import { AlertDetailDrawer } from '@/features/monitoring/components/AlertDetailDrawer';
import type * as MonitoringApiModule from '@/features/monitoring/api';
import { I18nProvider } from '@/shared/i18n';

const mockGetAlertDetail = vi.fn();
const mockGetAlertDiagnoses = vi.fn();
const mockTriggerAlertDiagnosis = vi.fn();

vi.mock('@/features/monitoring/api', async (importOriginal) => {
  const actual = await importOriginal<typeof MonitoringApiModule>();
  return {
    ...actual,
    monitoringApi: {
      ...actual.monitoringApi,
      getAlertDetail: (...args: unknown[]) => mockGetAlertDetail(...args),
    },
  };
});

vi.mock('@/features/agents/api', async (importOriginal) => {
  const actual = await importOriginal<typeof AgentsApiModule>();
  return {
    ...actual,
    agentsApi: {
      ...actual.agentsApi,
      getAlertDiagnoses: (...args: unknown[]) => mockGetAlertDiagnoses(...args),
      triggerAlertDiagnosis: (...args: unknown[]) => mockTriggerAlertDiagnosis(...args),
    },
  };
});

const mockHasPermission = (code: string) =>
  code === 'monitoring.read' || code === 'agents.chat' || code === 'logging.read';

vi.mock('@/app/providers/AuthContext', () => ({
  useAuth: () => ({
    hasPermission: mockHasPermission,
  }),
  useAuthAccess: () => ({
    hasPermission: mockHasPermission,
  }),
}));

vi.mock('@/app/providers/UserPreferencesContext', () => ({
  useDisplayFormat: () => ({
    formatDateTime: (v: string) => v,
  }),
}));

const alertId = '01950000-0000-7000-8000-000000000301';

const sampleDiagnosis: AgentAlertDiagnosisDto = {
  id: '01950000-0000-7000-8000-000000000302',
  alertIncidentId: alertId,
  triggerSource: 'AutoEvent',
  triggeredByName: null,
  status: 'Succeeded',
  providerNameSnapshot: 'DeepSeek Prod',
  modelSnapshot: 'deepseek-chat',
  summary: 'API 5xx 飙升至 8.2%',
  probableRootCause: '数据库连接池饱和导致上游请求超时',
  confidence: 'High',
  impactAssessment: '影响写接口响应',
  evidenceItems: ['5xx 错误率 8.2% >= 5%'],
  recommendedActions: ['排查 PostgreSQL 慢查询'],
  relatedTraceIds: ['trace-alert-99'],
  errorCode: null,
  errorMessage: null,
  inputTokens: 340,
  outputTokens: 150,
  durationMs: 920,
  traceId: 'trace-alert-99',
  createdAtUtc: '2026-12-18T12:00:00Z',
  completedAtUtc: '2026-12-18T12:00:01Z',
};

describe('AlertDetailDrawer AI Root-Cause Diagnosis', () => {
  beforeEach(() => {
    vi.clearAllMocks();
    mockGetAlertDetail.mockResolvedValue({
      id: alertId,
      ruleId: '01950000-0000-7000-8000-000000000300',
      ruleKey: 'api_5xx_rate',
      ruleName: 'API 5xx 错误率过高',
      scope: 'api',
      metricKey: 'api.5xx_rate',
      unit: '%',
      severity: 'Critical',
      status: 'Active',
      dataSource: 'in-process:api-window',
      triggeredAtUtc: '2026-12-18T12:00:00Z',
      lastSampleAtUtc: '2026-12-18T12:00:00Z',
      lastObservedAtUtc: '2026-12-18T12:00:00Z',
      lastObservedValue: 8.2,
      sampleCount: 60,
      thresholdSnapshot: 5,
      comparisonOperatorSnapshot: '>=',
      triggerReason: '5xx error rate reached 8.2%',
      acknowledgedByName: null,
      acknowledgedAtUtc: null,
      acknowledgeNote: null,
      resolvedAtUtc: null,
      resolvedReason: null,
      evaluationPausedReason: null,
      rowVersion: '11111111-1111-1111-1111-111111111111',
      auditCorrelation: {
        resourceType: 'AlertIncident',
        resourceId: alertId,
        traceId: 'trace-alert-99',
        auditEventId: null,
        auditRefType: null,
        auditRefId: null,
        auditDetailLinkEnabled: false,
        integrationHint: 'Trace linked',
      },
    });
    mockGetAlertDiagnoses.mockResolvedValue([sampleDiagnosis]);
    mockTriggerAlertDiagnosis.mockResolvedValue({
      diagnosisId: sampleDiagnosis.id,
      alertIncidentId: alertId,
      status: 'Pending',
      deduplicated: false,
    });
  });

  it('displays structured AI diagnosis report and triggers async re-diagnosis', async () => {
    const user = userEvent.setup();
    const qc = new QueryClient({ defaultOptions: { queries: { retry: false } } });

    render(
      <QueryClientProvider client={qc}>
        <I18nProvider locale="zh-CN">
          <AntdApp>
            <MemoryRouter>
              <AlertDetailDrawer incidentId={alertId} open onClose={() => {}} />
            </MemoryRouter>
          </AntdApp>
        </I18nProvider>
      </QueryClientProvider>,
    );

    await waitFor(() => {
      expect(screen.getByTestId('alert-ai-diagnosis-card')).toBeInTheDocument();
      expect(screen.getByText('API 5xx 飙升至 8.2%')).toBeInTheDocument();
      expect(screen.getByText('数据库连接池饱和导致上游请求超时')).toBeInTheDocument();
      expect(screen.getByText('排查 PostgreSQL 慢查询')).toBeInTheDocument();
    });

    await user.click(screen.getByTestId('alert-trigger-ai-diagnosis-btn'));

    await waitFor(() => {
      expect(mockTriggerAlertDiagnosis).toHaveBeenCalledWith(alertId);
    });
  });

  it('switches between multiple historical AI diagnosis records', async () => {
    const user = userEvent.setup();
    const olderDiagnosis: AgentAlertDiagnosisDto = {
      ...sampleDiagnosis,
      id: '01950000-0000-7000-8000-000000000399',
      summary: '首次触发：缓存预热期间短时毛刺',
      probableRootCause: '冷启动连接建立耗时偏高',
      createdAtUtc: '2026-12-18T10:00:00Z',
      completedAtUtc: '2026-12-18T10:00:01Z',
    };
    mockGetAlertDiagnoses.mockResolvedValue([sampleDiagnosis, olderDiagnosis]);

    const qc = new QueryClient({ defaultOptions: { queries: { retry: false } } });
    render(
      <QueryClientProvider client={qc}>
        <I18nProvider locale="zh-CN">
          <AntdApp>
            <MemoryRouter>
              <AlertDetailDrawer incidentId={alertId} open onClose={() => {}} />
            </MemoryRouter>
          </AntdApp>
        </I18nProvider>
      </QueryClientProvider>,
    );

    expect(await screen.findByText('API 5xx 飙升至 8.2%')).toBeInTheDocument();
    const historySelect = screen.getByRole('combobox', { name: /历史诊断记录/ });
    await user.click(historySelect);

    const olderOption = await screen.findByText(/2026-12-18T10:00:01Z/);
    await user.click(olderOption);

    await waitFor(() => {
      expect(screen.getByText('首次触发：缓存预热期间短时毛刺')).toBeInTheDocument();
    });
  });
});
