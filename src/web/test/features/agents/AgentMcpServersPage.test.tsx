import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { App as AntdApp } from 'antd';
import { MemoryRouter } from 'react-router-dom';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import type * as AgentsApiModule from '@/features/agents/api';
import { AgentMcpServersPage } from '@/features/agents/pages/AgentMcpServersPage';
import type { AgentMcpServerDto } from '@/features/agents/types';
import { I18nProvider } from '@/shared/i18n';

const mockListMcpServers = vi.fn();
const mockCreateMcpServer = vi.fn();
const mockUpdateMcpServer = vi.fn();
const mockDeleteMcpServer = vi.fn();
const mockTestMcpServer = vi.fn();

vi.mock('@/features/agents/api', async (importOriginal) => {
  const actual = await importOriginal<typeof AgentsApiModule>();
  return {
    ...actual,
    agentsApi: {
      ...actual.agentsApi,
      listMcpServers: (...args: unknown[]) => mockListMcpServers(...args),
      createMcpServer: (...args: unknown[]) => mockCreateMcpServer(...args),
      updateMcpServer: (...args: unknown[]) => mockUpdateMcpServer(...args),
      deleteMcpServer: (...args: unknown[]) => mockDeleteMcpServer(...args),
      testMcpServer: (...args: unknown[]) => mockTestMcpServer(...args),
    },
  };
});

vi.mock('@/app/providers/UserPreferencesContext', () => ({
  useDisplayFormat: () => ({
    formatDateTime: (v: string) => v,
  }),
}));

const sampleServer: AgentMcpServerDto = {
  id: '01950000-0000-7000-8000-000000000201',
  name: 'Prometheus MCP',
  slug: 'prometheus',
  description: 'Read-only metrics lookup',
  transportType: 'StreamableHttp',
  endpoint: 'https://mcp.example.com/prometheus',
  endpointHost: 'mcp.example.com',
  authType: 'Bearer',
  authHeaderName: null,
  hasAuthSecret: true,
  authSecretMask: 'tok_***9999',
  allowedTools: ['query_metric'],
  readOnlyTools: [],
  requireApprovalForAllTools: true,
  requiredPermission: 'monitoring.read',
  timeoutSeconds: 30,
  isEnabled: true,
  sortOrder: 0,
  discoveredTools: [
    {
      rawName: 'query_metric',
      namespacedName: 'mcp_prometheus__query_metric',
      description: 'Query a Prometheus metric',
    },
  ],
  lastSyncedAtUtc: '2026-12-18T12:00:00Z',
  createdAtUtc: '2026-12-18T12:00:00Z',
  updatedAtUtc: '2026-12-18T12:00:00Z',
  rowVersion: '11111111-1111-1111-1111-111111111111',
};

function renderPage() {
  const qc = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  return render(
    <QueryClientProvider client={qc}>
      <I18nProvider locale="zh-CN">
        <AntdApp>
          <MemoryRouter>
            <AgentMcpServersPage />
          </MemoryRouter>
        </AntdApp>
      </I18nProvider>
    </QueryClientProvider>,
  );
}

describe('AgentMcpServersPage', () => {
  beforeEach(() => {
    vi.clearAllMocks();
    mockListMcpServers.mockResolvedValue([sampleServer]);
    mockTestMcpServer.mockResolvedValue({
      succeeded: true,
      endpointHost: 'mcp.example.com',
      latencyMs: 85,
      toolCount: 1,
      tools: sampleServer.discoveredTools,
      message: 'Connected',
      errorCode: null,
    });
    mockCreateMcpServer.mockResolvedValue(sampleServer);
  });

  it('renders MCP server list with masked secret and runs Test & Sync action', async () => {
    const user = userEvent.setup();
    renderPage();

    await waitFor(() => {
      expect(screen.getByText('Prometheus MCP')).toBeInTheDocument();
      expect(screen.getByText('mcp_prometheus__*')).toBeInTheDocument();
      expect(screen.getByText('tok_***9999')).toBeInTheDocument();
    });

    await user.click(screen.getByTestId(`mcp-test-btn-${sampleServer.id}`));

    await waitFor(() => {
      expect(mockTestMcpServer).toHaveBeenCalledWith(sampleServer.id);
    });
  });

  it('creates a new MCP server with default HITL protection enabled', async () => {
    const user = userEvent.setup();
    renderPage();

    const addBtn = await screen.findByTestId('mcp-add-btn');
    await user.click(addBtn);

    await user.type(screen.getByLabelText('服务名称'), 'CMDB MCP');
    await user.type(screen.getByLabelText('命名空间标识（Slug）'), 'cmdb');
    await user.type(screen.getByLabelText('远程 Endpoint URL'), 'https://cmdb.example.com/mcp');

    await user.click(screen.getByRole('button', { name: '保 存' }));

    await waitFor(() => {
      expect(mockCreateMcpServer).toHaveBeenCalledWith(
        expect.objectContaining({
          name: 'CMDB MCP',
          slug: 'cmdb',
          transportType: 'StreamableHttp',
          endpoint: 'https://cmdb.example.com/mcp',
          authType: 'None',
          requireApprovalForAllTools: true,
          timeoutSeconds: 30,
          isEnabled: true,
        }),
      );
    });
  });
});
