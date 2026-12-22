import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { App as AntdApp } from 'antd';
import { MemoryRouter } from 'react-router-dom';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import type * as AgentsApiModule from '@/features/agents/api';
import { AgentKnowledgePage } from '@/features/agents/pages/AgentKnowledgePage';
import { I18nProvider } from '@/shared/i18n';

const mockGetKnowledgeStatus = vi.fn();
const mockListKnowledgeCollections = vi.fn();
const mockGetCatalog = vi.fn();
const mockSyncKnowledgeDiagnoses = vi.fn();
const mockSearchKnowledge = vi.fn();

vi.mock('@/features/agents/api', async (importOriginal) => {
  const actual = await importOriginal<typeof AgentsApiModule>();
  return {
    ...actual,
    agentsApi: {
      ...actual.agentsApi,
      getKnowledgeStatus: (...args: unknown[]) => mockGetKnowledgeStatus(...args),
      listKnowledgeCollections: (...args: unknown[]) => mockListKnowledgeCollections(...args),
      getCatalog: (...args: unknown[]) => mockGetCatalog(...args),
      syncKnowledgeDiagnoses: (...args: unknown[]) => mockSyncKnowledgeDiagnoses(...args),
      searchKnowledge: (...args: unknown[]) => mockSearchKnowledge(...args),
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

function renderPage() {
  const qc = new QueryClient({
    defaultOptions: { queries: { retry: false } },
  });
  return render(
    <QueryClientProvider client={qc}>
      <I18nProvider locale="zh-CN">
        <AntdApp>
          <MemoryRouter>
            <AgentKnowledgePage />
          </MemoryRouter>
        </AntdApp>
      </I18nProvider>
    </QueryClientProvider>,
  );
}

describe('AgentKnowledgePage', () => {
  beforeEach(() => {
    vi.clearAllMocks();
    mockGetCatalog.mockResolvedValue({ providers: [], agents: [] });
    mockGetKnowledgeStatus.mockResolvedValue({
      isConfigured: true,
      isConnected: true,
      isPhysicallyIsolated: true,
      host: 'localhost',
      databaseName: 'enterprise_admin_vectors_dev',
      hasPgVectorExtension: false,
      hasPgTrgmExtension: true,
      vectorEngineMode: 'simd_float4_array',
      dbaEnablePgVectorSql: 'CREATE EXTENSION IF NOT EXISTS vector;',
      collectionCount: 1,
      documentCount: 3,
      chunkCount: 12,
      errorCode: null,
      errorMessage: null,
    });
    mockListKnowledgeCollections.mockResolvedValue([
      {
        id: 'col-1',
        slug: 'ops-runbooks',
        name: '运维排障知识库',
        description: 'PostgreSQL 与 Redis 排障文档',
        embeddingProviderId: null,
        embeddingProviderName: 'Default',
        embeddingModel: 'text-embedding-3-small',
        vectorDimensions: 1536,
        chunkSize: 800,
        chunkOverlap: 120,
        requiredPermission: null,
        documentCount: 3,
        chunkCount: 12,
        isEnabled: true,
        createdAtUtc: '2026-12-19T08:00:00Z',
        updatedAtUtc: '2026-12-19T08:00:00Z',
      },
    ]);
    mockSyncKnowledgeDiagnoses.mockResolvedValue({
      totalSucceededDiagnoses: 2,
      syncedCount: 2,
      totalChunksCreated: 4,
    });
    mockSearchKnowledge.mockResolvedValue([
      {
        chunkId: 'chunk-1',
        collectionId: 'col-1',
        collectionSlug: 'ops-runbooks',
        collectionName: '运维排障知识库',
        documentId: 'doc-1',
        documentTitle: 'Redis 缓存清理 SOP',
        sourceType: 'markdown',
        sourceUri: null,
        chunkIndex: 0,
        content: '清理 auth 区域缓存前需先检查当前在线会话数。',
        tokenCount: 24,
        vectorSimilarity: 0.912,
        keywordScore: 0.75,
        rrfScore: 0.0328,
      },
    ]);
  });

  it('renders isolated vector store status, collections, and executes hybrid RRF search sandbox', async () => {
    const user = userEvent.setup();
    renderPage();

    expect(await screen.findByTestId('kb-status-card')).toBeInTheDocument();
    expect(screen.getByText(/enterprise_admin_vectors_dev/)).toBeInTheDocument();
    expect(screen.getByText('运维排障知识库')).toBeInTheDocument();

    await user.click(screen.getByTestId('kb-sync-btn-ops-runbooks'));
    await waitFor(() => {
      expect(mockSyncKnowledgeDiagnoses).toHaveBeenCalledWith('col-1');
    });

    await user.click(screen.getByRole('tab', { name: /RRF/ }));
    await user.type(screen.getByTestId('kb-search-input'), 'Redis 缓存');
    await user.click(screen.getByTestId('kb-search-btn'));

    expect(await screen.findByTestId('kb-hit-chunk-1')).toBeInTheDocument();
    expect(screen.getByText('Redis 缓存清理 SOP')).toBeInTheDocument();
  });
});
