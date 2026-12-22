import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import {
  createMessageQueue,
  useExternalStoreRuntime,
  WebSpeechDictationAdapter,
  WebSpeechSynthesisAdapter,
  type AppendMessage,
  type ExternalStoreThreadListAdapter,
  type FeedbackAdapter,
  type MessageQueueController,
  type MessageTiming,
  type ThreadMessageLike,
  type ThreadSuggestion,
} from '@assistant-ui/react';
import type {
  AgentFollowUpSuggestionDto,
  AgentMessageDto,
  AgentMessageFeedbackDto,
  AgentMessageStatusDetailDto,
  AgentSessionSummaryDto,
  AgentToolCallTraceDto,
} from '../types';
import type {
  AgentCancelledTurnSnapshot,
  AgentGuardrailNoticeInfo,
} from '../hooks/useAgentSessionStream';
import type { PreviewableAttachment } from '../utils/attachments';

export interface WorkbenchDisplayMessage {
  id: string;
  sessionId: string | null;
  parentMessageId?: string | null;
  role: 'user' | 'assistant';
  content: string;
  reasoning?: string;
  reasoningStartedAt?: number | null;
  reasoningCompletedAt?: number | null;
  runStartedAt?: number | null;
  toolCalls: AgentToolCallTraceDto[];
  attachments: PreviewableAttachment[];
  providerNameSnapshot?: string | null;
  modelSnapshot?: string | null;
  inputTokens: number | null;
  outputTokens: number | null;
  createdAtUtc: string | null;
  isStreamingPlaceholder?: boolean;
  status?: 'completed' | 'cancelled' | 'content_filter' | 'error';
  statusDetail?: AgentMessageStatusDetailDto | null;
  guardrailNotice?: AgentGuardrailNoticeInfo | null;
  timing?: MessageTiming;
  feedback?: AgentMessageFeedbackDto | null;
}

interface UseEnterpriseAgentRuntimeOptions {
  activeSessionId: string | null;
  activeRunId?: string | null;
  sessions: AgentSessionSummaryDto[];
  persistedMessages: AgentMessageDto[];
  followUpSuggestions?: AgentFollowUpSuggestionDto[];
  hasEarlier?: boolean;
  onLoadEarlier?: () => Promise<void>;
  isLoadingSession: boolean;
  isStreaming: boolean;
  isReadOnly: boolean;
  streamingUserText: string | null;
  streamingAttachments: PreviewableAttachment[];
  streamingReasoningText: string;
  reasoningStartedAt: number | null;
  reasoningCompletedAt: number | null;
  runStartedAt: number | null;
  streamingAssistantText: string;
  streamingTools: AgentToolCallTraceDto[];
  streamingGuardrail?: AgentGuardrailNoticeInfo | null;
  cancelledTurn?: AgentCancelledTurnSnapshot | null;
  timingByMessageId?: Record<string, MessageTiming>;
  guardrailByMessageId?: Record<string, AgentGuardrailNoticeInfo>;
  speechLanguage?: string;
  onSelectSession: (sessionId: string) => void;
  onNewSession: () => void;
  onDeleteSession: (sessionId: string) => void;
  onSendMessage: (text: string) => Promise<void>;
  onReloadMessage?: (targetMessageId: string) => Promise<void>;
  onEditMessage?: (targetMessageId: string, newText: string) => Promise<void>;
  onSubmitFeedback?: (
    messageId: string,
    rating: 'positive' | 'negative',
    comment?: string,
  ) => Promise<void> | void;
  onSteerMessage?: (text: string) => Promise<boolean>;
  onCancelRun: () => void;
}

function formatMessageWithQuote(message: AppendMessage): string {
  const text = message.content
    .filter((part): part is { type: 'text'; text: string } => part.type === 'text')
    .map((part) => part.text)
    .join('\n')
    .trim();

  if (!text) return '';

  const custom = message.metadata?.custom as
    | { quote?: { text?: string; messageId?: string } }
    | undefined;
  const quoteText = custom?.quote?.text?.trim();
  if (!quoteText) return text;

  const blockquote = quoteText
    .split(/\r?\n/)
    .map((line) => `> ${line}`)
    .join('\n');
  return `${blockquote}\n\n${text}`;
}

function detectLegacyGuardrailNotice(content: string): AgentGuardrailNoticeInfo | null {
  const match = content.match(/^>\s*\*\*动态安全护栏已阻断（([^）]+)）\*\*[：:]\s*(.+)$/m);
  if (!match) return null;
  return {
    ruleName: match[1]!.trim(),
    phase: 'PolicyGuardrail',
    message: match[2]!.trim(),
  };
}

function normalizePersistedStatus(
  raw: string | undefined,
  hasGuardrail: boolean,
): 'completed' | 'cancelled' | 'content_filter' | 'error' {
  if (raw === 'cancelled') return 'cancelled';
  if (raw === 'content_filter' || hasGuardrail) return 'content_filter';
  if (raw === 'error') return 'error';
  return 'completed';
}

function buildPersistedTiming(msg: AgentMessageDto): MessageTiming | undefined {
  if (!msg.timing) return undefined;
  const { ttftMs, totalDurationMs, tokensPerSecond } = msg.timing;
  if (ttftMs == null && totalDurationMs == null && tokensPerSecond == null) {
    return undefined;
  }
  return {
    streamStartTime: 0,
    firstTokenTime: ttftMs ?? undefined,
    totalStreamTime: totalDurationMs ?? undefined,
    tokensPerSecond: tokensPerSecond ?? undefined,
    tokenCount: msg.outputTokens ?? undefined,
    totalChunks: 1,
    toolCallCount: msg.toolCalls.length,
  };
}

export function useEnterpriseAgentRuntime({
  activeSessionId,
  activeRunId = null,
  sessions,
  persistedMessages,
  followUpSuggestions,
  hasEarlier = false,
  onLoadEarlier,
  isLoadingSession,
  isStreaming,
  isReadOnly,
  streamingUserText,
  streamingAttachments,
  streamingReasoningText,
  reasoningStartedAt,
  reasoningCompletedAt,
  runStartedAt,
  streamingAssistantText,
  streamingTools,
  streamingGuardrail = null,
  cancelledTurn = null,
  timingByMessageId,
  guardrailByMessageId,
  speechLanguage = 'zh-CN',
  onSelectSession,
  onNewSession,
  onDeleteSession,
  onSendMessage,
  onReloadMessage,
  onEditMessage,
  onSubmitFeedback,
  onSteerMessage,
  onCancelRun,
}: UseEnterpriseAgentRuntimeOptions) {
  const displayMessages = useMemo<WorkbenchDisplayMessage[]>(() => {
    const items: WorkbenchDisplayMessage[] = persistedMessages.map((msg) => {
      const role = msg.role === 'user' ? 'user' : 'assistant';
      const persistedGuardrail: AgentGuardrailNoticeInfo | null =
        role === 'assistant' && msg.status === 'content_filter' && msg.statusDetail
          ? {
              ruleName: msg.statusDetail.ruleName ?? 'Guardrail',
              phase: msg.statusDetail.phase ?? 'PostModelCall',
              message: msg.statusDetail.message ?? '',
            }
          : null;
      const guardrailNotice =
        role === 'assistant'
          ? (guardrailByMessageId?.[msg.id]
              ?? persistedGuardrail
              ?? detectLegacyGuardrailNotice(msg.content))
          : null;
      return {
        id: msg.id,
        sessionId: activeSessionId,
        parentMessageId: msg.parentMessageId ?? null,
        role,
        content: msg.content,
        toolCalls: msg.toolCalls,
        attachments: msg.attachments.map((att) => ({
          ...att,
          sessionId: activeSessionId,
        })),
        providerNameSnapshot: msg.providerNameSnapshot,
        modelSnapshot: msg.modelSnapshot,
        inputTokens: msg.inputTokens,
        outputTokens: msg.outputTokens,
        createdAtUtc: msg.createdAtUtc,
        status: normalizePersistedStatus(msg.status, Boolean(guardrailNotice)),
        statusDetail: msg.statusDetail ?? null,
        guardrailNotice,
        timing:
          role === 'assistant'
            ? (timingByMessageId?.[msg.id] ?? buildPersistedTiming(msg))
            : undefined,
        feedback: msg.feedback ?? null,
      };
    });

    const lastPersisted = persistedMessages[persistedMessages.length - 1];
    const hasPersistedCancelled = lastPersisted?.status === 'cancelled';

    if (isStreaming) {
      if (streamingUserText) {
        items.push({
          id: '__streaming-user__',
          sessionId: activeSessionId,
          role: 'user',
          content: streamingUserText,
          toolCalls: [],
          attachments: streamingAttachments,
          inputTokens: null,
          outputTokens: null,
          createdAtUtc: null,
        });
      }

      items.push({
        id: '__streaming-assistant__',
        sessionId: activeSessionId,
        role: 'assistant',
        content: streamingAssistantText,
        reasoning: streamingReasoningText || undefined,
        reasoningStartedAt,
        reasoningCompletedAt,
        runStartedAt,
        toolCalls: streamingTools,
        attachments: [],
        inputTokens: null,
        outputTokens: null,
        createdAtUtc: null,
        isStreamingPlaceholder: true,
        status: streamingGuardrail ? 'content_filter' : undefined,
        guardrailNotice: streamingGuardrail,
      });
    } else if (
      cancelledTurn
      && cancelledTurn.sessionId === activeSessionId
      && !hasPersistedCancelled
    ) {
      if (cancelledTurn.userText) {
        items.push({
          id: `__cancelled-user-${cancelledTurn.cancelledAt}__`,
          sessionId: activeSessionId,
          role: 'user',
          content: cancelledTurn.userText,
          toolCalls: [],
          attachments: cancelledTurn.attachments,
          inputTokens: null,
          outputTokens: null,
          createdAtUtc: null,
        });
      }
      items.push({
        id: `__cancelled-assistant-${cancelledTurn.cancelledAt}__`,
        sessionId: activeSessionId,
        role: 'assistant',
        content: cancelledTurn.partialAssistantText,
        reasoning: cancelledTurn.partialReasoningText || undefined,
        toolCalls: cancelledTurn.toolCalls,
        attachments: [],
        inputTokens: null,
        outputTokens: null,
        createdAtUtc: null,
        status: 'cancelled',
      });
    }

    return items;
  }, [
    activeSessionId,
    cancelledTurn,
    guardrailByMessageId,
    isStreaming,
    persistedMessages,
    reasoningCompletedAt,
    reasoningStartedAt,
    runStartedAt,
    streamingAssistantText,
    streamingAttachments,
    streamingGuardrail,
    streamingReasoningText,
    streamingTools,
    streamingUserText,
    timingByMessageId,
  ]);

  const convertMessage = useCallback(
    (msg: WorkbenchDisplayMessage): ThreadMessageLike => {
      type PartLike = Exclude<ThreadMessageLike['content'], string>[number];
      const parts: PartLike[] = [];
      if (msg.role === 'assistant' && msg.reasoning) {
        parts.push({ type: 'reasoning', text: msg.reasoning });
      }
      if (msg.role === 'assistant' && msg.toolCalls.length > 0) {
        msg.toolCalls.forEach((call, idx) => {
          const isRunning = call.status === 'running';
          parts.push({
            type: 'tool-call',
            toolCallId: call.callId ?? `${msg.id}-tool-${idx}`,
            toolName: call.name,
            argsText: call.argumentsJson ?? call.summary ?? '',
            result: isRunning ? undefined : (call.resultJson ?? call.summary ?? ''),
            isError: call.status === 'failed' || call.status === 'denied',
          });
        });
      }
      if (msg.content) {
        parts.push({ type: 'text', text: msg.content });
      }

      const base: ThreadMessageLike = {
        id: msg.id,
        role: msg.role,
        createdAt: msg.createdAtUtc ? new Date(msg.createdAtUtc) : undefined,
        content: parts,
      };

      if (msg.role === 'assistant') {
        const status: ThreadMessageLike['status'] = msg.isStreamingPlaceholder
          ? { type: 'running' }
          : msg.status === 'cancelled'
            ? { type: 'incomplete', reason: 'cancelled' }
            : msg.status === 'content_filter'
              ? { type: 'incomplete', reason: 'content-filter' }
              : msg.status === 'error'
                ? { type: 'incomplete', reason: 'error' }
                : { type: 'complete', reason: 'stop' };

        const submittedFeedback =
          msg.feedback?.rating === 'positive' || msg.feedback?.rating === 'negative'
            ? {
                type: msg.feedback.rating as 'positive' | 'negative',
                ...(msg.feedback.comment ? { comment: msg.feedback.comment } : {}),
              }
            : undefined;

        return {
          ...base,
          status,
          metadata: {
            ...(msg.isStreamingPlaceholder && activeRunId ? { runId: activeRunId } : {}),
            ...(msg.timing ? { timing: msg.timing } : {}),
            ...(submittedFeedback ? { submittedFeedback } : {}),
          },
        };
      }

      return base;
    },
    [activeRunId],
  );

  // Message queue controller allows typing & queuing follow-ups while streaming
  const [queueBundle] = useState(() => {
    let sendFn: (text: string) => Promise<void> = async () => undefined;
    const controller: MessageQueueController = createMessageQueue({
      run: (message) => {
        const formatted = formatMessageWithQuote(message);
        if (!formatted) return;
        controller.notifyBusy();
        void sendFn(formatted);
      },
    });
    return {
      controller,
      setSendFn: (next: (text: string) => Promise<void>) => {
        sendFn = next;
      },
    };
  });
  const queueController = queueBundle.controller;

  useEffect(() => {
    queueBundle.setSendFn(onSendMessage);
  }, [onSendMessage, queueBundle]);

  const [queueVersion, setQueueVersion] = useState(0);
  useEffect(() => {
    return queueController.subscribe(() => {
      setQueueVersion((v) => v + 1);
    });
  }, [queueController]);

  // Synchronize queue busy/idle edges with live streaming state
  const prevStreamingRef = useRef(isStreaming);
  useEffect(() => {
    if (isStreaming && !prevStreamingRef.current) {
      queueController.notifyBusy();
    } else if (!isStreaming && prevStreamingRef.current) {
      queueController.notifyIdle();
    }
    prevStreamingRef.current = isStreaming;
  }, [isStreaming, queueController]);

  // Clear pending queue when switching to another session
  const prevSessionRef = useRef(activeSessionId);
  useEffect(() => {
    if (prevSessionRef.current !== activeSessionId) {
      prevSessionRef.current = activeSessionId;
      queueController.clear();
    }
  }, [activeSessionId, queueController]);

  const queueAdapter = useMemo(() => {
    void queueVersion;
    const raw = queueController.adapter;
    return {
      ...raw,
      items: raw.items,
      steerItems: raw.steerItems,
      steer: (message: AppendMessage) => {
        const text = formatMessageWithQuote(message);
        if (isStreaming && onSteerMessage && text) {
          void onSteerMessage(text).then((injected) => {
            if (!injected) {
              raw.steer(message);
            }
          });
          return;
        }
        raw.steer(message);
      },
      move: (queueItemId: string, placement: { lane?: 'queue' | 'steer'; insertAfter?: string | null; insertBefore?: string | null }) => {
        if (
          placement.lane === 'steer'
          && placement.insertAfter === undefined
          && placement.insertBefore === undefined
          && isStreaming
          && onSteerMessage
        ) {
          const item = raw.items.find((entry) => entry.id === queueItemId);
          const text = item
            ? item.parts
                .filter((p): p is { type: 'text'; text: string } => p.type === 'text')
                .map((p) => p.text)
                .join('\n')
                .trim()
            : '';
          if (text) {
            void onSteerMessage(text).then((injected) => {
              if (injected) {
                raw.remove(queueItemId);
              } else {
                raw.move(queueItemId, placement);
              }
            });
            return;
          }
        }
        raw.move(queueItemId, placement);
      },
    };
  }, [isStreaming, onSteerMessage, queueController, queueVersion]);

  const speechAdapter = useMemo(() => {
    if (typeof window === 'undefined' || typeof window.speechSynthesis === 'undefined') {
      return undefined;
    }
    return new WebSpeechSynthesisAdapter();
  }, []);

  const dictationAdapter = useMemo(() => {
    if (typeof window === 'undefined' || !WebSpeechDictationAdapter.isSupported()) {
      return undefined;
    }
    return new WebSpeechDictationAdapter({
      language: speechLanguage,
      continuous: false,
      interimResults: true,
    });
  }, [speechLanguage]);

  const threadListAdapter = useMemo<ExternalStoreThreadListAdapter>(
    () => ({
      threadId: activeSessionId ?? undefined,
      isLoading: isLoadingSession,
      threads: sessions.map((s) => ({
        id: s.id,
        status: 'regular' as const,
        title: s.title,
      })),
      onSwitchToThread: (id) => {
        if (!isStreaming) {
          onSelectSession(id);
        }
      },
      onSwitchToNewThread: () => {
        if (!isStreaming) {
          onNewSession();
        }
      },
      onDelete: (id) => {
        if (!isStreaming) {
          onDeleteSession(id);
        }
      },
    }),
    [
      activeSessionId,
      isLoadingSession,
      isStreaming,
      onDeleteSession,
      onNewSession,
      onSelectSession,
      sessions,
    ],
  );

  const feedbackAdapter = useMemo<FeedbackAdapter | undefined>(() => {
    if (!onSubmitFeedback) return undefined;
    return {
      submit: ({ message, type, comment }) => {
        if (!message.id || message.id.startsWith('__')) return;
        void onSubmitFeedback(message.id, type, comment);
      },
    };
  }, [onSubmitFeedback]);

  const threadSuggestions = useMemo<ThreadSuggestion[] | undefined>(() => {
    if (!followUpSuggestions || followUpSuggestions.length === 0) return undefined;
    return followUpSuggestions.map((s) => ({
      title: s.title,
      prompt: s.prompt,
    }));
  }, [followUpSuggestions]);

  const onNew = useCallback(
    async (message: AppendMessage) => {
      const text = formatMessageWithQuote(message);
      if (!text) return;
      queueController.notifyBusy();
      await onSendMessage(text);
    },
    [onSendMessage, queueController],
  );

  const onReload = useCallback(
    async (parentId: string | null) => {
      if (!onReloadMessage || !parentId || parentId.startsWith('__')) return;
      queueController.notifyBusy();
      await onReloadMessage(parentId);
    },
    [onReloadMessage, queueController],
  );

  const onEdit = useCallback(
    async (message: AppendMessage) => {
      if (!onEditMessage || !message.sourceId || message.sourceId.startsWith('__')) return;
      const text = formatMessageWithQuote(message);
      if (!text) return;
      queueController.notifyBusy();
      await onEditMessage(message.sourceId, text);
    },
    [onEditMessage, queueController],
  );

  const onCancel = useCallback(async () => {
    queueController.notifyCancelled();
    onCancelRun();
  }, [onCancelRun, queueController]);

  const runtime = useExternalStoreRuntime<WorkbenchDisplayMessage>({
    messages: displayMessages,
    isLoading: isLoadingSession,
    isRunning: isStreaming,
    activeRunId: activeRunId ?? undefined,
    isDisabled: isReadOnly,
    suggestions: threadSuggestions,
    hasEarlier: hasEarlier && Boolean(onLoadEarlier),
    onLoadEarlier,
    convertMessage,
    onNew,
    ...(onReloadMessage ? { onReload } : {}),
    ...(onEditMessage ? { onEdit } : {}),
    onCancel,
    queue: queueAdapter,
    adapters: {
      threadList: threadListAdapter,
      ...(feedbackAdapter ? { feedback: feedbackAdapter } : {}),
      ...(speechAdapter ? { speech: speechAdapter } : {}),
      ...(dictationAdapter ? { dictation: dictationAdapter } : {}),
    },
  });

  return {
    runtime,
    displayMessages,
  };
}
