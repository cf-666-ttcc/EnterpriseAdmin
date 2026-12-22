import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { App as AntdApp } from 'antd';
import { MemoryRouter } from 'react-router-dom';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import type * as AgentsApiModule from '@/features/agents/api';
import { AgentProvidersPage } from '@/features/agents/pages/AgentProvidersPage';
import type { AgentProviderDto } from '@/features/agents/types';
import { I18nProvider } from '@/shared/i18n';

const mockListProviders = vi.fn();
const mockCreateProvider = vi.fn();
const mockUpdateProvider = vi.fn();
const mockSetDefaultProvider = vi.fn();
const mockDeleteProvider = vi.fn();
const mockTestProvider = vi.fn();
const mockDiscoverProviderModels = vi.fn();

vi.mock('@/features/agents/api', async (importOriginal) => {
  const actual = await importOriginal<typeof AgentsApiModule>();
  return {
    ...actual,
    agentsApi: {
      ...actual.agentsApi,
      listProviders: (...args: unknown[]) => mockListProviders(...args),
      createProvider: (...args: unknown[]) => mockCreateProvider(...args),
      updateProvider: (...args: unknown[]) => mockUpdateProvider(...args),
      setDefaultProvider: (...args: unknown[]) => mockSetDefaultProvider(...args),
      deleteProvider: (...args: unknown[]) => mockDeleteProvider(...args),
      testProvider: (...args: unknown[]) => mockTestProvider(...args),
      discoverProviderModels: (...args: unknown[]) => mockDiscoverProviderModels(...args),
    },
  };
});

const sampleProviders: AgentProviderDto[] = [
  {
    id: '01950000-0000-7000-8000-000000000201',
    name: 'DeepSeek Prod',
    providerType: 'OpenAICompatible',
    endpoint: 'https://api.deepseek.com/v1',
    endpointHost: 'api.deepseek.com',
    hasApiKey: true,
    apiKeyMask: '****9988',
    organizationId: null,
    models: ['deepseek-chat', 'deepseek-reasoner'],
    defaultModel: 'deepseek-chat',
    requestTimeoutSeconds: 90,
    temperature: 0.2,
    maxOutputTokens: 2048,
    contextWindowTokens: 64000,
    isEnabled: true,
    isDefault: true,
    sortOrder: 0,
    createdAtUtc: '2026-12-18T12:00:00Z',
    updatedAtUtc: '2026-12-18T12:00:00Z',
    rowVersion: '11111111-1111-1111-1111-111111111111',
  },
  {
    id: '01950000-0000-7000-8000-000000000202',
    name: 'Qwen Gateway',
    providerType: 'OpenAICompatible',
    endpoint: 'https://dashscope.aliyuncs.com/compatible-mode/v1',
    endpointHost: 'dashscope.aliyuncs.com',
    hasApiKey: true,
    apiKeyMask: '****7766',
    organizationId: null,
    models: ['qwen-plus', 'qwen-max'],
    defaultModel: 'qwen-plus',
    requestTimeoutSeconds: null,
    temperature: null,
    maxOutputTokens: null,
    contextWindowTokens: null,
    isEnabled: true,
    isDefault: false,
    sortOrder: 10,
    createdAtUtc: '2026-12-18T12:05:00Z',
    updatedAtUtc: '2026-12-18T12:05:00Z',
    rowVersion: '22222222-2222-2222-2222-222222222222',
  },
];

function renderProvidersPage() {
  const qc = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  return render(
    <QueryClientProvider client={qc}>
      <I18nProvider locale="zh-CN">
        <AntdApp>
          <MemoryRouter initialEntries={['/agents/providers']}>
            <AgentProvidersPage />
          </MemoryRouter>
        </AntdApp>
      </I18nProvider>
    </QueryClientProvider>,
  );
}

describe('AgentProvidersPage', () => {
  beforeEach(() => {
    vi.clearAllMocks();
    mockListProviders.mockResolvedValue(sampleProviders);
    mockSetDefaultProvider.mockResolvedValue({ ...sampleProviders[1], isDefault: true });
    mockTestProvider.mockResolvedValue({
      succeeded: true,
      model: 'deepseek-chat',
      endpointHost: 'api.deepseek.com',
      latencyMs: 142,
      message: '连接成功（响应：OK）',
      errorCode: null,
    });
    mockDiscoverProviderModels.mockResolvedValue({
      succeeded: true,
      endpointHost: 'api.deepseek.com',
      latencyMs: 88,
      models: ['deepseek-chat', 'deepseek-reasoner'],
      message: '已发现 2 个可用模型',
      errorCode: null,
    });
  });

  it('renders configured providers with masked keys and triggers connectivity test & set-default', async () => {
    const user = userEvent.setup();
    renderProvidersPage();

    await waitFor(() => {
      expect(screen.getByText('DeepSeek Prod')).toBeInTheDocument();
      expect(screen.getByText('Qwen Gateway')).toBeInTheDocument();
      expect(screen.getByText('****9988')).toBeInTheDocument();
      expect(screen.getByText('****7766')).toBeInTheDocument();
      expect(screen.getByText('上下文 64,000')).toBeInTheDocument();
    });

    await user.click(screen.getByTestId(`provider-test-btn-${sampleProviders[0]!.id}`));
    await waitFor(() => {
      expect(mockTestProvider).toHaveBeenCalledWith(sampleProviders[0]!.id, {
        model: 'deepseek-chat',
      });
    });

    await user.click(screen.getByTestId(`provider-default-btn-${sampleProviders[1]!.id}`));
    await waitFor(() => {
      expect(mockSetDefaultProvider).toHaveBeenCalledWith(sampleProviders[1]!.id, {
        rowVersion: sampleProviders[1]!.rowVersion,
      });
    });
  });

  it('auto-fetches models inside the create modal and fills models + defaultModel', async () => {
    const user = userEvent.setup();
    renderProvidersPage();

    await waitFor(() => {
      expect(screen.getByTestId('provider-add-btn')).toBeInTheDocument();
    });

    await user.click(screen.getByTestId('provider-add-btn'));

    const endpointInput = await screen.findByLabelText('网关地址（Endpoint）');
    await user.type(endpointInput, 'https://api.deepseek.com/v1');

    const apiKeyInput = screen.getByLabelText('API Key');
    await user.type(apiKeyInput, 'sk-test-discover');

    await user.click(screen.getByTestId('provider-fetch-models-btn'));

    await waitFor(() => {
      expect(mockDiscoverProviderModels).toHaveBeenCalledWith({
        providerId: null,
        providerType: 'OpenAICompatible',
        endpoint: 'https://api.deepseek.com/v1',
        apiKey: 'sk-test-discover',
        organizationId: null,
      });
      expect(screen.getByText('已自动拉取并填入 2 个模型（耗时 88 ms）')).toBeInTheDocument();
    });
  });
});
