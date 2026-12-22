import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { App as AntdApp } from 'antd';
import { MemoryRouter } from 'react-router-dom';
import { beforeEach, describe, expect, it, vi } from 'vitest';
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
const mockGetSession = vi.fn();
const mockGetSessionMessages = vi.fn();
const mockSwitchActiveBranch = vi.fn();
const mockSubmitMessageFeedback = vi.fn();
const mockDeleteMessageFeedback = vi.fn();
const mockDeleteMemory = vi.fn();
const mockStartSessionRun = vi.fn();
const mockStartReloadRun = vi.fn();
const mockStartEditRun = vi.fn();
const mockStreamRunEvents = vi.fn();
const mockGetActiveSessionRun = vi.fn();
const mockInjectRunMessage = vi.fn();
const mockGetUsage = vi.fn();

vi.mock('@/features/agents/api', async (importOriginal) => {
  const actual = await importOriginal<typeof AgentsApiModule>();
  return {
    ...actual,
    agentsApi: {
      ...actual.agentsApi,
      getCatalog: (...args: unknown[]) => mockGetCatalog(...args),
      listSessions: (...args: unknown[]) => mockListSessions(...args),
      getSession: (...args: unknown[]) => mockGetSession(...args),
      getSessionMessages: (...args: unknown[]) => mockGetSessionMessages(...args),
      switchActiveBranch: (...args: unknown[]) => mockSwitchActiveBranch(...args),
      submitMessageFeedback: (...args: unknown[]) => mockSubmitMessageFeedback(...args),
      deleteMessageFeedback: (...args: unknown[]) => mockDeleteMessageFeedback(...args),
      deleteMemory: (...args: unknown[]) => mockDeleteMemory(...args),
      startSessionRun: (...args: unknown[]) => mockStartSessionRun(...args),
      startReloadRun: (...args: unknown[]) => mockStartReloadRun(...args),
      startEditRun: (...args: unknown[]) => mockStartEditRun(...args),
      streamRunEvents: (...args: unknown[]) => mockStreamRunEvents(...args),
      getActiveSessionRun: (...args: unknown[]) => mockGetActiveSessionRun(...args),
      injectRunMessage: (...args: unknown[]) => mockInjectRunMessage(...args),
      getUsage: (...args: unknown[]) => mockGetUsage(...args),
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
const sessionId = '01950000-0000-7000-8000-000000000901';
const userMsgId = '01950000-0000-7000-8000-000000000911';
const assistantMsgV1Id = '01950000-0000-7000-8000-000000000912';
const assistantMsgV2Id = '01950000-0000-7000-8000-000000000913';
const earlierUserMsgId = '01950000-0000-7000-8000-000000000900';

const catalogFixture: AgentCatalogResponseDto = {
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
  enabledSkillCount: 1,
  availableSkills: [
    {
      slug: 'db-latency-runbook',
      name: '数据库延迟排查手册',
      category: 'ops',
      description: '排查慢查询与连接池瓶颈',
    },
  ],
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
      models: ['qwen-plus'],
      isDefault: false,
      contextWindowTokens: 128000,
    },
  ],
  agents: [
    {
      name: 'ops-troubleshooter',
      displayName: '系统运维排查助手',
      description: '运维诊断助手',
      suggestedPrompts: ['检查当前运行概况'],
      availableTools: [
        {
          name: 'get_operational_overview',
          description: '获取系统运行概况',
          requiredPermission: 'monitoring.read',
          requiresApproval: false,
          category: 'monitoring',
          source: 'builtin',
        },
      ],
    },
  ],
};

const sessionSummaryFixture: AgentSessionSummaryDto = {
  id: sessionId,
  agentName: 'ops-troubleshooter',
  title: '核心告警与慢查询排查',
  providerId: providerDeepSeekId,
  providerSource: 'db',
  providerNameSnapshot: 'DeepSeek Prod',
  providerTypeSnapshot: 'OpenAICompatible',
  endpointHostSnapshot: 'api.deepseek.com',
  modelSnapshot: 'deepseek-chat',
  isProviderAvailable: true,
  providerUnavailableCode: null,
  messageCount: 3,
  hasPendingApproval: false,
  lastMessageAtUtc: '2026-12-20T10:05:00Z',
  createdAtUtc: '2026-12-20T10:00:00Z',
  updatedAtUtc: '2026-12-20T10:05:00Z',
  rowVersion: 'rv-enh-1',
};

const baseDetailFixture: AgentSessionDetailDto = {
  ...sessionSummaryFixture,
  contextWindowTokens: 64000,
  effectiveCompactionTokenBudget: 24000,
  lastContextTokens: 1200,
  pendingApprovals: [],
  todos: [],
  activeLeafMessageId: assistantMsgV2Id,
  hasEarlierMessages: true,
  oldestLoadedMessageId: userMsgId,
  branchNodes: [
    {
      id: userMsgId,
      parentMessageId: null,
      role: 'user',
      createdAtUtc: '2026-12-20T10:01:00Z',
    },
    {
      id: assistantMsgV1Id,
      parentMessageId: userMsgId,
      role: 'assistant',
      createdAtUtc: '2026-12-20T10:02:00Z',
    },
    {
      id: assistantMsgV2Id,
      parentMessageId: userMsgId,
      role: 'assistant',
      createdAtUtc: '2026-12-20T10:03:00Z',
    },
  ],
  followUpSuggestions: [
    { title: '深入分析 502 根因', prompt: '请结合最近 1 小时错误日志分析 502 根因' },
    { title: '导出排障检查单', prompt: '生成一份可直接执行的运维检查清单' },
  ],
  messages: [
    {
      id: userMsgId,
      parentMessageId: null,
      role: 'user',
      content: '请帮我排查当前网关 502 告警并检查知识库与系统概况',
      toolCalls: [],
      attachments: [],
      traceId: 'trace-u1',
      inputTokens: null,
      outputTokens: null,
      createdAtUtc: '2026-12-20T10:01:00Z',
    },
    {
      id: assistantMsgV2Id,
      parentMessageId: userMsgId,
      role: 'assistant',
      content: '已完成系统快照与告警检索，网关 502 与上游连接池耗尽高度相关。',
      providerNameSnapshot: 'DeepSeek Prod',
      modelSnapshot: 'deepseek-chat',
      traceId: 'trace-a2',
      inputTokens: 620,
      outputTokens: 180,
      createdAtUtc: '2026-12-20T10:03:00Z',
      status: 'completed',
      timing: {
        ttftMs: 420,
        totalDurationMs: 2800,
        tokensPerSecond: 64.3,
      },
      feedback: null,
      toolCalls: [
        {
          callId: 'tc-overview',
          name: 'get_operational_overview',
          status: 'completed',
          durationMs: 35,
          summary: 'overview snapshot',
          resultJson: JSON.stringify({
            overallStatus: 'Degraded',
            activeAlerts: 3,
            failedJobs: 1,
            totalRequests: 14820,
          }),
        },
        {
          callId: 'tc-alerts',
          name: 'list_alerts',
          status: 'completed',
          durationMs: 28,
          summary: 'alerts',
          resultJson: JSON.stringify({
            total: 1,
            items: [
              {
                id: 'al-1',
                severity: 'Critical',
                status: 'Active',
                ruleName: 'Gateway502Spike',
                message: '5xx ratio exceeded 5%',
              },
            ],
          }),
        },
        {
          callId: 'tc-kb',
          name: 'search_knowledge_base',
          status: 'completed',
          durationMs: 41,
          summary: 'kb hits',
          resultJson: JSON.stringify({
            items: [
              {
                documentTitle: '[运维手册] 网关 502 应急手册',
                content: '优先检查上游数据库连接池与 KeepAlive 超时配置。',
                rrfScore: 0.0328,
              },
            ],
          }),
        },
        {
          callId: 'tc-mem',
          name: 'save_memory',
          status: 'completed',
          durationMs: 12,
          summary: 'saved',
          argumentsJson: JSON.stringify({ content: '网关高峰期连接池上限为 200' }),
          resultJson: JSON.stringify({
            id: 'mem-undo-1',
            content: '网关高峰期连接池上限为 200',
          }),
        },
      ],
      attachments: [],
    },
  ],
};

function renderPage() {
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
          <MemoryRouter initialEntries={['/agents']}>
            <AgentWorkbenchPage />
          </MemoryRouter>
        </AntdApp>
      </I18nProvider>
    </QueryClientProvider>,
  );
}

describe('AgentChatEnhancements (Batches 1-4)', () => {
  beforeEach(() => {
    vi.clearAllMocks();
    window.localStorage.clear();
    mockGetCatalog.mockResolvedValue(catalogFixture);
    mockListSessions.mockResolvedValue([sessionSummaryFixture]);
    mockGetSession.mockResolvedValue(baseDetailFixture);
    mockGetActiveSessionRun.mockResolvedValue(null);
    mockStreamRunEvents.mockResolvedValue(1);
    mockStartSessionRun.mockResolvedValue({
      id: 'run-new-1',
      sessionId,
      kind: 'Chat',
      status: 'Running',
      createdAtUtc: '2026-12-20T10:06:00Z',
      startedAtUtc: '2026-12-20T10:06:00Z',
    });
    mockStartReloadRun.mockResolvedValue({
      id: 'run-reload-1',
      sessionId,
      kind: 'Chat',
      status: 'Running',
      createdAtUtc: '2026-12-20T10:06:00Z',
      startedAtUtc: '2026-12-20T10:06:00Z',
    });
    mockStartEditRun.mockResolvedValue({
      id: 'run-edit-1',
      sessionId,
      kind: 'Chat',
      status: 'Running',
      createdAtUtc: '2026-12-20T10:06:00Z',
      startedAtUtc: '2026-12-20T10:06:00Z',
    });
  });

  it('renders structured tool cards (KPI overview, alerts, knowledge, memory undo) and persisted timing metrics', async () => {
    mockDeleteMemory.mockResolvedValue(undefined);
    const user = userEvent.setup();
    renderPage();

    expect(await screen.findByTestId('agent-tool-card-overview')).toHaveTextContent('Degraded');
    // Trigger popover headers must stay hidden when neither "/" nor "@" is active
    expect(document.querySelector('.aui-trigger-popover-header')).toBeNull();
    expect(screen.queryByTestId('agent-slash-popover')).not.toBeInTheDocument();
    expect(screen.queryByTestId('agent-mention-popover')).not.toBeInTheDocument();
    expect(screen.getByTestId('agent-tool-card-overview')).toHaveTextContent('14,820');
    expect(screen.getByTestId('agent-tool-card-alerts')).toHaveTextContent('Gateway502Spike');
    expect(screen.getByTestId('agent-tool-card-knowledge')).toHaveTextContent('网关 502 应急手册');
    expect(screen.getByTestId('agent-tool-card-knowledge')).toHaveTextContent('0.0328');
    expect(screen.getByTestId('agent-memory-chip')).toHaveTextContent('网关高峰期连接池上限为 200');
    expect(screen.getByTestId('agent-msg-timing')).toHaveTextContent('0.4s');
    expect(screen.getByTestId('agent-msg-timing')).toHaveTextContent('64.3 tok/s');

    await user.click(screen.getByTestId('agent-memory-chip-undo'));
    await waitFor(() => {
      expect(mockDeleteMemory).toHaveBeenCalledWith('mem-undo-1');
    });
  });

  it('supports branch switching, message regeneration, inline user message edit, and positive/negative feedback', async () => {
    mockSwitchActiveBranch.mockResolvedValue({
      ...baseDetailFixture,
      activeLeafMessageId: assistantMsgV1Id,
      messages: [
        baseDetailFixture.messages[0]!,
        {
          ...baseDetailFixture.messages[1]!,
          id: assistantMsgV1Id,
          content: '这是第一版回复内容。',
          toolCalls: [],
        },
      ],
    });
    mockSubmitMessageFeedback.mockImplementation(
      async (_sid: string, _mid: string, input: { rating: string; category?: string | null; comment?: string | null }) => ({
        rating: input.rating,
        category: input.category ?? null,
        comment: input.comment ?? null,
        updatedAtUtc: '2026-12-20T10:07:00Z',
      }),
    );
    mockDeleteMessageFeedback.mockResolvedValue(undefined);

    const user = userEvent.setup();
    renderPage();

    // Sibling branch indicator 2 / 2
    expect(await screen.findByTestId(`agent-branch-count-${assistantMsgV2Id}`)).toHaveTextContent('2 / 2');

    // Positive feedback submit then clear toggle
    await user.click(screen.getByTestId(`agent-feedback-pos-${assistantMsgV2Id}`));
    await waitFor(() => {
      expect(mockSubmitMessageFeedback).toHaveBeenCalledWith(sessionId, assistantMsgV2Id, {
        rating: 'positive',
        category: null,
        comment: null,
      });
    });

    await user.click(screen.getByTestId(`agent-feedback-pos-${assistantMsgV2Id}`));
    await waitFor(() => {
      expect(mockDeleteMessageFeedback).toHaveBeenCalledWith(sessionId, assistantMsgV2Id);
    });

    // Negative feedback modal with category + comment
    await user.click(screen.getByTestId(`agent-feedback-neg-${assistantMsgV2Id}`));
    await user.click(await screen.findByTestId('agent-feedback-cat-inaccurate'));
    await user.type(screen.getByTestId('agent-feedback-comment-input'), '连接池数据需核实');
    const modalOkButtons = screen.getAllByRole('button', { name: /需改进/ });
    await user.click(modalOkButtons[modalOkButtons.length - 1]!);
    await waitFor(() => {
      expect(mockSubmitMessageFeedback).toHaveBeenCalledWith(sessionId, assistantMsgV2Id, {
        rating: 'negative',
        category: 'inaccurate',
        comment: '连接池数据需核实',
      });
    });

    // Reload assistant response
    await user.click(screen.getByTestId(`agent-reload-btn-${assistantMsgV2Id}`));
    await waitFor(() => {
      expect(mockStartReloadRun).toHaveBeenCalledWith(sessionId, userMsgId, {
        rowVersion: baseDetailFixture.rowVersion,
        reasoningEffort: null,
      });
    });

    // Inline edit user message
    await user.click(screen.getByTestId(`agent-edit-btn-${userMsgId}`));
    const editArea = await screen.findByTestId('agent-edit-textarea');
    await user.clear(editArea);
    await user.type(editArea, '改为排查数据库主从复制延迟');
    await user.click(screen.getByTestId('agent-edit-save-btn'));
    await waitFor(() => {
      expect(mockStartEditRun).toHaveBeenCalledWith(sessionId, userMsgId, {
        message: '改为排查数据库主从复制延迟',
        rowVersion: baseDetailFixture.rowVersion,
        reasoningEffort: null,
      });
    });

    // Switch to previous branch (1 / 2)
    await user.click(screen.getByTestId(`agent-branch-prev-${assistantMsgV2Id}`));
    await waitFor(() => {
      expect(mockSwitchActiveBranch).toHaveBeenCalledWith(sessionId, assistantMsgV1Id);
      expect(screen.getByText('这是第一版回复内容。')).toBeInTheDocument();
    });
  });

  it('loads earlier messages via cursor pagination, sends follow-up suggestions, searches thread, and restores saved draft', async () => {
    window.localStorage.setItem(
      'ea:agent-composer-drafts:v1',
      JSON.stringify({
        [sessionId]: {
          text: '待发送的未完成排障草稿',
          updatedAt: Date.now(),
        },
      }),
    );

    mockGetSessionMessages.mockResolvedValue({
      messages: [
        {
          id: earlierUserMsgId,
          parentMessageId: null,
          role: 'user',
          content: '更早历史提问：检查定时任务积压',
          toolCalls: [],
          attachments: [],
          traceId: 'trace-old',
          inputTokens: null,
          outputTokens: null,
          createdAtUtc: '2026-12-20T09:50:00Z',
        },
      ],
      hasEarlierMessages: false,
      oldestLoadedMessageId: earlierUserMsgId,
    });

    const user = userEvent.setup();
    renderPage();

    // Draft restore banner
    expect(await screen.findByTestId('agent-draft-restore-banner')).toBeInTheDocument();
    await user.click(screen.getByTestId('agent-draft-restore-btn'));
    expect(screen.getByRole('textbox')).toHaveValue('待发送的未完成排障草稿');

    // Load earlier messages pagination
    await user.click(screen.getByTestId('agent-load-earlier-btn'));
    await waitFor(() => {
      expect(mockGetSessionMessages).toHaveBeenCalledWith(sessionId, {
        beforeMessageId: userMsgId,
        limit: 50,
      });
      expect(screen.getByText('更早历史提问：检查定时任务积压')).toBeInTheDocument();
    });

    // In-thread search bar
    await user.click(screen.getByTestId('agent-search-open-btn'));
    const searchInput = await screen.findByTestId('agent-conversation-search-input');
    await user.type(searchInput, '502');
    await waitFor(() => {
      expect(screen.getByTestId('agent-conversation-search-count')).toHaveTextContent('1 / 2');
    });

    // Follow-up suggestion click starts a run
    const suggestionChips = screen.getAllByTestId('agent-followup-chip');
    expect(suggestionChips).toHaveLength(2);
    await user.click(suggestionChips[0]!);
    await waitFor(() => {
      expect(mockStartSessionRun).toHaveBeenCalledWith(
        sessionId,
        expect.objectContaining({
          message: '请结合最近 1 小时错误日志分析 502 根因',
        }),
      );
    });
  });

  it('displays live connection banner, inline guardrail notice, live follow-up suggestions, and usage feedback breakdown', async () => {
    let resumeWithGuardrail!: () => void;
    let finishStream!: () => void;
    mockStreamRunEvents.mockImplementation(
      async (_runId: string, callbacks: AgentStreamCallbacks) => {
        callbacks.onReconnecting?.(2);
        await new Promise<void>((resolve) => {
          resumeWithGuardrail = resolve;
        });
        callbacks.onGuardrailBlocked?.({
          ruleName: 'NoDestructiveSql',
          phase: 'PostModelCall',
          message: '检测到潜在破坏性 SQL 已自动拦截',
        });
        await new Promise<void>((resolve) => {
          finishStream = resolve;
        });
        callbacks.onSuggestionsUpdated?.({
          sessionId,
          suggestions: [{ title: '查看审计护栏日志', prompt: '查看最近的护栏拦截审计记录' }],
        });
        callbacks.onRunCompleted?.({
          sessionId,
          rowVersion: 'rv-enh-2',
          messageId: assistantMsgV2Id,
          inputTokens: 100,
          outputTokens: 40,
          timing: { ttftMs: 250, totalDurationMs: 1200, tokensPerSecond: 33.3 },
          pendingApprovals: [],
          completedAtUtc: '2026-12-20T10:08:00Z',
        });
        return 4;
      },
    );
    mockGetUsage.mockResolvedValue({
      days: 7,
      scope: 'mine',
      totalSessions: 2,
      totalChatRuns: 5,
      totalDiagnosisRuns: 0,
      totalInputTokens: 2000,
      totalOutputTokens: 800,
      todayUserTokensUsed: 500,
      dailyUserTokenBudget: 10000,
      todayGlobalTokensUsed: 500,
      dailyGlobalTokenBudget: 100000,
      byProviderModel: [
        {
          providerName: 'DeepSeek Prod',
          model: 'deepseek-chat',
          runs: 5,
          inputTokens: 2000,
          outputTokens: 800,
          positiveFeedbackCount: 4,
          negativeFeedbackCount: 1,
        },
      ],
      dailySeries: [],
    });

    const user = userEvent.setup();
    renderPage();

    const textarea = await screen.findByRole('textbox');
    await user.type(textarea, '执行高危清理命令');
    await user.click(screen.getByTestId('agent-send-btn'));

    await waitFor(() => {
      expect(screen.getByTestId('agent-connection-banner')).toHaveTextContent('第 2 次重连');
    });

    resumeWithGuardrail();

    await waitFor(() => {
      expect(screen.getByTestId('agent-connection-banner')).toHaveTextContent('流式连接已恢复');
      expect(screen.getByTestId('agent-guardrail-notice')).toHaveTextContent('NoDestructiveSql');
    });

    finishStream();

    await waitFor(() => {
      expect(screen.getByTestId('agent-followup-suggestions')).toHaveTextContent('查看审计护栏日志');
    });

    // Usage drawer feedback ratio column
    await user.click(screen.getByTestId('agent-usage-btn'));
    await waitFor(() => {
      expect(screen.getByTestId('usage-feedback-deepseek-chat')).toHaveTextContent('+4');
      expect(screen.getByTestId('usage-feedback-deepseek-chat')).toHaveTextContent('-1');
      expect(screen.getByTestId('usage-feedback-deepseek-chat')).toHaveTextContent('(80%)');
    });
  });

  it('shows truncated/empty reply inline notice with continue CTA and keeps secondary actions inside overflow menu', async () => {
    const emptyTruncatedMsgId = '01950000-0000-7000-8000-000000000920';
    mockGetSession.mockResolvedValue({
      ...baseDetailFixture,
      activeLeafMessageId: emptyTruncatedMsgId,
      branchNodes: [
        {
          id: userMsgId,
          parentMessageId: null,
          role: 'user',
          createdAtUtc: '2026-12-20T10:01:00Z',
        },
        {
          id: emptyTruncatedMsgId,
          parentMessageId: userMsgId,
          role: 'assistant',
          createdAtUtc: '2026-12-20T10:04:00Z',
        },
      ],
      messages: [
        baseDetailFixture.messages[0]!,
        {
          id: emptyTruncatedMsgId,
          parentMessageId: userMsgId,
          role: 'assistant',
          content: '',
          providerNameSnapshot: 'DeepSeek Prod',
          modelSnapshot: 'deepseek-chat',
          traceId: 'trace-trunc',
          inputTokens: 16378,
          outputTokens: 2048,
          createdAtUtc: '2026-12-20T10:04:00Z',
          status: 'completed',
          statusDetail: {
            phase: 'max_output_tokens',
            ruleName: '2048',
          },
          toolCalls: [
            {
              callId: 'tc-1',
              name: 'get_cache_stats',
              status: 'completed',
              durationMs: 1200,
              summary: 'ok',
            },
          ],
          attachments: [],
        },
      ],
    });

    const user = userEvent.setup();
    renderPage();

    const notice = await screen.findByTestId('agent-empty-or-truncated-notice');
    expect(notice).toHaveAttribute('data-anomaly-kind', 'truncated-empty');
    expect(notice).toHaveTextContent('输出已达最大 Token 上限');
    expect(notice).toHaveTextContent('2048');

    // Compact overflow menu button exists instead of flat secondary buttons
    const moreBtn = screen.getByTestId(`agent-more-actions-btn-${emptyTruncatedMsgId}`);
    expect(moreBtn).toBeInTheDocument();
    expect(screen.queryByTestId(`agent-export-md-btn-${emptyTruncatedMsgId}`)).not.toBeInTheDocument();

    // Clicking "Continue" sends the continuation prompt
    await user.click(screen.getByTestId('agent-truncated-continue-btn'));
    await waitFor(() => {
      expect(mockStartSessionRun).toHaveBeenCalledWith(
        sessionId,
        expect.objectContaining({
          message: expect.stringContaining('上一轮输出达到了长度上限'),
        }),
      );
    });
  });
});
