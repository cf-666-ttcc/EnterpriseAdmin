import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { App as AntdApp } from 'antd';
import { MemoryRouter } from 'react-router-dom';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import type * as AgentsApiModule from '@/features/agents/api';
import { AgentDefinitionsPage } from '@/features/agents/pages/AgentDefinitionsPage';
import type {
  AgentDefinitionDetailDto,
  AgentDefinitionRevisionDto,
  AgentDefinitionSummaryDto,
  AgentToolingCatalogResponseDto,
} from '@/features/agents/types';
import { I18nProvider } from '@/shared/i18n';

const mockListDefinitions = vi.fn();
const mockGetDefinition = vi.fn();
const mockGetToolingCatalog = vi.fn();
const mockCreateDefinition = vi.fn();
const mockUpdateDefinition = vi.fn();
const mockCloneDefinition = vi.fn();
const mockResetBuiltInDefinition = vi.fn();
const mockDeleteDefinition = vi.fn();
const mockListDefinitionRevisions = vi.fn();
const mockRollbackDefinition = vi.fn();
const mockExportDefinition = vi.fn();
const mockImportDefinition = vi.fn();

vi.mock('@/features/agents/api', async (importOriginal) => {
  const actual = await importOriginal<typeof AgentsApiModule>();
  return {
    ...actual,
    agentsApi: {
      ...actual.agentsApi,
      listDefinitions: (...args: unknown[]) => mockListDefinitions(...args),
      getDefinition: (...args: unknown[]) => mockGetDefinition(...args),
      getToolingCatalog: (...args: unknown[]) => mockGetToolingCatalog(...args),
      createDefinition: (...args: unknown[]) => mockCreateDefinition(...args),
      updateDefinition: (...args: unknown[]) => mockUpdateDefinition(...args),
      cloneDefinition: (...args: unknown[]) => mockCloneDefinition(...args),
      resetBuiltInDefinition: (...args: unknown[]) => mockResetBuiltInDefinition(...args),
      deleteDefinition: (...args: unknown[]) => mockDeleteDefinition(...args),
      listDefinitionRevisions: (...args: unknown[]) => mockListDefinitionRevisions(...args),
      rollbackDefinition: (...args: unknown[]) => mockRollbackDefinition(...args),
      exportDefinition: (...args: unknown[]) => mockExportDefinition(...args),
      importDefinition: (...args: unknown[]) => mockImportDefinition(...args),
    },
  };
});

const builtInId = '01950000-0000-7000-8000-000000000501';
const customId = '01950000-0000-7000-8000-000000000502';
const providerId = '01950000-0000-7000-8000-000000000101';

const sampleDefinitions: AgentDefinitionSummaryDto[] = [
  {
    id: builtInId,
    slug: 'ops-troubleshooter',
    displayName: '系统运维排查助手',
    description: '内置系统健康与告警排查助手',
    icon: 'RobotOutlined',
    category: 'operations',
    requiredPermission: null,
    isBuiltIn: true,
    ownerModuleKey: 'agents',
    isEnabled: true,
    sortOrder: 10,
    currentVersion: 2,
    defaultProviderId: providerId,
    defaultProviderName: 'DeepSeek Prod',
    defaultModel: 'deepseek-chat',
    defaultReasoningEffort: 'medium',
    builtinToolMode: 'Selected',
    allowedBuiltinToolCount: 10,
    mcpBindingMode: 'All',
    allowedMcpServerCount: 0,
    skillBindingMode: 'All',
    allowedSkillCount: 0,
    subAgentCount: 1,
    sessionCount: 5,
    createdAtUtc: '2026-12-18T10:00:00Z',
    updatedAtUtc: '2026-12-18T12:00:00Z',
    rowVersion: '11111111-1111-1111-1111-111111111111',
  },
  {
    id: customId,
    slug: 'db-slow-query-expert',
    displayName: '数据库慢查询专家',
    description: '聚焦数据库性能与缓存诊断',
    icon: 'DatabaseOutlined',
    category: 'database',
    requiredPermission: 'monitoring.read',
    isBuiltIn: false,
    ownerModuleKey: null,
    isEnabled: true,
    sortOrder: 100,
    currentVersion: 1,
    defaultProviderId: null,
    defaultProviderName: null,
    defaultModel: null,
    defaultReasoningEffort: null,
    builtinToolMode: 'Selected',
    allowedBuiltinToolCount: 2,
    mcpBindingMode: 'None',
    allowedMcpServerCount: 0,
    skillBindingMode: 'Selected',
    allowedSkillCount: 1,
    subAgentCount: 0,
    sessionCount: 0,
    createdAtUtc: '2026-12-18T11:00:00Z',
    updatedAtUtc: '2026-12-18T11:30:00Z',
    rowVersion: '22222222-2222-2222-2222-222222222222',
  },
];

const sampleToolingCatalog: AgentToolingCatalogResponseDto = {
  builtinTools: [
    {
      name: 'get_operational_overview',
      description: '获取系统运行概况与资源健康指标',
      requiredPermission: 'monitoring.read',
      isWriteOperation: false,
      category: 'monitoring',
      ownerModuleKey: 'agents',
    },
    {
      name: 'acknowledge_alert',
      description: '确认告警事件',
      requiredPermission: 'alerts.handle',
      isWriteOperation: true,
      category: 'monitoring',
      ownerModuleKey: 'agents',
    },
  ],
  mcpServers: [
    {
      id: '01950000-0000-7000-8000-000000000601',
      slug: 'prometheus',
      name: 'Prometheus MCP',
      isEnabled: true,
      requiredPermission: 'monitoring.read',
      discoveredToolCount: 3,
    },
  ],
  skills: [
    {
      id: '01950000-0000-7000-8000-000000000701',
      slug: 'pg-slow-query-sop',
      name: 'PG 慢查询手册',
      category: 'database',
      isEnabled: true,
      requiredPermission: 'monitoring.read',
    },
  ],
  providers: [
    {
      id: providerId,
      name: 'DeepSeek Prod',
      providerType: 'OpenAICompatible',
      endpointHost: 'api.deepseek.com',
      defaultModel: 'deepseek-chat',
      models: ['deepseek-chat', 'deepseek-reasoner'],
      isDefault: true,
      contextWindowTokens: 64000,
    },
  ],
  permissions: [
    { code: 'monitoring.read', name: '查看系统监控', module: 'monitoring' },
    { code: 'audit.read', name: '查看审计日志', module: 'audit' },
  ],
  subAgentCandidates: [
    {
      id: builtInId,
      slug: 'ops-troubleshooter',
      displayName: '系统运维排查助手',
      description: '内置系统健康与告警排查助手',
      icon: 'RobotOutlined',
      isBuiltIn: true,
      isEnabled: true,
    },
    {
      id: customId,
      slug: 'db-slow-query-expert',
      displayName: '数据库慢查询专家',
      description: '聚焦数据库性能与缓存诊断',
      icon: 'DatabaseOutlined',
      isBuiltIn: false,
      isEnabled: true,
    },
  ],
};

const sampleRevisions: AgentDefinitionRevisionDto[] = [
  {
    id: 'rev-2',
    version: 2,
    changeSummary: '补充慢查询排查规则',
    operatorUserId: '01950000-0000-7000-8000-000000000001',
    operatorName: 'sysadmin',
    createdAtUtc: '2026-12-18T12:00:00Z',
    snapshot: {
      slug: 'ops-troubleshooter',
      displayName: '系统运维排查助手',
      description: '内置系统健康与告警排查助手',
      systemInstructions: '你是运维助手。\n优先核查慢查询指标。',
      icon: 'RobotOutlined',
      category: 'operations',
      requiredPermission: null,
      suggestedPrompts: ['检查当前运行概况'],
      defaultProviderId: providerId,
      defaultModel: 'deepseek-chat',
      defaultReasoningEffort: 'medium',
      temperatureOverride: null,
      maxOutputTokensOverride: null,
      maxToolRoundsOverride: null,
      builtinToolMode: 'Selected',
      allowedBuiltinTools: ['get_operational_overview'],
      mcpBindingMode: 'All',
      allowedMcpServerIds: [],
      skillBindingMode: 'All',
      allowedSkillIds: [],
      subAgentSlugs: [],
      allowHistoricalKnowledgeRag: true,
      allowTodoTracking: true,
      allowContextCompaction: true,
      forceApprovalForWriteTools: false,
      isEnabled: true,
      sortOrder: 10,
    },
  },
  {
    id: 'rev-1',
    version: 1,
    changeSummary: 'Initial built-in seed',
    operatorUserId: null,
    operatorName: 'system',
    createdAtUtc: '2026-12-18T10:00:00Z',
    snapshot: {
      slug: 'ops-troubleshooter',
      displayName: '系统运维排查助手',
      description: '内置系统健康与告警排查助手',
      systemInstructions: '你是运维助手。',
      icon: 'RobotOutlined',
      category: 'operations',
      requiredPermission: null,
      suggestedPrompts: ['检查当前运行概况'],
      defaultProviderId: null,
      defaultModel: null,
      defaultReasoningEffort: null,
      temperatureOverride: null,
      maxOutputTokensOverride: null,
      maxToolRoundsOverride: null,
      builtinToolMode: 'Selected',
      allowedBuiltinTools: ['get_operational_overview'],
      mcpBindingMode: 'All',
      allowedMcpServerIds: [],
      skillBindingMode: 'All',
      allowedSkillIds: [],
      subAgentSlugs: [],
      allowHistoricalKnowledgeRag: true,
      allowTodoTracking: true,
      allowContextCompaction: true,
      forceApprovalForWriteTools: false,
      isEnabled: true,
      sortOrder: 10,
    },
  },
];

const createdDetailFixture: AgentDefinitionDetailDto = {
  ...sampleDefinitions[1]!,
  id: '01950000-0000-7000-8000-000000000599',
  slug: 'cache-auditor',
  displayName: '缓存诊断专家',
  description: '只读检查缓存命中率与键空间',
  systemInstructions: '只读排查缓存状态 {{current_date}}',
  suggestedPrompts: [],
  temperatureOverride: null,
  maxOutputTokensOverride: null,
  maxToolRoundsOverride: null,
  allowedBuiltinTools: ['get_operational_overview'],
  allowedMcpServerIds: [],
  allowedSkillIds: [],
  subAgentSlugs: [],
  allowHistoricalKnowledgeRag: false,
  allowTodoTracking: true,
  allowContextCompaction: true,
  forceApprovalForWriteTools: false,
};

function renderPage() {
  const qc = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  return render(
    <QueryClientProvider client={qc}>
      <I18nProvider locale="zh-CN">
        <AntdApp>
          <MemoryRouter initialEntries={['/agents/definitions']}>
            <AgentDefinitionsPage />
          </MemoryRouter>
        </AntdApp>
      </I18nProvider>
    </QueryClientProvider>,
  );
}

describe('AgentDefinitionsPage', () => {
  beforeEach(() => {
    vi.clearAllMocks();
    mockListDefinitions.mockResolvedValue(sampleDefinitions);
    mockGetToolingCatalog.mockResolvedValue(sampleToolingCatalog);
    mockCreateDefinition.mockResolvedValue(createdDetailFixture);
    mockListDefinitionRevisions.mockResolvedValue(sampleRevisions);
    mockRollbackDefinition.mockResolvedValue({
      ...createdDetailFixture,
      id: builtInId,
      slug: 'ops-troubleshooter',
      currentVersion: 3,
    });
    mockImportDefinition.mockResolvedValue({
      definition: createdDetailFixture,
      overwritten: false,
      warnings: ['Unmatched MCP slug ignored: legacy-mcp'],
    });
  });

  it('lists built-in and custom definitions while protecting built-in templates from deletion', async () => {
    renderPage();

    await waitFor(() => {
      expect(screen.getByText('系统运维排查助手')).toBeInTheDocument();
      expect(screen.getByText('数据库慢查询专家')).toBeInTheDocument();
    });

    expect(screen.queryByTestId('agent-def-delete-ops-troubleshooter')).not.toBeInTheDocument();
    expect(screen.getByTestId('agent-def-delete-db-slow-query-expert')).toBeInTheDocument();
    expect(screen.getByTestId('agent-def-try-ops-troubleshooter')).toBeEnabled();
  });

  it('creates a custom agent with template variable injection and read-only tool selection', async () => {
    const user = userEvent.setup();
    renderPage();

    await user.click(await screen.findByTestId('agent-def-create-btn'));

    await user.type(await screen.findByTestId('agent-def-name-input'), '缓存诊断专家');
    await user.type(screen.getByTestId('agent-def-slug-input'), 'cache-auditor');
    await user.type(screen.getByTestId('agent-def-desc-input'), '只读检查缓存命中率与键空间');
    await user.type(screen.getByTestId('agent-def-prompt-input'), '只读排查缓存状态');
    await user.click(screen.getByText('+ {{current_date}}'));

    await user.click(screen.getByRole('tab', { name: '能力与工具绑定' }));
    await user.click(await screen.findByRole('button', { name: '全选只读工具' }));

    await user.click(screen.getByTestId('agent-definition-save-btn'));

    await waitFor(() => {
      expect(mockCreateDefinition).toHaveBeenCalledWith(
        expect.objectContaining({
          slug: 'cache-auditor',
          displayName: '缓存诊断专家',
          description: '只读检查缓存命中率与键空间',
          systemInstructions: '只读排查缓存状态 {{current_date}}',
          builtinToolMode: 'Selected',
          allowedBuiltinTools: ['get_operational_overview'],
        }),
      );
    });
  });

  it('inspects prompt revision diff and rolls back to a historical version', async () => {
    const user = userEvent.setup();
    renderPage();

    await user.click(await screen.findByTestId('agent-def-revisions-ops-troubleshooter'));

    await waitFor(() => {
      expect(mockListDefinitionRevisions).toHaveBeenCalledWith(builtInId, expect.anything());
      expect(screen.getByTestId('agent-definition-diff-viewer')).toHaveTextContent(
        '+ 优先核查慢查询指标。',
      );
    });

    await user.click(screen.getByTestId('agent-definition-rollback-btn'));
    const confirmBtn = await screen.findByRole('button', { name: /确\s*定|OK/i });
    await user.click(confirmBtn);

    await waitFor(() => {
      expect(mockRollbackDefinition).toHaveBeenCalledWith(builtInId, 1, {
        rowVersion: sampleDefinitions[0]!.rowVersion,
      });
    });
  });

  it('imports a portable JSON definition and surfaces resolution warnings', async () => {
    const user = userEvent.setup();
    renderPage();

    await user.click(await screen.findByTestId('agent-def-import-btn'));

    const payload = JSON.stringify({
      schemaVersion: '1.0',
      slug: 'cache-auditor',
      displayName: '缓存诊断专家',
      description: '导出样例',
      systemInstructions: '只读检查缓存',
    });
    const textarea = await screen.findByTestId('agent-def-import-textarea');
    fireEvent.change(textarea, { target: { value: payload } });

    await user.click(screen.getByRole('button', { name: '确认导入' }));

    await waitFor(() => {
      expect(mockImportDefinition).toHaveBeenCalledWith({
        definition: expect.objectContaining({ slug: 'cache-auditor' }),
        mode: 'create',
        overrideSlug: null,
        overrideDisplayName: null,
      });
      expect(screen.getByText(/Unmatched MCP slug ignored/)).toBeInTheDocument();
    });
  });
});
