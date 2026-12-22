import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { App as AntdApp } from 'antd';
import { MemoryRouter } from 'react-router-dom';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { extractSseFrames } from '@/features/agents/api';
import type * as AgentsApiModule from '@/features/agents/api';
import { AgentWorkbenchPage } from '@/features/agents/pages/AgentWorkbenchPage';
import type {
  AgentCatalogResponseDto,
  AgentSessionDetailDto,
  AgentSessionSummaryDto,
  AgentStreamCallbacks,
} from '@/features/agents/types';
import { I18nProvider } from '@/shared/i18n';

const mockGetCatalog = vi.fn();
const mockListSessions = vi.fn();
const mockCreateSession = vi.fn();
const mockGetSession = vi.fn();
const mockRenameSession = vi.fn();
const mockSwitchSessionModel = vi.fn();
const mockSwitchSessionMode = vi.fn();
const mockDeleteSession = vi.fn();
const mockStartSessionRun = vi.fn();
const mockStartApprovalRun = vi.fn();
const mockStreamRunEvents = vi.fn();
const mockGetActiveSessionRun = vi.fn();
const mockCancelRun = vi.fn();
const mockGetUsage = vi.fn();
const mockFetchAttachmentText = vi.fn();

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
      renameSession: (...args: unknown[]) => mockRenameSession(...args),
      switchSessionModel: (...args: unknown[]) => mockSwitchSessionModel(...args),
      switchSessionMode: (...args: unknown[]) => mockSwitchSessionMode(...args),
      deleteSession: (...args: unknown[]) => mockDeleteSession(...args),
      startSessionRun: (...args: unknown[]) => mockStartSessionRun(...args),
      startApprovalRun: (...args: unknown[]) => mockStartApprovalRun(...args),
      streamRunEvents: (...args: unknown[]) => mockStreamRunEvents(...args),
      getActiveSessionRun: (...args: unknown[]) => mockGetActiveSessionRun(...args),
      cancelRun: (...args: unknown[]) => mockCancelRun(...args),
      getUsage: (...args: unknown[]) => mockGetUsage(...args),
      fetchAttachmentText: (...args: unknown[]) => mockFetchAttachmentText(...args),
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

const providerDeepSeekId = '01950000-0000-7000-8000-000000000101';
const providerQwenId = '01950000-0000-7000-8000-000000000102';

const sampleCatalog: AgentCatalogResponseDto = {
  enabled: true,
  isConfigured: true,
  providerSource: 'db',
  defaultProviderId: providerDeepSeekId,
  defaultProviderName: 'DeepSeek Prod',
  provider: 'OpenAICompatible',
  model: 'deepseek-chat',
  endpointHost: 'api.deepseek.com',
  unconfiguredReason: null,
  requireApprovalForWriteTools: true,
  contextCompactionEnabled: true,
  compactionTokenBudget: 24000,
  autoDiagnoseAlerts: true,
  outputRedactionEnabled: true,
  dailyUserTokenBudget: 10000,
  dailyGlobalTokenBudget: 100000,
  enabledMcpServerCount: 1,
  enabledSkillCount: 2,
  providers: [
    {
      id: providerDeepSeekId,
      name: 'DeepSeek Prod',
      providerType: 'OpenAICompatible',
      endpointHost: 'api.deepseek.com',
      defaultModel: 'deepseek-chat',
      models: ['deepseek-chat', 'deepseek-reasoner'],
      isDefault: true,
      contextWindowTokens: 64000,
    },
    {
      id: providerQwenId,
      name: 'Qwen Gateway',
      providerType: 'OpenAICompatible',
      endpointHost: 'dashscope.aliyuncs.com',
      defaultModel: 'qwen-plus',
      models: ['qwen-plus', 'qwen-max'],
      isDefault: false,
      contextWindowTokens: null,
    },
  ],
  agents: [
    {
      name: 'ops-troubleshooter',
      displayName: '系统运维排查助手',
      description: '运维诊断助手',
      suggestedPrompts: ['检查当前运行概况与告警'],
      availableTools: [
        {
          name: 'get_operational_overview',
          description: '获取系统运行概况',
          requiredPermission: 'monitoring.read',
          requiresApproval: false,
          category: 'monitoring',
          source: 'builtin',
        },
        {
          name: 'acknowledge_alert',
          description: '确认告警事件',
          requiredPermission: 'alerts.handle',
          requiresApproval: true,
          category: 'monitoring',
          source: 'builtin',
        },
      ],
    },
  ],
};

const sampleSessionSummary: AgentSessionSummaryDto = {
  id: '01950000-0000-7000-8000-000000000001',
  agentName: 'ops-troubleshooter',
  title: '运维排查会话',
  providerId: providerDeepSeekId,
  providerSource: 'db',
  providerNameSnapshot: 'DeepSeek Prod',
  providerTypeSnapshot: 'OpenAICompatible',
  endpointHostSnapshot: 'api.deepseek.com',
  modelSnapshot: 'deepseek-chat',
  isProviderAvailable: true,
  providerUnavailableCode: null,
  messageCount: 1,
  hasPendingApproval: true,
  lastMessageAtUtc: '2026-12-18T12:00:00Z',
  createdAtUtc: '2026-12-18T12:00:00Z',
  updatedAtUtc: '2026-12-18T12:00:00Z',
  rowVersion: '11111111-1111-1111-1111-111111111111',
};

const sampleSessionDetail: AgentSessionDetailDto = {
  ...sampleSessionSummary,
  contextWindowTokens: 64000,
  effectiveCompactionTokenBudget: 59904,
  lastContextTokens: 4800,
  pendingApprovals: [
    {
      requestId: 'req-ack-1',
      toolName: 'acknowledge_alert',
      argumentsJson: '{"alertId":"alert-1","note":"checking"}',
      createdAtUtc: '2026-12-18T12:00:01Z',
    },
  ],
  todos: [
    {
      id: 1,
      title: '核对系统运行概况',
      description: '查看数据库与 5xx 指标',
      isComplete: true,
    },
    {
      id: 2,
      title: '确认活跃告警',
      description: null,
      isComplete: false,
    },
  ],
  messages: [
    {
      id: '01950000-0000-7000-8000-000000000002',
      role: 'user',
      content: '检查活跃告警并确认 alert-1',
      toolCalls: [],
      attachments: [],
      traceId: 'trace-1',
      inputTokens: null,
      outputTokens: null,
      createdAtUtc: '2026-12-18T12:00:00Z',
    },
    {
      id: '01950000-0000-7000-8000-000000000003',
      role: 'assistant',
      content: '### 排查结论\n\n已获取活跃告警列表，请审批确认操作。\n\n| 指标 | 状态 |\n| --- | --- |\n| CPU | 正常 |',
      toolCalls: [],
      attachments: [],
      providerNameSnapshot: 'DeepSeek Prod',
      modelSnapshot: 'deepseek-chat',
      traceId: 'trace-1',
      inputTokens: 8200,
      outputTokens: 1800,
      createdAtUtc: '2026-12-18T12:00:01Z',
    },
  ],
};

function renderWorkbench(initialEntry = '/agents') {
  const qc = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  return render(
    <QueryClientProvider client={qc}>
      <I18nProvider locale="zh-CN">
        <AntdApp>
          <MemoryRouter initialEntries={[initialEntry]}>
            <AgentWorkbenchPage />
          </MemoryRouter>
        </AntdApp>
      </I18nProvider>
    </QueryClientProvider>,
  );
}

describe('extractSseFrames', () => {
  it('parses chunked CRLF/LF SSE frames with optional id and preserves incomplete remainder', () => {
    const chunk1 = 'id: 1\r\nevent: run_started\r\ndata: {"sessionId":"s1"}\r\n\r\nid: 2\nevent: text_delta\ndata: {"delta":"你';
    const first = extractSseFrames(chunk1);
    expect(first.frames).toEqual([{ id: '1', event: 'run_started', data: '{"sessionId":"s1"}' }]);
    expect(first.remainder).toBe('id: 2\nevent: text_delta\ndata: {"delta":"你');

    const second = extractSseFrames(`${first.remainder}好"}\n\n`);
    expect(second.frames).toEqual([{ id: '2', event: 'text_delta', data: '{"delta":"你好"}' }]);
    expect(second.remainder).toBe('');
  });
});

const sampleBgRun = {
  id: '01950000-0000-7000-8000-000000009001',
  runKind: 'ChatMessage',
  sessionId: sampleSessionDetail.id,
  workflowRunId: null,
  userId: '01950000-0000-7000-8000-000000000999',
  userDisplayName: 'Admin',
  agentName: 'ops-troubleshooter',
  status: 'Running',
  lastEventSeq: 0,
  errorCode: null,
  errorMessage: null,
  traceId: 'trace-bg-1',
  createdAtUtc: '2026-12-19T08:00:00Z',
  startedAtUtc: '2026-12-19T08:00:00Z',
  completedAtUtc: null,
  updatedAtUtc: '2026-12-19T08:00:00Z',
  rowVersion: 'rv-bg-1',
};

describe('AgentWorkbenchPage', () => {
  beforeEach(() => {
    vi.clearAllMocks();
    Element.prototype.scrollIntoView = vi.fn();
    mockGetCatalog.mockResolvedValue(sampleCatalog);
    mockListSessions.mockResolvedValue([sampleSessionSummary]);
    mockGetSession.mockResolvedValue(sampleSessionDetail);
    mockGetActiveSessionRun.mockResolvedValue(null);
    mockStartSessionRun.mockResolvedValue(sampleBgRun);
    mockStartApprovalRun.mockResolvedValue({ ...sampleBgRun, runKind: 'ChatApproval' });
    mockStreamRunEvents.mockResolvedValue(1);
    mockCancelRun.mockResolvedValue({ ...sampleBgRun, status: 'Cancelled' });
    mockCreateSession.mockResolvedValue({
      ...sampleSessionDetail,
      id: '01950000-0000-7000-8000-000000000099',
      messages: [],
      pendingApprovals: [],
      todos: [],
    });
    mockGetUsage.mockResolvedValue({
      days: 7,
      scope: 'mine',
      totalSessions: 2,
      totalChatRuns: 5,
      totalDiagnosisRuns: 1,
      totalInputTokens: 1200,
      totalOutputTokens: 340,
      todayUserTokensUsed: 1540,
      dailyUserTokenBudget: 10000,
      todayGlobalTokensUsed: 3200,
      dailyGlobalTokenBudget: 100000,
      byProviderModel: [
        {
          providerName: 'DeepSeek Prod',
          model: 'deepseek-chat',
          runs: 6,
          inputTokens: 1200,
          outputTokens: 340,
        },
      ],
      dailySeries: [
        {
          date: '2026-12-18',
          runs: 6,
          inputTokens: 1200,
          outputTokens: 340,
        },
      ],
    });
  });

  it('notifies via message warning when provider API key is missing without inline alert banner', async () => {
    mockGetCatalog.mockResolvedValue({
      ...sampleCatalog,
      providerSource: 'env',
      providers: [],
      defaultProviderId: null,
      defaultProviderName: null,
      isConfigured: false,
      unconfiguredReason: 'AGENT_API_KEY_MISSING',
    });
    mockListSessions.mockResolvedValue([]);

    renderWorkbench();

    await waitFor(() => {
      expect(screen.getAllByText(/模型网关尚未配置就绪/).length).toBeGreaterThan(0);
    });
    expect(document.querySelector('.ant-alert-warning')).not.toBeInTheDocument();
  });

  it('prefills troubleshooting prompt when navigated with alertId query parameter', async () => {
    mockListSessions.mockResolvedValue([]);

    renderWorkbench('/agents?alertId=abc-alert-123');

    await waitFor(() => {
      const textarea = screen.getByRole('textbox') as HTMLTextAreaElement;
      expect(textarea.value).toContain('abc-alert-123');
    });
  });

  it('opens provider-model pinning modal when creating a session in database mode', async () => {
    const user = userEvent.setup();
    renderWorkbench();

    const newBtn = await screen.findByTestId('agent-new-session-btn');
    await user.click(newBtn);

    const confirmBtn = await screen.findByRole('button', { name: '创建会话' });
    await user.click(confirmBtn);

    await waitFor(() => {
      expect(mockCreateSession).toHaveBeenCalledWith({
        agentName: 'ops-troubleshooter',
        providerId: providerDeepSeekId,
        model: 'deepseek-chat',
        title: null,
      });
    });
  });

  it('shows read-only warning and disables composer when pinned provider was deleted', async () => {
    const deletedSessionSummary: AgentSessionSummaryDto = {
      ...sampleSessionSummary,
      providerId: null,
      isProviderAvailable: false,
      providerUnavailableCode: 'AGENT_SESSION_PROVIDER_DELETED',
    };
    const deletedSessionDetail: AgentSessionDetailDto = {
      ...sampleSessionDetail,
      ...deletedSessionSummary,
      pendingApprovals: [],
    };
    mockListSessions.mockResolvedValue([deletedSessionSummary]);
    mockGetSession.mockResolvedValue(deletedSessionDetail);

    renderWorkbench();

    await waitFor(() => {
      expect(screen.getByTestId('agent-session-readonly-alert')).toBeInTheDocument();
      expect(screen.getByTestId('agent-session-pinned-tag')).toHaveTextContent('DeepSeek Prod · deepseek-chat');
      expect(screen.getByTestId('agent-session-context-bar')).toHaveTextContent('4,800 / 59,904 tokens（8%）');
    });

    const textarea = screen.getByRole('textbox') as HTMLTextAreaElement;
    expect(textarea).toBeDisabled();
    // Model switcher inside composer stays clickable so user can recover the session
    expect(screen.getByTestId('agent-composer-model-switcher')).toBeEnabled();
  });

  it('submits HITL approval decision through detached approval run and resumable event stream', async () => {
    mockStreamRunEvents.mockImplementation(
      async (_runId: string, callbacks: AgentStreamCallbacks) => {
        callbacks.onTextDelta?.({ delta: '已确认告警。' });
        callbacks.onRunCompleted?.({
          sessionId: sampleSessionDetail.id,
          rowVersion: '22222222-2222-2222-2222-222222222222',
          messageId: 'm2',
          inputTokens: 80,
          outputTokens: 20,
          pendingApprovals: [],
          completedAtUtc: '2026-12-18T12:01:00Z',
        });
        return 2;
      },
    );

    const user = userEvent.setup();
    renderWorkbench();

    const approveBtn = await screen.findByTestId('agent-approve-btn-req-ack-1');
    await user.click(approveBtn);

    await waitFor(() => {
      expect(mockStartApprovalRun).toHaveBeenCalledTimes(1);
      expect(mockStreamRunEvents).toHaveBeenCalledWith(
        sampleBgRun.id,
        expect.any(Object),
        expect.objectContaining({ afterSeq: 0 }),
      );
    });
    const firstCall = mockStartApprovalRun.mock.calls[0];
    expect(firstCall?.[0]).toBe(sampleSessionDetail.id);
    expect(firstCall?.[1]).toMatchObject({
      requestId: 'req-ack-1',
      approved: true,
    });
  });

  it('renders persisted Todo checklist and opens Token Usage analytics drawer', async () => {
    const user = userEvent.setup();
    renderWorkbench();

    await waitFor(() => {
      expect(screen.getByTestId('agent-todo-panel')).toBeInTheDocument();
      expect(screen.getByText('核对系统运行概况')).toBeInTheDocument();
      expect(screen.getByText('确认活跃告警')).toBeInTheDocument();
    });

    await user.click(screen.getByTestId('agent-usage-btn'));

    await waitFor(() => {
      expect(mockGetUsage).toHaveBeenCalledWith(7, 'mine', expect.anything());
      expect(screen.getByText('智能助手 Token 用量统计')).toBeInTheDocument();
    });
  });

  it('renders assistant Markdown tables and copy action bar through assistant-ui primitives', async () => {
    renderWorkbench();

    await waitFor(() => {
      expect(screen.getByRole('heading', { name: '排查结论' })).toBeInTheDocument();
      expect(screen.getByRole('table')).toBeInTheDocument();
      expect(screen.getByTestId('agent-copy-btn-01950000-0000-7000-8000-000000000003')).toBeInTheDocument();
    });
  });

  it('shows shimmer thread skeleton while session detail is loading', async () => {
    let resolveDetail!: (value: AgentSessionDetailDto) => void;
    mockGetSession.mockImplementation(
      () =>
        new Promise<AgentSessionDetailDto>((resolve) => {
          resolveDetail = resolve;
        }),
    );

    renderWorkbench();

    expect(await screen.findByTestId('agent-thread-skeleton')).toBeInTheDocument();

    resolveDetail(sampleSessionDetail);

    await waitFor(() => {
      expect(screen.queryByTestId('agent-thread-skeleton')).not.toBeInTheDocument();
      expect(screen.getByRole('heading', { name: '排查结论' })).toBeInTheDocument();
    });
  });

  it('renders live reasoning disclosure, tool group, and native assistant-ui cancel button during streaming', async () => {
    let finishStream!: () => void;
    mockStreamRunEvents.mockImplementation(
      async (_runId: string, callbacks: AgentStreamCallbacks) => {
        callbacks.onReasoningDelta?.({ delta: '先排查数据库连接池与慢查询日志' });
        callbacks.onToolStarted?.({
          callId: 'call-1',
          name: 'get_operational_overview',
          argumentsPreview: '{}',
        });
        await new Promise<void>((resolve) => {
          finishStream = resolve;
        });
        callbacks.onToolCompleted?.({
          callId: 'call-1',
          name: 'get_operational_overview',
          status: 'succeeded',
          durationMs: 42,
          summary: 'ok',
        });
        callbacks.onTextDelta?.({ delta: '系统状态正常。' });
        callbacks.onRunCompleted?.({
          sessionId: sampleSessionDetail.id,
          rowVersion: '33333333-3333-3333-3333-333333333333',
          messageId: 'm-live',
          inputTokens: 120,
          outputTokens: 30,
          pendingApprovals: [],
          completedAtUtc: '2026-12-18T12:02:00Z',
        });
        return 5;
      },
    );

    const user = userEvent.setup();
    renderWorkbench();

    const textarea = await screen.findByRole('textbox');
    await user.type(textarea, '排查数据库连接状态');
    await user.click(screen.getByTestId('agent-send-btn'));

    await waitFor(() => {
      expect(screen.getByTestId('agent-reasoning-panel')).toBeInTheDocument();
      expect(screen.getByText(/先排查数据库连接池与慢查询日志/)).toBeInTheDocument();
      expect(screen.getByTestId('agent-tool-group')).toBeInTheDocument();
      const cancelBtn = screen.getByTestId('agent-cancel-btn');
      expect(cancelBtn).toHaveClass('aui-cancel-btn');
      expect(cancelBtn).not.toHaveClass('ant-btn-button');
    });

    finishStream();

    await waitFor(() => {
      expect(screen.queryByTestId('agent-cancel-btn')).not.toBeInTheDocument();
    });
  });

  it('renders persisted image thumbnail and opens formatted preview modal for text/json attachments', async () => {
    const imgFileId = '01950000-0000-7000-8000-000000000701';
    const jsonFileId = '01950000-0000-7000-8000-000000000702';
    mockGetSession.mockResolvedValue({
      ...sampleSessionDetail,
      messages: [
        {
          ...sampleSessionDetail.messages[0]!,
          attachments: [
            {
              fileName: 'dashboard.png',
              contentType: 'image/png',
              sizeBytes: 24576,
              kind: 'image',
              sha256Prefix: '111122223333',
              fileId: imgFileId,
            },
            {
              fileName: 'trace.json',
              contentType: 'application/json; charset=utf-8',
              sizeBytes: 128,
              kind: 'text',
              sha256Prefix: '444455556666',
              fileId: jsonFileId,
            },
          ],
        },
        sampleSessionDetail.messages[1]!,
      ],
    });
    mockFetchAttachmentText.mockResolvedValue('{"status":"error","code":503}');

    const user = userEvent.setup();
    renderWorkbench();

    const imgTile = await screen.findByTestId(`agent-att-tile-${imgFileId}`);
    expect(imgTile.querySelector('img')).toHaveAttribute(
      'src',
      `/api/v1/agents/sessions/${sampleSessionDetail.id}/attachments/${imgFileId}`,
    );

    const jsonTile = screen.getByTestId(`agent-att-tile-${jsonFileId}`);
    await user.click(jsonTile.querySelector('button')!);

    await waitFor(() => {
      expect(mockFetchAttachmentText).toHaveBeenCalledWith(
        sampleSessionDetail.id,
        jsonFileId,
        expect.anything(),
      );
      expect(screen.getByTestId('agent-attachment-preview-modal')).toBeInTheDocument();
      expect(screen.getByTestId('agent-attachment-preview-text')).toHaveTextContent('"code": 503');
      expect(screen.getByTestId('agent-attachment-download-link')).toHaveAttribute(
        'href',
        `/api/v1/agents/sessions/${sampleSessionDetail.id}/attachments/${jsonFileId}?download=true`,
      );
    });

    await user.click(screen.getByTestId('agent-attachment-preview-close'));
    await waitFor(() => {
      expect(screen.queryByTestId('agent-attachment-preview-modal')).not.toBeInTheDocument();
    });
  });

  it('switches session provider and model via searchable assistant-ui composer combobox and syncs header modelContext', async () => {
    const noApprovalDetail: AgentSessionDetailDto = {
      ...sampleSessionDetail,
      pendingApprovals: [],
    };
    const switchedDetail: AgentSessionDetailDto = {
      ...noApprovalDetail,
      providerId: providerQwenId,
      providerNameSnapshot: 'Qwen Gateway',
      endpointHostSnapshot: 'dashscope.aliyuncs.com',
      modelSnapshot: 'qwen-max',
      contextWindowTokens: 128000,
      effectiveCompactionTokenBudget: 119808,
      rowVersion: '99999999-9999-9999-9999-999999999999',
    };

    mockGetSession.mockResolvedValue(noApprovalDetail);
    mockSwitchSessionModel.mockResolvedValue(switchedDetail);

    const user = userEvent.setup();
    renderWorkbench();

    // Per-message model badge displays the model that produced the historical assistant message
    expect(
      await screen.findByTestId('agent-msg-model-01950000-0000-7000-8000-000000000003'),
    ).toHaveTextContent('deepseek-chat');

    // Open pure assistant-ui combobox in the composer toolbar
    const switcherTrigger = screen.getByTestId('agent-composer-model-switcher');
    expect(switcherTrigger).toHaveAttribute('role', 'combobox');
    await user.click(switcherTrigger);

    // Search filters out non-matching providers/models
    const searchInput = await screen.findByTestId('agent-model-switcher-search');
    await user.type(searchInput, 'qwen');

    expect(
      screen.queryByTestId(`agent-model-option-${providerDeepSeekId}-deepseek-chat`),
    ).not.toBeInTheDocument();
    expect(
      screen.getByTestId(`agent-model-option-${providerQwenId}-qwen-max`),
    ).toBeInTheDocument();

    // Navigate from qwen-plus (index 0) to qwen-max (index 1) via keyboard and select with Enter
    await user.keyboard('{ArrowDown}{Enter}');

    await waitFor(() => {
      expect(mockSwitchSessionModel).toHaveBeenCalledWith(noApprovalDetail.id, {
        providerId: providerQwenId,
        model: 'qwen-max',
        rowVersion: noApprovalDetail.rowVersion,
      });
      const trigger = screen.getByTestId('agent-composer-model-switcher');
      expect(trigger).toHaveTextContent('qwen-max');
      expect(trigger).toHaveAttribute('title', expect.stringContaining('Qwen Gateway · qwen-max'));
      // Header no longer duplicates the model pill while provider is healthy
      expect(screen.queryByTestId('agent-session-pinned-tag')).not.toBeInTheDocument();
      expect(screen.getByTestId('agent-session-context-bar')).toHaveTextContent('4,800 / 119,808 tokens（4%）');
    });

    // Re-open switcher, choose High reasoning effort (keeps menu open), and verify payload on send
    await user.click(screen.getByTestId('agent-composer-model-switcher'));
    const highEffortBtn = await screen.findByTestId('agent-effort-option-high');
    await user.click(highEffortBtn);
    expect(screen.getByTestId('agent-model-switcher-menu')).toBeInTheDocument();
    expect(screen.getByTestId('agent-model-effort-badge')).toHaveTextContent('思考·高');

    // Close with Escape and send a message
    await user.keyboard('{Escape}');
    mockStreamRunEvents.mockResolvedValue(1);
    const textarea = screen.getByRole('textbox');
    await user.type(textarea, '排查数据库连接池抖动');
    await user.click(screen.getByTestId('agent-send-btn'));

    await waitFor(() => {
      expect(mockStartSessionRun).toHaveBeenCalledWith(
        switchedDetail.id,
        {
          message: '排查数据库连接池抖动',
          rowVersion: switchedDetail.rowVersion,
          reasoningEffort: 'high',
        },
      );
      expect(mockStreamRunEvents).toHaveBeenCalledWith(
        sampleBgRun.id,
        expect.any(Object),
        expect.objectContaining({ afterSeq: 0 }),
      );
    });
  });

  it('opens fresh draft mode via ?agent=<slug>, applies agent defaults, and creates session for that role', async () => {
    mockGetCatalog.mockResolvedValue({
      ...sampleCatalog,
      agents: [
        ...sampleCatalog.agents,
        {
          name: 'audit-compliance-analyst',
          displayName: '安全与审计合规分析师',
          description: '只读分析审计日志与权限合规风险',
          icon: 'SafetyCertificateOutlined',
          category: 'compliance',
          isBuiltIn: true,
          defaultProviderId: providerQwenId,
          defaultModel: 'qwen-max',
          defaultReasoningEffort: 'high',
          suggestedPrompts: ['盘点高权限角色清单'],
          availableTools: [],
        },
      ],
    });
    mockStreamRunEvents.mockResolvedValue(1);

    const user = userEvent.setup();
    renderWorkbench('/agents?agent=audit-compliance-analyst');

    await waitFor(() => {
      expect(screen.getByTestId('agent-welcome-role-picker')).toBeInTheDocument();
      expect(
        screen.getByTestId('agent-welcome-role-audit-compliance-analyst'),
      ).toHaveAttribute('aria-checked', 'true');
      expect(screen.getByTestId('agent-composer-model-switcher')).toHaveTextContent('qwen-max');
      expect(screen.getByTestId('agent-composer-model-switcher')).toHaveAttribute(
        'title',
        expect.stringContaining('Qwen Gateway · qwen-max'),
      );
      expect(screen.getByTestId('agent-model-effort-badge')).toHaveTextContent('思考·高');
    });

    const textarea = screen.getByRole('textbox');
    await user.type(textarea, '分析最近异常权限变更');
    await user.click(screen.getByTestId('agent-send-btn'));

    await waitFor(() => {
      expect(mockCreateSession).toHaveBeenCalledWith({
        agentName: 'audit-compliance-analyst',
        providerId: providerQwenId,
        model: 'qwen-max',
      });
    });
  });

  it('locks historical session read-only and disables model switcher when bound agent was deleted', async () => {
    const deletedAgentSummary: AgentSessionSummaryDto = {
      ...sampleSessionSummary,
      agentName: 'retired-custom-agent',
      isAgentAvailable: false,
      agentUnavailableCode: 'AGENT_DEFINITION_DELETED',
    };
    const deletedAgentDetail: AgentSessionDetailDto = {
      ...sampleSessionDetail,
      ...deletedAgentSummary,
      agentDisplayName: '已下线自定义专家',
      pendingApprovals: [],
    };
    mockListSessions.mockResolvedValue([deletedAgentSummary]);
    mockGetSession.mockResolvedValue(deletedAgentDetail);

    renderWorkbench();

    await waitFor(() => {
      const alert = screen.getByTestId('agent-session-readonly-alert');
      expect(alert).toHaveTextContent('当前会话绑定的智能体不可用');
      expect(alert).toHaveTextContent('已下线自定义专家');
    });

    expect(screen.getByRole('textbox')).toBeDisabled();
    expect(screen.getByTestId('agent-composer-model-switcher')).toBeDisabled();
  });

  it('automatically resumes an in-flight background run when loading a session after refresh', async () => {
    mockGetActiveSessionRun.mockResolvedValueOnce(sampleBgRun);
    let releaseResume!: () => void;
    mockStreamRunEvents.mockImplementation(
      async (_runId: string, callbacks: AgentStreamCallbacks) => {
        callbacks.onTextDelta?.({ delta: '断线重连后继续输出诊断结论。' });
        await new Promise<void>((resolve) => {
          releaseResume = resolve;
        });
        callbacks.onRunCompleted?.({
          sessionId: sampleSessionDetail.id,
          rowVersion: 'rv-after-resume',
          messageId: 'm-resumed',
          inputTokens: 50,
          outputTokens: 20,
          pendingApprovals: [],
          completedAtUtc: '2026-12-19T08:01:00Z',
        });
        return 3;
      },
    );

    renderWorkbench();

    await waitFor(
      () => {
        expect(mockStreamRunEvents).toHaveBeenCalledWith(
          sampleBgRun.id,
          expect.any(Object),
          expect.objectContaining({ afterSeq: 0 }),
        );
        expect(screen.getByText(/断线重连后继续输出诊断结论/)).toBeInTheDocument();
      },
      { timeout: 5000 },
    );

    releaseResume();

    await waitFor(() => {
      expect(screen.queryByTestId('agent-cancel-btn')).not.toBeInTheDocument();
    });
  });

  it('selects the handed-off session directly when navigated with ?sessionId= from Copilot drawer', async () => {
    const secondSessionId = '01950000-0000-7000-8000-000000000088';
    const secondSessionSummary: AgentSessionSummaryDto = {
      ...sampleSessionSummary,
      id: secondSessionId,
      title: '来自侧边助手的会话',
    };
    const secondSessionDetail: AgentSessionDetailDto = {
      ...sampleSessionDetail,
      ...secondSessionSummary,
      pendingApprovals: [],
    };
    mockListSessions.mockResolvedValue([sampleSessionSummary, secondSessionSummary]);
    mockGetSession.mockImplementation(async (id: string) =>
      id === secondSessionId ? secondSessionDetail : sampleSessionDetail,
    );

    renderWorkbench(`/agents?sessionId=${secondSessionId}`);

    await waitFor(() => {
      expect(mockGetSession).toHaveBeenCalledWith(secondSessionId, expect.anything());
      expect(screen.getAllByText('来自侧边助手的会话').length).toBeGreaterThan(0);
    });
  });

  it('toggles between execute and plan mode via switchSessionMode API', async () => {
    const user = userEvent.setup();
    mockSwitchSessionMode.mockResolvedValueOnce({
      ...sampleSessionDetail,
      agentMode: 'plan',
      rowVersion: 'rv-plan-1',
    });

    renderWorkbench();

    const modeBtn = await screen.findByTestId('agent-mode-toggle-btn');
    expect(modeBtn).toHaveAttribute('data-mode', 'execute');

    await user.click(modeBtn);

    await waitFor(() => {
      expect(mockSwitchSessionMode).toHaveBeenCalledWith(sampleSessionDetail.id, {
        mode: 'plan',
        rowVersion: sampleSessionDetail.rowVersion,
      });
    });

    await waitFor(() => {
      expect(screen.getByTestId('agent-mode-toggle-btn')).toHaveAttribute('data-mode', 'plan');
    });
  });

  it('renders batch approval panel for concurrent write tools and submits all decisions together', async () => {
    const user = userEvent.setup();
    const batchDetail: AgentSessionDetailDto = {
      ...sampleSessionDetail,
      pendingApprovals: [
        {
          requestId: 'req-batch-1',
          toolName: 'evict_cache_target',
          argumentsJson: '{"region":"settings"}',
          createdAtUtc: '2026-12-20T00:00:00Z',
        },
        {
          requestId: 'req-batch-2',
          toolName: 'trigger_recurring_task',
          argumentsJson: '{"jobId":"ops-digest"}',
          createdAtUtc: '2026-12-20T00:00:00Z',
        },
      ],
    };
    mockGetSession.mockResolvedValue(batchDetail);
    mockStartApprovalRun.mockResolvedValueOnce(sampleBgRun);
    mockStreamRunEvents.mockResolvedValueOnce(1);

    renderWorkbench();

    await screen.findByTestId('agent-batch-approval-panel');
    await user.click(screen.getByTestId('agent-batch-submit-btn'));

    await waitFor(() => {
      expect(mockStartApprovalRun).toHaveBeenCalledWith(
        batchDetail.id,
        expect.objectContaining({
          rowVersion: batchDetail.rowVersion,
          decisions: [
            { requestId: 'req-batch-1', approved: true, reason: null },
            { requestId: 'req-batch-2', approved: true, reason: null },
          ],
        }),
      );
    });
  });
});
