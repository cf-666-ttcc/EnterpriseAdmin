import { useCallback, useEffect, useRef, useState } from 'react';
import type { MessageTiming } from '@assistant-ui/react';
import { App as AntdApp } from 'antd';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { ApiError } from '@/api/client';
import { useI18n } from '@/shared/i18n';
import { agentsApi } from '../api';
import { agentsKeys } from '../api/queryKeys';
import type {
  AgentBackgroundRunDto,
  AgentFollowUpSuggestionDto,
  AgentGuardrailBlockedEvent,
  AgentPendingApprovalDto,
  AgentStreamCallbacks,
  AgentTodoItemDto,
  AgentToolCallTraceDto,
} from '../types';
import { isImageAttachment, type PreviewableAttachment } from '../utils/attachments';

export interface AgentConnectionState {
  status: 'idle' | 'reconnecting' | 'resumed';
  attempt: number;
}

export interface AgentGuardrailNoticeInfo {
  ruleName: string;
  phase: string;
  message: string;
}

export interface AgentCancelledTurnSnapshot {
  sessionId: string | null;
  userText: string | null;
  attachments: PreviewableAttachment[];
  partialAssistantText: string;
  partialReasoningText: string;
  toolCalls: AgentToolCallTraceDto[];
  cancelledAt: number;
}

export interface UseAgentSessionStreamOptions {
  activeSessionId: string | null;
  enabled?: boolean;
}

export interface ExecuteStreamTurnOptions {
  optimisticUserText?: string | null;
  files?: File[];
  prepareSession?: (signal: AbortSignal) => Promise<{ sessionId: string }>;
  startRun: (sessionId: string, signal: AbortSignal) => Promise<AgentBackgroundRunDto>;
  onSuccessMessage?: string;
}

function isAbortFailure(err: unknown): boolean {
  if (err instanceof ApiError && err.kind === 'aborted') {
    return true;
  }
  return (err as { name?: string } | null)?.name === 'AbortError';
}

export function buildOptimisticAttachments(files: File[]): PreviewableAttachment[] {
  return files.map((file, idx) => {
    const isImg = isImageAttachment({
      kind: file.type.startsWith('image/') ? 'image' : 'text',
      contentType: file.type || 'application/octet-stream',
      fileName: file.name,
    });
    return {
      fileName: file.name,
      contentType: file.type || (isImg ? 'image/png' : 'text/plain'),
      sizeBytes: file.size,
      kind: isImg ? 'image' : 'text',
      sha256Prefix: `sending-${idx}-${file.size}`,
      localFile: file,
      localPreviewUrl:
        typeof URL !== 'undefined' && typeof URL.createObjectURL === 'function'
          ? URL.createObjectURL(file)
          : undefined,
    };
  });
}

export function useAgentSessionStream({
  activeSessionId,
  enabled = true,
}: UseAgentSessionStreamOptions) {
  const { message } = AntdApp.useApp();
  const { t } = useI18n();
  const qc = useQueryClient();

  const [isStreaming, setIsStreaming] = useState(false);
  const [activeRunId, setActiveRunId] = useState<string | null>(null);
  const [streamingUserText, setStreamingUserText] = useState<string | null>(null);
  const [streamingAttachments, setStreamingAttachments] = useState<PreviewableAttachment[]>([]);
  const [streamingReasoningText, setStreamingReasoningText] = useState('');
  const [reasoningStartedAt, setReasoningStartedAt] = useState<number | null>(null);
  const [reasoningCompletedAt, setReasoningCompletedAt] = useState<number | null>(null);
  const [runStartedAt, setRunStartedAt] = useState<number | null>(null);
  const [firstTokenAt, setFirstTokenAt] = useState<number | null>(null);
  const [streamingAssistantText, setStreamingAssistantText] = useState('');
  const [streamingTools, setStreamingTools] = useState<AgentToolCallTraceDto[]>([]);
  const [streamingApprovals, setStreamingApprovals] = useState<AgentPendingApprovalDto[]>([]);
  const [streamingTodos, setStreamingTodos] = useState<AgentTodoItemDto[] | null>(null);
  const [streamingGuardrail, setStreamingGuardrail] = useState<AgentGuardrailNoticeInfo | null>(null);
  const [connectionState, setConnectionState] = useState<AgentConnectionState>({
    status: 'idle',
    attempt: 0,
  });
  const [cancelledTurn, setCancelledTurn] = useState<AgentCancelledTurnSnapshot | null>(null);
  const [timingByMessageId, setTimingByMessageId] = useState<Record<string, MessageTiming>>({});
  const [guardrailByMessageId, setGuardrailByMessageId] = useState<
    Record<string, AgentGuardrailNoticeInfo>
  >({});
  const [liveSuggestionsState, setLiveSuggestionsState] = useState<{
    sessionId: string | null;
    items: AgentFollowUpSuggestionDto[];
  } | null>(null);

  const streamingAttachmentsRef = useRef<PreviewableAttachment[]>([]);
  const abortControllerRef = useRef<AbortController | null>(null);
  const activeRunIdRef = useRef<string | null>(null);
  const attachedRunIdRef = useRef<string | null>(null);
  const isStreamingRef = useRef(false);
  const runStartedRef = useRef<number | null>(null);
  const firstTokenRef = useRef<number | null>(null);
  const chunkCountRef = useRef(0);
  const toolCountRef = useRef(0);
  const reasoningStartedRef = useRef<number | null>(null);
  const reasoningCompletedRef = useRef<number | null>(null);
  const streamingUserTextRef = useRef<string | null>(null);
  const streamingAssistantTextRef = useRef('');
  const streamingReasoningTextRef = useRef('');
  const streamingToolsRef = useRef<AgentToolCallTraceDto[]>([]);
  const pendingGuardrailRef = useRef<AgentGuardrailNoticeInfo | null>(null);
  const userCancelledRef = useRef(false);
  const isReconnectingRef = useRef(false);
  const resumedTimerRef = useRef<number | null>(null);
  const shownMcpWarningsRef = useRef<Set<string>>(new Set());

  const activeRunQuery = useQuery({
    queryKey: agentsKeys.activeSessionRun(activeSessionId ?? ''),
    queryFn: ({ signal }) => agentsApi.getActiveSessionRun(activeSessionId!, signal),
    enabled: enabled && Boolean(activeSessionId) && !isStreaming,
    staleTime: 0,
  });

  useEffect(
    () => () => {
      abortControllerRef.current?.abort();
      if (resumedTimerRef.current !== null) {
        window.clearTimeout(resumedTimerRef.current);
      }
    },
    [],
  );

  // Reset reconnect state ref on session switch; cancelledTurn is already scoped by sessionId on read
  useEffect(() => {
    isReconnectingRef.current = false;
  }, [activeSessionId]);

  const markConnectionResumedIfNeeded = useCallback(() => {
    if (!isReconnectingRef.current) return;
    isReconnectingRef.current = false;
    setConnectionState({ status: 'resumed', attempt: 0 });
    if (resumedTimerRef.current !== null) {
      window.clearTimeout(resumedTimerRef.current);
    }
    resumedTimerRef.current = window.setTimeout(() => {
      setConnectionState({ status: 'idle', attempt: 0 });
      resumedTimerRef.current = null;
    }, 2600);
  }, []);

  const resetStreamState = useCallback(() => {
    if (typeof URL !== 'undefined' && typeof URL.revokeObjectURL === 'function') {
      for (const att of streamingAttachmentsRef.current) {
        if (att.localPreviewUrl) {
          URL.revokeObjectURL(att.localPreviewUrl);
        }
      }
    }
    streamingAttachmentsRef.current = [];
    isStreamingRef.current = false;
    setIsStreaming(false);
    setActiveRunId(null);
    setStreamingUserText(null);
    setStreamingAttachments([]);
    setStreamingReasoningText('');
    setReasoningStartedAt(null);
    setReasoningCompletedAt(null);
    setRunStartedAt(null);
    setFirstTokenAt(null);
    setStreamingAssistantText('');
    setStreamingTools([]);
    setStreamingApprovals([]);
    setStreamingTodos(null);
    setStreamingGuardrail(null);
    abortControllerRef.current = null;
    activeRunIdRef.current = null;
    runStartedRef.current = null;
    firstTokenRef.current = null;
    chunkCountRef.current = 0;
    toolCountRef.current = 0;
    reasoningStartedRef.current = null;
    reasoningCompletedRef.current = null;
    streamingUserTextRef.current = null;
    streamingAssistantTextRef.current = '';
    streamingReasoningTextRef.current = '';
    streamingToolsRef.current = [];
    pendingGuardrailRef.current = null;
    userCancelledRef.current = false;
    if (isReconnectingRef.current) {
      isReconnectingRef.current = false;
      setConnectionState({ status: 'idle', attempt: 0 });
    }
  }, []);

  const clearTransientOverlays = useCallback(() => {
    setStreamingApprovals([]);
    setStreamingTodos(null);
    setCancelledTurn(null);
    setLiveSuggestionsState(null);
    setConnectionState({ status: 'idle', attempt: 0 });
  }, []);

  const buildStreamCallbacks = useCallback(
    (): AgentStreamCallbacks => ({
      onRunStarted: () => {
        markConnectionResumedIfNeeded();
      },
      onReasoningDelta: ({ delta }) => {
        markConnectionResumedIfNeeded();
        chunkCountRef.current += 1;
        if (reasoningStartedRef.current === null) {
          const now = Date.now();
          reasoningStartedRef.current = now;
          setReasoningStartedAt(now);
        }
        streamingReasoningTextRef.current += delta;
        setStreamingReasoningText((prev) => prev + delta);
      },
      onTextDelta: ({ delta }) => {
        markConnectionResumedIfNeeded();
        chunkCountRef.current += 1;
        if (firstTokenRef.current === null) {
          const now = Date.now();
          firstTokenRef.current = now;
          setFirstTokenAt(now);
        }
        if (reasoningStartedRef.current !== null && reasoningCompletedRef.current === null) {
          const now = Date.now();
          reasoningCompletedRef.current = now;
          setReasoningCompletedAt(now);
        }
        streamingAssistantTextRef.current += delta;
        setStreamingAssistantText((prev) => prev + delta);
      },
      onToolStarted: ({ callId, name, argumentsPreview, argumentsJson }) => {
        markConnectionResumedIfNeeded();
        toolCountRef.current += 1;
        if (reasoningStartedRef.current !== null && reasoningCompletedRef.current === null) {
          const now = Date.now();
          reasoningCompletedRef.current = now;
          setReasoningCompletedAt(now);
        }
        setStreamingTools((prev) => {
          const next: AgentToolCallTraceDto[] = [
            ...prev,
            {
              callId,
              name,
              status: 'running',
              durationMs: null,
              summary: argumentsPreview,
              argumentsJson: argumentsJson ?? null,
              resultJson: null,
            },
          ];
          streamingToolsRef.current = next;
          return next;
        });
      },
      onToolCompleted: ({ callId, name, status, durationMs, summary, resultJson }) => {
        markConnectionResumedIfNeeded();
        setStreamingTools((prev) => {
          const idx = prev.findIndex((item) => item.callId === callId);
          const next =
            idx < 0
              ? [
                  ...prev,
                  {
                    callId,
                    name,
                    status,
                    durationMs,
                    summary,
                    resultJson: resultJson ?? null,
                  },
                ]
              : prev.map((item, i) =>
                  i === idx
                    ? {
                        ...item,
                        status,
                        durationMs,
                        summary,
                        resultJson: resultJson ?? item.resultJson ?? null,
                      }
                    : item,
                );
          streamingToolsRef.current = next;
          return next;
        });
      },
      onTodosUpdated: ({ todos }) => {
        markConnectionResumedIfNeeded();
        setStreamingTodos(todos);
      },
      onMcpWarning: ({ message: warningMsg }) => {
        if (!shownMcpWarningsRef.current.has(warningMsg)) {
          shownMcpWarningsRef.current.add(warningMsg);
          message.warning(warningMsg);
        }
      },
      onGuardrailBlocked: (evt: AgentGuardrailBlockedEvent) => {
        markConnectionResumedIfNeeded();
        const notice: AgentGuardrailNoticeInfo = {
          ruleName: evt.ruleName,
          phase: evt.phase,
          message: evt.message || evt.ruleName,
        };
        pendingGuardrailRef.current = notice;
        setStreamingGuardrail(notice);
        if (evt.phase === 'PostModelCall') {
          streamingAssistantTextRef.current = '';
          setStreamingAssistantText('');
        }
      },
      onApprovalRequired: (approval) => {
        markConnectionResumedIfNeeded();
        setStreamingApprovals((prev) => [...prev, approval]);
      },
      onRunCompleted: (evt) => {
        markConnectionResumedIfNeeded();
        const now = Date.now();
        if (reasoningStartedRef.current !== null && reasoningCompletedRef.current === null) {
          reasoningCompletedRef.current = now;
          setReasoningCompletedAt(now);
        }
        if (evt.todos) {
          setStreamingTodos(evt.todos);
        }
        if (evt.messageId) {
          const started = runStartedRef.current ?? now;
          const totalStreamTime = evt.timing?.totalDurationMs ?? Math.max(1, now - started);
          const firstTokenTime =
            evt.timing?.ttftMs
            ?? (firstTokenRef.current !== null ? Math.max(0, firstTokenRef.current - started) : undefined);
          const tokenCount = evt.outputTokens ?? undefined;
          const generationWindowMs =
            firstTokenRef.current !== null ? Math.max(1, now - firstTokenRef.current) : totalStreamTime;
          const tokensPerSecond =
            evt.timing?.tokensPerSecond
            ?? (tokenCount && tokenCount > 0
              ? Number(((tokenCount / generationWindowMs) * 1000).toFixed(1))
              : undefined);

          const timing: MessageTiming = {
            streamStartTime: started,
            firstTokenTime: firstTokenTime ?? undefined,
            totalStreamTime,
            tokenCount,
            tokensPerSecond: tokensPerSecond ?? undefined,
            totalChunks: Math.max(1, chunkCountRef.current),
            toolCallCount: toolCountRef.current,
          };
          const msgId = evt.messageId;
          setTimingByMessageId((prev) => ({ ...prev, [msgId]: timing }));

          if (pendingGuardrailRef.current) {
            const notice = pendingGuardrailRef.current;
            setGuardrailByMessageId((prev) => ({ ...prev, [msgId]: notice }));
          }
        }
      },
      onSuggestionsUpdated: (evt) => {
        markConnectionResumedIfNeeded();
        setLiveSuggestionsState({
          sessionId: evt.sessionId || activeSessionId,
          items: evt.suggestions ?? [],
        });
      },
      onMessageInjected: () => {
        markConnectionResumedIfNeeded();
        message.info(t('agents.steerInjectedToast'));
      },
      onError: ({ message: errMsg }) => {
        markConnectionResumedIfNeeded();
        message.error(errMsg || t('agents.streamErrorTitle'));
      },
      onReconnecting: (attempt) => {
        isReconnectingRef.current = true;
        if (resumedTimerRef.current !== null) {
          window.clearTimeout(resumedTimerRef.current);
          resumedTimerRef.current = null;
        }
        setConnectionState({ status: 'reconnecting', attempt });
      },
    }),
    [activeSessionId, markConnectionResumedIfNeeded, message, t],
  );

  const hydrateSessionQueries = useCallback(
    async (sessionId: string) => {
      await Promise.all([
        qc.invalidateQueries({ queryKey: agentsKeys.sessions }),
        qc.refetchQueries({ queryKey: agentsKeys.sessionDetail(sessionId) }),
        qc.invalidateQueries({ queryKey: agentsKeys.activeSessionRun(sessionId) }),
      ]);
    },
    [qc],
  );

  // Automatically re-attach to an in-flight background run after page refresh, session switch, or drawer reopen
  useEffect(() => {
    const activeRun = activeRunQuery.data;
    if (!enabled || !activeSessionId || !activeRun || isStreamingRef.current) {
      return;
    }
    if (activeRun.status !== 'Queued' && activeRun.status !== 'Running') {
      return;
    }
    if (attachedRunIdRef.current === activeRun.id) {
      return;
    }

    attachedRunIdRef.current = activeRun.id;
    let cancelled = false;
    const controller = new AbortController();

    void Promise.resolve().then(async () => {
      if (cancelled) return;
      abortControllerRef.current = controller;
      activeRunIdRef.current = activeRun.id;
      isStreamingRef.current = true;
      userCancelledRef.current = false;
      reasoningStartedRef.current = null;
      reasoningCompletedRef.current = null;
      firstTokenRef.current = null;
      chunkCountRef.current = 0;
      toolCountRef.current = 0;
      pendingGuardrailRef.current = null;
      streamingUserTextRef.current = null;
      streamingAssistantTextRef.current = '';
      streamingReasoningTextRef.current = '';
      streamingToolsRef.current = [];
      const startedMs = new Date(activeRun.startedAtUtc ?? activeRun.createdAtUtc).getTime();
      runStartedRef.current = startedMs;
      setIsStreaming(true);
      setActiveRunId(activeRun.id);
      setRunStartedAt(startedMs);
      setFirstTokenAt(null);
      setStreamingUserText(null);
      setStreamingReasoningText('');
      setReasoningStartedAt(null);
      setReasoningCompletedAt(null);
      setStreamingAssistantText('');
      setStreamingTools([]);
      setStreamingApprovals([]);
      setStreamingGuardrail(null);

      try {
        await agentsApi.streamRunEvents(activeRun.id, buildStreamCallbacks(), {
          afterSeq: 0,
          signal: controller.signal,
        });
      } catch (err) {
        if (!cancelled && !isAbortFailure(err)) {
          message.error(err instanceof ApiError ? err.localizedMessage : t('agents.streamErrorTitle'));
        }
      } finally {
        attachedRunIdRef.current = null;
        if (!cancelled) {
          await hydrateSessionQueries(activeSessionId);
          resetStreamState();
        }
      }
    });

    return () => {
      cancelled = true;
      controller.abort();
      if (attachedRunIdRef.current === activeRun.id) {
        attachedRunIdRef.current = null;
      }
    };
  }, [
    activeRunQuery.data,
    activeSessionId,
    buildStreamCallbacks,
    enabled,
    hydrateSessionQueries,
    message,
    resetStreamState,
    t,
  ]);

  const executeStreamTurn = useCallback(
    async ({
      optimisticUserText = null,
      files = [],
      prepareSession,
      startRun,
      onSuccessMessage,
    }: ExecuteStreamTurnOptions): Promise<boolean> => {
      if (isStreamingRef.current) return false;

      shownMcpWarningsRef.current.clear();
      const controller = new AbortController();
      abortControllerRef.current = controller;
      userCancelledRef.current = false;
      reasoningStartedRef.current = null;
      reasoningCompletedRef.current = null;
      firstTokenRef.current = null;
      chunkCountRef.current = 0;
      toolCountRef.current = 0;
      pendingGuardrailRef.current = null;

      const now = Date.now();
      runStartedRef.current = now;
      const optimisticAttachments = files.length > 0 ? buildOptimisticAttachments(files) : [];
      streamingAttachmentsRef.current = optimisticAttachments;
      streamingUserTextRef.current = optimisticUserText;
      streamingAssistantTextRef.current = '';
      streamingReasoningTextRef.current = '';
      streamingToolsRef.current = [];
      isStreamingRef.current = true;
      setCancelledTurn(null);
      setLiveSuggestionsState(null);
      setIsStreaming(true);
      setActiveRunId(null);
      setRunStartedAt(now);
      setFirstTokenAt(null);
      setStreamingUserText(optimisticUserText);
      setStreamingAttachments(optimisticAttachments);
      setStreamingReasoningText('');
      setReasoningStartedAt(null);
      setReasoningCompletedAt(null);
      setStreamingAssistantText('');
      setStreamingTools([]);
      setStreamingApprovals([]);
      setStreamingGuardrail(null);
      if (optimisticUserText !== null) {
        setStreamingTodos(null);
      }

      let resolvedSessionId = activeSessionId;
      if (prepareSession) {
        try {
          const prepared = await prepareSession(controller.signal);
          resolvedSessionId = prepared.sessionId;
        } catch (err) {
          resetStreamState();
          if (!isAbortFailure(err)) {
            message.error(err instanceof ApiError ? err.localizedMessage : t('agents.loadError'));
          }
          return false;
        }
      }

      if (!resolvedSessionId) {
        resetStreamState();
        return false;
      }

      try {
        const startedRun = await startRun(resolvedSessionId, controller.signal);
        activeRunIdRef.current = startedRun.id;
        attachedRunIdRef.current = startedRun.id;
        setActiveRunId(startedRun.id);
        await agentsApi.streamRunEvents(startedRun.id, buildStreamCallbacks(), {
          afterSeq: 0,
          signal: controller.signal,
        });
        if (onSuccessMessage) {
          message.success(onSuccessMessage);
        }
        return true;
      } catch (err) {
        if (userCancelledRef.current) {
          setCancelledTurn({
            sessionId: resolvedSessionId,
            userText: streamingUserTextRef.current,
            attachments: streamingAttachmentsRef.current.map((att) => ({
              ...att,
              localPreviewUrl: undefined,
            })),
            partialAssistantText: streamingAssistantTextRef.current,
            partialReasoningText: streamingReasoningTextRef.current,
            toolCalls: streamingToolsRef.current.filter((call) => call.status !== 'running'),
            cancelledAt: Date.now(),
          });
        } else if (!isAbortFailure(err)) {
          message.error(err instanceof ApiError ? err.localizedMessage : t('agents.streamErrorTitle'));
        }
        return false;
      } finally {
        attachedRunIdRef.current = null;
        await hydrateSessionQueries(resolvedSessionId);
        resetStreamState();
      }
    },
    [activeSessionId, buildStreamCallbacks, hydrateSessionQueries, message, resetStreamState, t],
  );

  const cancelRun = useCallback(() => {
    userCancelledRef.current = true;
    const runId = activeRunIdRef.current;
    if (runId) {
      void agentsApi.cancelRun(runId).catch(() => undefined);
    }
    abortControllerRef.current?.abort();
  }, []);

  const detachStream = useCallback(() => {
    abortControllerRef.current?.abort();
  }, []);

  const injectActiveRunMessage = useCallback(async (text: string): Promise<boolean> => {
    const runId = activeRunIdRef.current;
    const trimmed = text.trim();
    if (!runId || !trimmed) return false;
    try {
      const res = await agentsApi.injectRunMessage(runId, trimmed);
      return Boolean(res.injected);
    } catch {
      return false;
    }
  }, []);

  return {
    isStreaming,
    activeRunId,
    streamingUserText,
    streamingAttachments,
    streamingReasoningText,
    reasoningStartedAt,
    reasoningCompletedAt,
    runStartedAt,
    firstTokenAt,
    streamingAssistantText,
    streamingTools,
    streamingApprovals,
    streamingTodos,
    streamingGuardrail,
    connectionState: isStreaming || connectionState.status === 'resumed'
      ? connectionState
      : { status: 'idle' as const, attempt: 0 },
    cancelledTurn: cancelledTurn && cancelledTurn.sessionId === activeSessionId ? cancelledTurn : null,
    liveSuggestions:
      liveSuggestionsState && liveSuggestionsState.sessionId === activeSessionId
        ? liveSuggestionsState.items
        : null,
    timingByMessageId,
    guardrailByMessageId,
    executeStreamTurn,
    cancelRun,
    detachStream,
    injectActiveRunMessage,
    clearTransientOverlays,
  };
}
