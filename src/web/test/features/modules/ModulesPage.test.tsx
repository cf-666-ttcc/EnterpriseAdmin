import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { App as AntdApp } from 'antd';
import { MemoryRouter } from 'react-router-dom';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import type * as ModulesApiModule from '@/features/modules/api';
import { ModulesPage } from '@/features/modules/pages/ModulesPage';
import type {
  ModuleAgentPolicyDto,
  ModuleStateChangePreviewDto,
  ModuleStatusDto,
} from '@/features/modules/types';
import { I18nProvider } from '@/shared/i18n';

const mockList = vi.fn();
const mockPreview = vi.fn();
const mockUpdateState = vi.fn();
const mockGetAgentPolicy = vi.fn();
const mockUpdateAgentPolicy = vi.fn();
const mockRefreshUser = vi.fn().mockResolvedValue(undefined);

vi.mock('@/features/modules/api', async (importOriginal) => {
  const actual = await importOriginal<typeof ModulesApiModule>();
  return {
    ...actual,
    modulesApi: {
      ...actual.modulesApi,
      list: (...args: unknown[]) => mockList(...args),
      preview: (...args: unknown[]) => mockPreview(...args),
      updateState: (...args: unknown[]) => mockUpdateState(...args),
      getAgentPolicy: (...args: unknown[]) => mockGetAgentPolicy(...args),
      updateAgentPolicy: (...args: unknown[]) => mockUpdateAgentPolicy(...args),
    },
  };
});

vi.mock('@/app/providers/AuthContext', () => ({
  useAuth: () => ({
    hasPermission: () => true,
    hasButton: () => true,
    refreshUser: mockRefreshUser,
  }),
}));

vi.mock('@/app/providers/UserPreferencesContext', () => ({
  useDisplayFormat: () => ({
    formatDateTime: (v: string) => v,
  }),
  useUserPreferences: () => ({
    getTablePreference: () => undefined,
    saveTablePreference: vi.fn(),
  }),
}));

const sampleModules: ModuleStatusDto[] = [
  {
    key: 'audit',
    name: '审计日志',
    version: '1.0.0',
    description: '审计与合规',
    isRequired: true,
    requiresRestart: false,
    status: 'Enabled',
    desiredStatus: 'Enabled',
    dependencies: ['core'],
    dependents: ['agents'],
    inFlightJobCount: 0,
    activeScheduleCount: 0,
    configHealthy: true,
    diagnostics: [],
    affectedMenus: ['menu.audit'],
    affectedJobTypes: [],
    affectedCards: [],
    updatedAtUtc: null,
    updatedByName: null,
    reason: null,
    rowVersion: 'v-audit',
    agentCapability: {
      hasDeclaredCapabilities: true,
      isAiEnabled: true,
      allowReadTools: true,
      allowWriteTools: false,
      forceApprovalForWriteTools: true,
      enableCopilotEntry: true,
      defaultAgentSlug: 'audit-compliance-reviewer',
      readToolCount: 2,
      writeToolCount: 0,
      activeToolCount: 2,
      disabledToolCount: 0,
      quickActionCount: 1,
      builtInAgentSlugs: [],
      hasPromptGuidance: true,
      hasCustomPrompt: false,
      promptInjectionMode: 'ActiveContextAndTools',
    },
  },
  {
    key: 'monitoring',
    name: '监控与告警',
    version: '1.0.0',
    description: '实时运行指标与告警',
    isRequired: false,
    requiresRestart: false,
    status: 'Enabled',
    desiredStatus: 'Enabled',
    dependencies: ['core', 'permissions'],
    dependents: [],
    inFlightJobCount: 0,
    activeScheduleCount: 0,
    configHealthy: true,
    diagnostics: [],
    affectedMenus: ['menu.audit'],
    affectedJobTypes: [],
    affectedCards: [],
    updatedAtUtc: null,
    updatedByName: null,
    reason: null,
    rowVersion: 'v-mon',
    agentCapability: {
      hasDeclaredCapabilities: true,
      isAiEnabled: true,
      allowReadTools: true,
      allowWriteTools: true,
      forceApprovalForWriteTools: true,
      enableCopilotEntry: true,
      defaultAgentSlug: 'ops-troubleshooter',
      readToolCount: 3,
      writeToolCount: 1,
      activeToolCount: 4,
      disabledToolCount: 0,
      quickActionCount: 2,
      builtInAgentSlugs: [],
      hasPromptGuidance: true,
      hasCustomPrompt: false,
      promptInjectionMode: 'ActiveContextAndTools',
    },
  },
];

const monitoringPolicy: ModuleAgentPolicyDto = {
  moduleKey: 'monitoring',
  moduleName: '监控与告警',
  isModuleEnabled: true,
  isAgentsModuleEnabled: true,
  hasDeclaredCapabilities: true,
  isAiEnabled: true,
  allowReadTools: true,
  allowWriteTools: true,
  forceApprovalForWriteTools: true,
  enableCopilotEntry: true,
  defaultAgentSlug: 'ops-troubleshooter',
  disabledToolNames: [],
  promptInstructions: null,
  defaultPromptGuidance: '监控与告警出厂默认规范',
  promptInjectionMode: 'ActiveContextAndTools',
  rowVersion: 'policy-v1',
  updatedAtUtc: null,
  updatedByName: null,
  tools: [
    {
      name: 'get_operational_overview',
      category: 'monitoring',
      description: '获取系统运行概况',
      requiredPermission: 'monitoring.read',
      isWriteOperation: false,
      isDisabledByPolicy: false,
      isEffectiveEnabled: true,
    },
    {
      name: 'acknowledge_alert',
      category: 'monitoring',
      description: '确认告警事件',
      requiredPermission: 'alerts.handle',
      isWriteOperation: true,
      isDisabledByPolicy: false,
      isEffectiveEnabled: true,
    },
  ],
  builtInAgentSlugs: [],
  availableAgents: [
    {
      slug: 'ops-troubleshooter',
      displayName: '系统运维排查助手',
      isBuiltIn: true,
    },
  ],
};

const monitoringDisablePreview: ModuleStateChangePreviewDto = {
  moduleKey: 'monitoring',
  currentState: 'Enabled',
  targetState: 'Disabled',
  canExecute: true,
  blockers: [],
  warnings: [],
  inFlightJobCount: 0,
  activeScheduleCount: 0,
  willDrain: false,
  willRequireRestart: false,
  affectedMenus: ['menu.monitoring'],
  affectedPermissions: ['monitoring.read'],
  affectedJobTypes: [],
  affectedCards: [],
  affectedAgentTools: ['get_operational_overview', 'acknowledge_alert'],
  affectedAgents: ['ops-troubleshooter'],
  rowVersion: 'v-mon',
};

function renderModulesPage() {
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
          <MemoryRouter initialEntries={['/system/modules']}>
            <ModulesPage />
          </MemoryRouter>
        </AntdApp>
      </I18nProvider>
    </QueryClientProvider>,
  );
}

describe('ModulesPage AI capability management', () => {
  beforeEach(() => {
    vi.clearAllMocks();
    mockList.mockResolvedValue(sampleModules);
    mockGetAgentPolicy.mockResolvedValue(monitoringPolicy);
    mockUpdateAgentPolicy.mockResolvedValue({
      ...monitoringPolicy,
      disabledToolNames: ['acknowledge_alert'],
      rowVersion: 'policy-v2',
    });
    mockPreview.mockResolvedValue(monitoringDisablePreview);
  });

  it('renders AI capability column and allows configuring AI policy with per-tool kill switch', async () => {
    const user = userEvent.setup();
    renderModulesPage();

    await waitFor(() => {
      expect(screen.getByTestId('module-ai-status-monitoring')).toBeInTheDocument();
      expect(screen.getByTestId('module-ai-status-audit')).toBeInTheDocument();
    });

    // Core modules also expose the AI Config button alongside Core Required badge
    expect(screen.getByTestId('module-ai-config-audit')).toBeInTheDocument();
    expect(screen.getByTestId('module-readonly-audit')).toBeInTheDocument();

    // Open monitoring AI policy drawer
    await user.click(screen.getByTestId('module-ai-config-monitoring'));

    await waitFor(() => {
      expect(screen.getByTestId('module-ai-kill-acknowledge_alert')).toBeInTheDocument();
      expect(screen.getByTestId('module-ai-prompt-textarea')).toBeInTheDocument();
    });

    // Fill built-in default prompt, insert {{user_name}} variable, kill-switch acknowledge_alert, and save
    await user.click(screen.getByTestId('module-ai-prompt-fill-default'));
    await user.click(screen.getByTestId('module-ai-prompt-var-user_name'));
    await user.click(screen.getByTestId('module-ai-kill-acknowledge_alert'));
    await user.click(screen.getByTestId('module-ai-policy-save-btn'));

    await waitFor(() => {
      expect(mockUpdateAgentPolicy).toHaveBeenCalledWith(
        'monitoring',
        expect.objectContaining({
          isAiEnabled: true,
          disabledToolNames: ['acknowledge_alert'],
          promptInstructions: '监控与告警出厂默认规范 {{user_name}}',
          promptInjectionMode: 'ActiveContextAndTools',
          rowVersion: 'policy-v1',
        }),
      );
    });
  });

  it('shows affected AI tools and agents inside the module toggle impact preview modal', async () => {
    const user = userEvent.setup();
    renderModulesPage();

    await waitFor(() => {
      expect(screen.getByTestId('module-disable-monitoring')).toBeInTheDocument();
    });

    await user.click(screen.getByTestId('module-disable-monitoring'));

    await waitFor(() => {
      expect(screen.getByTestId('module-preview-modal')).toBeInTheDocument();
      expect(screen.getByText('get_operational_overview')).toBeInTheDocument();
      expect(screen.getByText('acknowledge_alert')).toBeInTheDocument();
      expect(screen.getByText('ops-troubleshooter')).toBeInTheDocument();
    });
  });
});
