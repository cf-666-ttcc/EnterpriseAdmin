import {
  ensureCsrfToken,
  getCsrfHeaderName,
  handleApiErrorResponse,
  handleApiNetworkError,
  isMutatingMethod,
  type ApiErrorHandlingOptions,
} from '@/api/client';
import type {
  AgentAlertDiagnosisDto,
  AgentApprovalRequiredEvent,
  AgentBackgroundRunDto,
  AgentCatalogResponseDto,
  AgentDefinitionDetailDto,
  AgentDefinitionExportDto,
  AgentDefinitionRevisionDto,
  AgentDefinitionSummaryDto,
  AgentGuardrailBlockedEvent,
  AgentGuardrailLogDto,
  AgentGuardrailRuleDto,
  AgentKnowledgeChunkDto,
  AgentKnowledgeCollectionDto,
  AgentKnowledgeDocumentDto,
  AgentKnowledgeSearchHitDto,
  AgentKnowledgeSearchInput,
  AgentMcpServerDto,
  AgentMcpWarningEvent,
  AgentMemoryDto,
  AgentMessageFeedbackDto,
  AgentMessageInjectedEvent,
  AgentOpsDigestDetailDto,
  AgentOpsDigestSummaryDto,
  AgentPageContextDto,
  AgentProviderDto,
  AgentReasoningDeltaEvent,
  AgentRunCompletedEvent,
  AgentRunStartedEvent,
  AgentSessionDetailDto,
  AgentSessionMessagesPageDto,
  AgentSessionSummaryDto,
  AgentSkillDto,
  AgentStreamCallbacks,
  AgentStreamErrorEvent,
  AgentSuggestionsUpdatedEvent,
  AgentTextDeltaEvent,
  AgentTodosUpdatedEvent,
  AgentToolCompletedEvent,
  AgentToolingCatalogResponseDto,
  AgentToolStartedEvent,
  AgentUsageSummaryDto,
  AgentVectorStoreStatusDto,
  AgentWorkflowApprovalResolvedEvent,
  AgentWorkflowCheckpointSavedEvent,
  AgentWorkflowCompletedEvent,
  AgentWorkflowDetailDto,
  AgentWorkflowLedgerUpdatedEvent,
  AgentWorkflowPendingApprovalDto,
  AgentWorkflowRunDetailDto,
  AgentWorkflowRunSummaryDto,
  AgentWorkflowStageCompletedEvent,
  AgentWorkflowStageStartedEvent,
  AgentWorkflowStartedEvent,
  AgentWorkflowSummaryDto,
  CloneAgentDefinitionInput,
  CloneAgentWorkflowInput,
  CreateAgentDefinitionInput,
  CreateAgentGuardrailRuleInput,
  CreateAgentKnowledgeCollectionInput,
  CreateAgentMcpServerInput,
  CreateAgentMemoryInput,
  CreateAgentProviderInput,
  CreateAgentSessionInput,
  CreateAgentSkillInput,
  CreateAgentWorkflowInput,
  DiscoverAgentProviderModelsInput,
  DiscoverAgentProviderModelsResponseDto,
  EditAgentMessageInput,
  EvaluateAgentGuardrailInput,
  EvaluateAgentGuardrailResponseDto,
  ImportAgentDefinitionInput,
  ImportAgentDefinitionResponseDto,
  IngestAgentKnowledgeDocumentInput,
  InjectRunMessageResponseDto,
  ReloadAgentMessageInput,
  RenameAgentSessionInput,
  ResetAgentDefinitionInput,
  ResumeWorkflowCheckpointInput,
  RollbackAgentDefinitionInput,
  SendAgentMessageInput,
  SetDefaultAgentProviderInput,
  StartAgentWorkflowRunInput,
  SubmitAgentApprovalInput,
  SubmitAgentMessageFeedbackInput,
  SubmitWorkflowApprovalInput,
  SwitchAgentSessionModeInput,
  SwitchAgentSessionModelInput,
  SyncKnowledgeDiagnosesResponseDto,
  TestAgentMcpServerResponseDto,
  TestAgentProviderInput,
  TestAgentProviderResponseDto,
  TriggerAlertDiagnosisResponseDto,
  TriggerOpsDigestResponseDto,
  UpdateAgentDefinitionInput,
  UpdateAgentGuardrailRuleInput,
  UpdateAgentKnowledgeCollectionInput,
  UpdateAgentMcpServerInput,
  UpdateAgentMemoryInput,
  UpdateAgentProviderInput,
  UpdateAgentSkillInput,
  UpdateAgentWorkflowInput,
} from '../types';

async function agentsRequest<T>(
  url: string,
  options: {
    method?: 'GET' | 'POST' | 'PUT' | 'PATCH' | 'DELETE';
    body?: unknown;
    signal?: AbortSignal;
    errorOptions?: ApiErrorHandlingOptions;
  } = {},
): Promise<T> {
  const method = options.method ?? 'GET';
  const errorOptions = options.errorOptions ?? {};
  const headers: Record<string, string> = {
    Accept: 'application/json',
  };

  if (options.body !== undefined) {
    headers['Content-Type'] = 'application/json';
  }

  let response: Response;
  try {
    if (isMutatingMethod(method)) {
      const token = await ensureCsrfToken(false, options.signal);
      headers[getCsrfHeaderName()] = token;
    }

    response = await fetch(url, {
      method,
      credentials: 'include',
      headers,
      body: options.body !== undefined ? JSON.stringify(options.body) : undefined,
      signal: options.signal,
    });
  } catch (err) {
    handleApiNetworkError(err, errorOptions);
  }

  if (!response.ok) {
    await handleApiErrorResponse(response, method, errorOptions);
  }

  if (response.status === 204) {
    return undefined as T;
  }

  return (await response.json()) as T;
}

export interface ParsedSseFrame {
  id?: string;
  event: string;
  data: string;
}

/**
 * Splits a normalized SSE text buffer into complete frames and the trailing remainder.
 */
export function extractSseFrames(buffer: string): { frames: ParsedSseFrame[]; remainder: string } {
  const normalized = buffer.replace(/\r\n/g, '\n');
  const parts = normalized.split('\n\n');
  const remainder = parts.pop() ?? '';
  const frames: ParsedSseFrame[] = [];

  for (const part of parts) {
    if (!part.trim()) continue;
    let frameId: string | undefined;
    let eventName = 'message';
    const dataLines: string[] = [];

    for (const rawLine of part.split('\n')) {
      if (rawLine.startsWith(':')) continue;
      if (rawLine.startsWith('id:')) {
        frameId = rawLine.slice('id:'.length).trim();
      } else if (rawLine.startsWith('event:')) {
        eventName = rawLine.slice('event:'.length).trim();
      } else if (rawLine.startsWith('data:')) {
        dataLines.push(rawLine.slice('data:'.length).trimStart());
      }
    }

    if (dataLines.length > 0) {
      frames.push(frameId !== undefined
        ? { id: frameId, event: eventName, data: dataLines.join('\n') }
        : { event: eventName, data: dataLines.join('\n') });
    }
  }

  return { frames, remainder };
}

function isTerminalSseEvent(eventName: string): boolean {
  return (
    eventName === 'run_completed'
    || eventName === 'workflow_completed'
    || eventName === 'run_cancelled'
    || eventName === 'error'
  );
}

function isTerminalRunStatus(status: string): boolean {
  return (
    status === 'Completed'
    || status === 'Failed'
    || status === 'Cancelled'
    || status === 'WaitingApproval'
  );
}

function dispatchSseFrame(frame: ParsedSseFrame, callbacks: AgentStreamCallbacks): void {
  const parsed = JSON.parse(frame.data) as unknown;
  switch (frame.event) {
    case 'run_started':
      callbacks.onRunStarted?.(parsed as AgentRunStartedEvent);
      break;
    case 'reasoning_delta':
      callbacks.onReasoningDelta?.(parsed as AgentReasoningDeltaEvent);
      break;
    case 'text_delta':
      callbacks.onTextDelta?.(parsed as AgentTextDeltaEvent);
      break;
    case 'tool_started':
      callbacks.onToolStarted?.(parsed as AgentToolStartedEvent);
      break;
    case 'tool_completed':
      callbacks.onToolCompleted?.(parsed as AgentToolCompletedEvent);
      break;
    case 'todos_updated':
      callbacks.onTodosUpdated?.(parsed as AgentTodosUpdatedEvent);
      break;
    case 'mcp_warning':
      callbacks.onMcpWarning?.(parsed as AgentMcpWarningEvent);
      break;
    case 'guardrail_blocked':
      callbacks.onGuardrailBlocked?.(parsed as AgentGuardrailBlockedEvent);
      break;
    case 'approval_required': {
      const payload = parsed as Record<string, unknown>;
      if (typeof payload.portId === 'string' || typeof payload.targetNodeId === 'string') {
        callbacks.onWorkflowApprovalRequired?.(parsed as AgentWorkflowPendingApprovalDto);
      } else {
        callbacks.onApprovalRequired?.(parsed as AgentApprovalRequiredEvent);
      }
      break;
    }
    case 'run_completed':
      callbacks.onRunCompleted?.(parsed as AgentRunCompletedEvent);
      break;
    case 'run_cancelled':
      callbacks.onRunCancelled?.(parsed as { runId?: string; message?: string; messageId?: string | null });
      break;
    case 'suggestions_updated':
      callbacks.onSuggestionsUpdated?.(parsed as AgentSuggestionsUpdatedEvent);
      break;
    case 'message_injected':
      callbacks.onMessageInjected?.(parsed as AgentMessageInjectedEvent);
      break;
    case 'workflow_started':
      callbacks.onWorkflowStarted?.(parsed as AgentWorkflowStartedEvent);
      break;
    case 'workflow_stage_started':
      callbacks.onWorkflowStageStarted?.(parsed as AgentWorkflowStageStartedEvent);
      break;
    case 'workflow_stage_completed':
      callbacks.onWorkflowStageCompleted?.(parsed as AgentWorkflowStageCompletedEvent);
      break;
    case 'workflow_ledger_updated':
      callbacks.onWorkflowLedgerUpdated?.(parsed as AgentWorkflowLedgerUpdatedEvent);
      break;
    case 'checkpoint_saved':
      callbacks.onCheckpointSaved?.(parsed as AgentWorkflowCheckpointSavedEvent);
      break;
    case 'approval_resolved':
      callbacks.onWorkflowApprovalResolved?.(parsed as AgentWorkflowApprovalResolvedEvent);
      break;
    case 'workflow_warning':
      callbacks.onWorkflowWarning?.(parsed as { workflowRunId?: string; message: string });
      break;
    case 'workflow_completed':
      callbacks.onWorkflowCompleted?.(parsed as AgentWorkflowCompletedEvent);
      break;
    case 'error':
      callbacks.onError?.(parsed as AgentStreamErrorEvent);
      break;
    default:
      break;
  }
}

export interface StreamRunEventsOptions {
  afterSeq?: number;
  signal?: AbortSignal;
  maxReconnects?: number;
  onSeq?: (seq: number) => void;
}

function delayWithAbort(ms: number, signal?: AbortSignal): Promise<void> {
  return new Promise((resolve, reject) => {
    if (signal?.aborted) {
      reject(new DOMException('Aborted', 'AbortError'));
      return;
    }
    const timer = setTimeout(() => {
      signal?.removeEventListener('abort', onAbort);
      resolve();
    }, ms);
    const onAbort = () => {
      clearTimeout(timer);
      reject(new DOMException('Aborted', 'AbortError'));
    };
    signal?.addEventListener('abort', onAbort, { once: true });
  });
}

async function consumeResumableRunStream(
  runId: string,
  callbacks: AgentStreamCallbacks,
  options: StreamRunEventsOptions = {},
): Promise<number> {
  const maxReconnects = options.maxReconnects ?? 5;
  let lastSeq = options.afterSeq ?? 0;
  let reconnectAttempts = 0;

  while (true) {
    if (options.signal?.aborted) {
      return lastSeq;
    }

    const url = `/api/v1/agents/runs/${encodeURIComponent(runId)}/events?afterSeq=${encodeURIComponent(String(lastSeq))}`;
    let sawTerminal = false;
    let sawWorkflowApprovalPause = false;

    try {
      const response = await fetch(url, {
        method: 'GET',
        credentials: 'include',
        headers: {
          Accept: 'text/event-stream',
          ...(lastSeq > 0 ? { 'Last-Event-ID': String(lastSeq) } : {}),
        },
        signal: options.signal,
      });

      if (!response.ok) {
        await handleApiErrorResponse(response, 'GET', { suppressGlobalError: true });
      }

      if (response.body) {
        const reader = response.body.getReader();
        const decoder = new TextDecoder('utf-8');
        let buffer = '';

        const processFrames = (frames: ParsedSseFrame[]) => {
          for (const frame of frames) {
            if (frame.id) {
              const parsedSeq = Number.parseInt(frame.id, 10);
              if (!Number.isNaN(parsedSeq)) {
                if (parsedSeq <= lastSeq) {
                  continue;
                }
                lastSeq = parsedSeq;
                options.onSeq?.(parsedSeq);
              }
            }
            if (isTerminalSseEvent(frame.event)) {
              sawTerminal = true;
            }
            if (frame.event === 'approval_required') {
              try {
                const payload = JSON.parse(frame.data) as Record<string, unknown>;
                if (typeof payload.portId === 'string' || typeof payload.targetNodeId === 'string') {
                  sawWorkflowApprovalPause = true;
                }
              } catch {
                // Ignore malformed preview parse; dispatchSseFrame handles JSON.parse
              }
            }
            dispatchSseFrame(frame, callbacks);
          }
        };

        try {
          while (true) {
            const { value, done } = await reader.read();
            if (done) break;
            buffer += decoder.decode(value, { stream: true });
            const { frames, remainder } = extractSseFrames(buffer);
            buffer = remainder;
            processFrames(frames);
          }

          buffer += decoder.decode();
          if (buffer.trim()) {
            const { frames } = extractSseFrames(`${buffer}\n\n`);
            processFrames(frames);
          }
        } finally {
          reader.releaseLock();
        }
      }

      if (sawTerminal || sawWorkflowApprovalPause || options.signal?.aborted) {
        return lastSeq;
      }

      // Stream reached clean EOF without explicit terminal event — verify run status once.
      const runState = await agentsRequest<AgentBackgroundRunDto>(
        `/api/v1/agents/runs/${encodeURIComponent(runId)}`,
        { signal: options.signal, errorOptions: { suppressGlobalError: true } },
      );
      if (isTerminalRunStatus(runState.status)) {
        return lastSeq;
      }
    } catch (err) {
      if (
        options.signal?.aborted
        || (err instanceof DOMException && err.name === 'AbortError')
        || (err && typeof err === 'object' && 'kind' in err && (err as { kind?: string }).kind === 'aborted')
      ) {
        return lastSeq;
      }

      if (reconnectAttempts >= maxReconnects) {
        throw err;
      }
    }

    reconnectAttempts += 1;
    if (reconnectAttempts > maxReconnects) {
      return lastSeq;
    }

    callbacks.onReconnecting?.(reconnectAttempts);
    const backoffMs = Math.min(500 * 2 ** (reconnectAttempts - 1), 5000);
    await delayWithAbort(backoffMs, options.signal);
  }
}

async function consumeSseStream(
  url: string,
  body: unknown,
  callbacks: AgentStreamCallbacks,
  signal?: AbortSignal,
): Promise<void> {
  const isFormData = body instanceof FormData;
  const headers: Record<string, string> = {
    Accept: 'text/event-stream',
  };
  if (!isFormData) {
    headers['Content-Type'] = 'application/json';
  }

  let response: Response;
  try {
    const token = await ensureCsrfToken(false, signal);
    headers[getCsrfHeaderName()] = token;

    response = await fetch(url, {
      method: 'POST',
      credentials: 'include',
      headers,
      body: isFormData ? body : JSON.stringify(body),
      signal,
    });
  } catch (err) {
    handleApiNetworkError(err, { suppressGlobalError: true });
  }

  if (!response.ok) {
    await handleApiErrorResponse(response, 'POST', { suppressGlobalError: true });
  }

  if (!response.body) {
    return;
  }

  const reader = response.body.getReader();
  const decoder = new TextDecoder('utf-8');
  let buffer = '';

  try {
    while (true) {
      const { value, done } = await reader.read();
      if (done) break;
      buffer += decoder.decode(value, { stream: true });
      const { frames, remainder } = extractSseFrames(buffer);
      buffer = remainder;
      for (const frame of frames) {
        dispatchSseFrame(frame, callbacks);
      }
    }

    buffer += decoder.decode();
    if (buffer.trim()) {
      const { frames } = extractSseFrames(`${buffer}\n\n`);
      for (const frame of frames) {
        dispatchSseFrame(frame, callbacks);
      }
    }
  } finally {
    reader.releaseLock();
  }
}

export const agentsApi = {
  getCatalog: (signal?: AbortSignal) =>
    agentsRequest<AgentCatalogResponseDto>('/api/v1/agents/catalog', {
      signal,
      errorOptions: { suppressGlobalError: true },
    }),

  listProviders: (signal?: AbortSignal) =>
    agentsRequest<AgentProviderDto[]>('/api/v1/agents/providers', {
      signal,
      errorOptions: { suppressGlobalError: true },
    }),

  createProvider: (input: CreateAgentProviderInput) =>
    agentsRequest<AgentProviderDto>('/api/v1/agents/providers', {
      method: 'POST',
      body: input,
      errorOptions: { suppressGlobalError: true },
    }),

  updateProvider: (id: string, input: UpdateAgentProviderInput) =>
    agentsRequest<AgentProviderDto>(`/api/v1/agents/providers/${encodeURIComponent(id)}`, {
      method: 'PATCH',
      body: input,
      errorOptions: { suppressGlobalError: true },
    }),

  setDefaultProvider: (id: string, input: SetDefaultAgentProviderInput) =>
    agentsRequest<AgentProviderDto>(`/api/v1/agents/providers/${encodeURIComponent(id)}/default`, {
      method: 'POST',
      body: input,
      errorOptions: { suppressGlobalError: true },
    }),

  deleteProvider: (id: string) =>
    agentsRequest<void>(`/api/v1/agents/providers/${encodeURIComponent(id)}`, {
      method: 'DELETE',
      errorOptions: { suppressGlobalError: true },
    }),

  testProvider: (id: string, input: TestAgentProviderInput = {}) =>
    agentsRequest<TestAgentProviderResponseDto>(
      `/api/v1/agents/providers/${encodeURIComponent(id)}/test`,
      {
        method: 'POST',
        body: input,
        errorOptions: { suppressGlobalError: true },
      },
    ),

  discoverProviderModels: (input: DiscoverAgentProviderModelsInput) =>
    agentsRequest<DiscoverAgentProviderModelsResponseDto>(
      '/api/v1/agents/providers/models/discover',
      {
        method: 'POST',
        body: input,
        errorOptions: { suppressGlobalError: true },
      },
    ),

  listSessions: (signal?: AbortSignal) =>
    agentsRequest<AgentSessionSummaryDto[]>('/api/v1/agents/sessions', {
      signal,
      errorOptions: { suppressGlobalError: true },
    }),

  createSession: (input: CreateAgentSessionInput = {}) =>
    agentsRequest<AgentSessionDetailDto>('/api/v1/agents/sessions', {
      method: 'POST',
      body: input,
      errorOptions: { suppressGlobalError: true },
    }),

  getSession: (id: string, signal?: AbortSignal) =>
    agentsRequest<AgentSessionDetailDto>(`/api/v1/agents/sessions/${encodeURIComponent(id)}`, {
      signal,
      errorOptions: { suppressGlobalError: true },
    }),

  getSessionMessages: (
    id: string,
    options: { beforeMessageId?: string | null; limit?: number; signal?: AbortSignal } = {},
  ) => {
    const params = new URLSearchParams();
    if (options.beforeMessageId) {
      params.set('beforeMessageId', options.beforeMessageId);
    }
    if (options.limit !== undefined) {
      params.set('limit', String(options.limit));
    }
    const qs = params.toString();
    return agentsRequest<AgentSessionMessagesPageDto>(
      `/api/v1/agents/sessions/${encodeURIComponent(id)}/messages${qs ? `?${qs}` : ''}`,
      {
        signal: options.signal,
        errorOptions: { suppressGlobalError: true },
      },
    );
  },

  switchActiveBranch: (id: string, targetMessageId: string) =>
    agentsRequest<AgentSessionDetailDto>(
      `/api/v1/agents/sessions/${encodeURIComponent(id)}/active-branch`,
      {
        method: 'PATCH',
        body: { targetMessageId },
        errorOptions: { suppressGlobalError: true },
      },
    ),

  submitMessageFeedback: (
    sessionId: string,
    messageId: string,
    input: SubmitAgentMessageFeedbackInput,
  ) =>
    agentsRequest<AgentMessageFeedbackDto>(
      `/api/v1/agents/sessions/${encodeURIComponent(sessionId)}/messages/${encodeURIComponent(messageId)}/feedback`,
      {
        method: 'PUT',
        body: input,
        errorOptions: { suppressGlobalError: true },
      },
    ),

  deleteMessageFeedback: (sessionId: string, messageId: string) =>
    agentsRequest<void>(
      `/api/v1/agents/sessions/${encodeURIComponent(sessionId)}/messages/${encodeURIComponent(messageId)}/feedback`,
      {
        method: 'DELETE',
        errorOptions: { suppressGlobalError: true },
      },
    ),

  startReloadRun: (
    sessionId: string,
    messageId: string,
    input: ReloadAgentMessageInput = {},
  ) =>
    agentsRequest<AgentBackgroundRunDto>(
      `/api/v1/agents/sessions/${encodeURIComponent(sessionId)}/messages/${encodeURIComponent(messageId)}/reload-runs`,
      {
        method: 'POST',
        body: input,
        errorOptions: { suppressGlobalError: true },
      },
    ),

  startEditRun: (
    sessionId: string,
    messageId: string,
    input: EditAgentMessageInput,
  ) =>
    agentsRequest<AgentBackgroundRunDto>(
      `/api/v1/agents/sessions/${encodeURIComponent(sessionId)}/messages/${encodeURIComponent(messageId)}/edit-runs`,
      {
        method: 'POST',
        body: input,
        errorOptions: { suppressGlobalError: true },
      },
    ),

  renameSession: (id: string, input: RenameAgentSessionInput) =>
    agentsRequest<AgentSessionSummaryDto>(`/api/v1/agents/sessions/${encodeURIComponent(id)}`, {
      method: 'PATCH',
      body: input,
      errorOptions: { suppressGlobalError: true },
    }),

  switchSessionModel: (id: string, input: SwitchAgentSessionModelInput) =>
    agentsRequest<AgentSessionDetailDto>(`/api/v1/agents/sessions/${encodeURIComponent(id)}/model`, {
      method: 'PATCH',
      body: input,
      errorOptions: { suppressGlobalError: true },
    }),

  switchSessionMode: (id: string, input: SwitchAgentSessionModeInput) =>
    agentsRequest<AgentSessionDetailDto>(`/api/v1/agents/sessions/${encodeURIComponent(id)}/mode`, {
      method: 'PATCH',
      body: input,
      errorOptions: { suppressGlobalError: true },
    }),

  deleteSession: (id: string) =>
    agentsRequest<void>(`/api/v1/agents/sessions/${encodeURIComponent(id)}`, {
      method: 'DELETE',
      errorOptions: { suppressGlobalError: true },
    }),

  streamMessage: (
    sessionId: string,
    input: SendAgentMessageInput,
    callbacks: AgentStreamCallbacks,
    signal?: AbortSignal,
  ) =>
    consumeSseStream(
      `/api/v1/agents/sessions/${encodeURIComponent(sessionId)}/messages/stream`,
      input,
      callbacks,
      signal,
    ),

  streamMessageWithAttachments: (
    sessionId: string,
    input: {
      message: string;
      rowVersion?: string | null;
      reasoningEffort?: string | null;
      pageContext?: AgentPageContextDto | null;
      agentMode?: string | null;
      files: File[];
    },
    callbacks: AgentStreamCallbacks,
    signal?: AbortSignal,
  ) => {
    const formData = new FormData();
    formData.append('message', input.message);
    if (input.rowVersion) {
      formData.append('rowVersion', input.rowVersion);
    }
    if (input.reasoningEffort) {
      formData.append('reasoningEffort', input.reasoningEffort);
    }
    if (input.pageContext) {
      formData.append('pageContextJson', JSON.stringify(input.pageContext));
    }
    if (input.agentMode) {
      formData.append('agentMode', input.agentMode);
    }
    for (const file of input.files) {
      formData.append('files', file);
    }
    return consumeSseStream(
      `/api/v1/agents/sessions/${encodeURIComponent(sessionId)}/messages/stream-with-attachments`,
      formData,
      callbacks,
      signal,
    );
  },

  streamApproval: (
    sessionId: string,
    input: SubmitAgentApprovalInput,
    callbacks: AgentStreamCallbacks,
    signal?: AbortSignal,
  ) =>
    consumeSseStream(
      `/api/v1/agents/sessions/${encodeURIComponent(sessionId)}/approvals/stream`,
      input,
      callbacks,
      signal,
    ),

  // ── Detached Background Runs & Resumable Event Stream ──

  startSessionRun: (sessionId: string, input: SendAgentMessageInput) =>
    agentsRequest<AgentBackgroundRunDto>(
      `/api/v1/agents/sessions/${encodeURIComponent(sessionId)}/runs`,
      {
        method: 'POST',
        body: input,
        errorOptions: { suppressGlobalError: true },
      },
    ),

  startSessionRunWithAttachments: async (
    sessionId: string,
    input: {
      message: string;
      rowVersion?: string | null;
      reasoningEffort?: string | null;
      pageContext?: AgentPageContextDto | null;
      agentMode?: string | null;
      files: File[];
    },
    signal?: AbortSignal,
  ): Promise<AgentBackgroundRunDto> => {
    const formData = new FormData();
    formData.append('message', input.message);
    if (input.rowVersion) formData.append('rowVersion', input.rowVersion);
    if (input.reasoningEffort) formData.append('reasoningEffort', input.reasoningEffort);
    if (input.pageContext) formData.append('pageContextJson', JSON.stringify(input.pageContext));
    if (input.agentMode) formData.append('agentMode', input.agentMode);
    for (const file of input.files) {
      formData.append('files', file);
    }

    const headers: Record<string, string> = { Accept: 'application/json' };
    let response: Response;
    try {
      const token = await ensureCsrfToken(false, signal);
      headers[getCsrfHeaderName()] = token;
      response = await fetch(
        `/api/v1/agents/sessions/${encodeURIComponent(sessionId)}/runs-with-attachments`,
        {
          method: 'POST',
          credentials: 'include',
          headers,
          body: formData,
          signal,
        },
      );
    } catch (err) {
      handleApiNetworkError(err, { suppressGlobalError: true });
    }

    if (!response.ok) {
      await handleApiErrorResponse(response, 'POST', { suppressGlobalError: true });
    }

    return (await response.json()) as AgentBackgroundRunDto;
  },

  startApprovalRun: (sessionId: string, input: SubmitAgentApprovalInput) =>
    agentsRequest<AgentBackgroundRunDto>(
      `/api/v1/agents/sessions/${encodeURIComponent(sessionId)}/approvals/runs`,
      {
        method: 'POST',
        body: input,
        errorOptions: { suppressGlobalError: true },
      },
    ),

  getActiveSessionRun: async (
    sessionId: string,
    signal?: AbortSignal,
  ): Promise<AgentBackgroundRunDto | null> => {
    const res = await agentsRequest<AgentBackgroundRunDto | undefined>(
      `/api/v1/agents/sessions/${encodeURIComponent(sessionId)}/active-run`,
      { signal, errorOptions: { suppressGlobalError: true } },
    );
    return res ?? null;
  },

  listRuns: (limit = 30, signal?: AbortSignal) =>
    agentsRequest<AgentBackgroundRunDto[]>(
      `/api/v1/agents/runs?limit=${encodeURIComponent(String(limit))}`,
      { signal, errorOptions: { suppressGlobalError: true } },
    ),

  getRun: (runId: string, signal?: AbortSignal) =>
    agentsRequest<AgentBackgroundRunDto>(
      `/api/v1/agents/runs/${encodeURIComponent(runId)}`,
      { signal, errorOptions: { suppressGlobalError: true } },
    ),

  cancelRun: (runId: string) =>
    agentsRequest<AgentBackgroundRunDto>(
      `/api/v1/agents/runs/${encodeURIComponent(runId)}/cancel`,
      { method: 'POST', errorOptions: { suppressGlobalError: true } },
    ),

  injectRunMessage: (runId: string, message: string) =>
    agentsRequest<InjectRunMessageResponseDto>(
      `/api/v1/agents/runs/${encodeURIComponent(runId)}/inject`,
      {
        method: 'POST',
        body: { message },
        errorOptions: { suppressGlobalError: true },
      },
    ),

  streamRunEvents: (
    runId: string,
    callbacks: AgentStreamCallbacks,
    options: StreamRunEventsOptions = {},
  ) => consumeResumableRunStream(runId, callbacks, options),

  // ── Multi-Agent Visual Workflows & Checkpoints ──

  listWorkflows: (includeDisabled = true, signal?: AbortSignal) =>
    agentsRequest<AgentWorkflowSummaryDto[]>(
      `/api/v1/agents/workflows?includeDisabled=${includeDisabled ? 'true' : 'false'}`,
      { signal, errorOptions: { suppressGlobalError: true } },
    ),

  getWorkflow: (id: string, signal?: AbortSignal) =>
    agentsRequest<AgentWorkflowDetailDto>(
      `/api/v1/agents/workflows/${encodeURIComponent(id)}`,
      { signal, errorOptions: { suppressGlobalError: true } },
    ),

  createWorkflow: (input: CreateAgentWorkflowInput) =>
    agentsRequest<AgentWorkflowDetailDto>('/api/v1/agents/workflows', {
      method: 'POST',
      body: input,
      errorOptions: { suppressGlobalError: true },
    }),

  updateWorkflow: (id: string, input: UpdateAgentWorkflowInput) =>
    agentsRequest<AgentWorkflowDetailDto>(
      `/api/v1/agents/workflows/${encodeURIComponent(id)}`,
      { method: 'PUT', body: input, errorOptions: { suppressGlobalError: true } },
    ),

  cloneWorkflow: (id: string, input: CloneAgentWorkflowInput = {}) =>
    agentsRequest<AgentWorkflowDetailDto>(
      `/api/v1/agents/workflows/${encodeURIComponent(id)}/clone`,
      { method: 'POST', body: input, errorOptions: { suppressGlobalError: true } },
    ),

  deleteWorkflow: (id: string) =>
    agentsRequest<void>(`/api/v1/agents/workflows/${encodeURIComponent(id)}`, {
      method: 'DELETE',
      errorOptions: { suppressGlobalError: true },
    }),

  startWorkflowRun: (workflowId: string, input: StartAgentWorkflowRunInput) =>
    agentsRequest<AgentWorkflowRunDetailDto>(
      `/api/v1/agents/workflows/${encodeURIComponent(workflowId)}/runs`,
      { method: 'POST', body: input, errorOptions: { suppressGlobalError: true } },
    ),

  listWorkflowRuns: (workflowId?: string | null, limit = 30, signal?: AbortSignal) => {
    const params = new URLSearchParams();
    if (workflowId) params.set('workflowId', workflowId);
    params.set('limit', String(limit));
    return agentsRequest<AgentWorkflowRunSummaryDto[]>(
      `/api/v1/agents/workflows/runs?${params.toString()}`,
      { signal, errorOptions: { suppressGlobalError: true } },
    );
  },

  getWorkflowRun: (runId: string, signal?: AbortSignal) =>
    agentsRequest<AgentWorkflowRunDetailDto>(
      `/api/v1/agents/workflows/runs/${encodeURIComponent(runId)}`,
      { signal, errorOptions: { suppressGlobalError: true } },
    ),

  submitWorkflowApproval: (runId: string, input: SubmitWorkflowApprovalInput) =>
    agentsRequest<AgentWorkflowRunDetailDto>(
      `/api/v1/agents/workflows/runs/${encodeURIComponent(runId)}/approve`,
      { method: 'POST', body: input, errorOptions: { suppressGlobalError: true } },
    ),

  resumeWorkflowCheckpoint: (
    runId: string,
    checkpointId: string,
    input: ResumeWorkflowCheckpointInput = {},
  ) =>
    agentsRequest<AgentWorkflowRunDetailDto>(
      `/api/v1/agents/workflows/runs/${encodeURIComponent(runId)}/checkpoints/${encodeURIComponent(checkpointId)}/resume`,
      { method: 'POST', body: input, errorOptions: { suppressGlobalError: true } },
    ),

  getUsage: (days: number, scope: 'mine' | 'all', signal?: AbortSignal) =>
    agentsRequest<AgentUsageSummaryDto>(
      `/api/v1/agents/usage?days=${encodeURIComponent(String(days))}&scope=${encodeURIComponent(scope)}`,
      {
        signal,
        errorOptions: { suppressGlobalError: true },
      },
    ),

  getAlertDiagnoses: (alertId: string, signal?: AbortSignal) =>
    agentsRequest<AgentAlertDiagnosisDto[]>(
      `/api/v1/agents/alert-diagnoses/${encodeURIComponent(alertId)}`,
      {
        signal,
        errorOptions: { suppressGlobalError: true },
      },
    ),

  triggerAlertDiagnosis: (alertId: string) =>
    agentsRequest<TriggerAlertDiagnosisResponseDto>(
      `/api/v1/agents/alert-diagnoses/${encodeURIComponent(alertId)}/trigger`,
      {
        method: 'POST',
        errorOptions: { suppressGlobalError: true },
      },
    ),

  listMcpServers: (signal?: AbortSignal) =>
    agentsRequest<AgentMcpServerDto[]>('/api/v1/agents/mcp-servers', {
      signal,
      errorOptions: { suppressGlobalError: true },
    }),

  createMcpServer: (input: CreateAgentMcpServerInput) =>
    agentsRequest<AgentMcpServerDto>('/api/v1/agents/mcp-servers', {
      method: 'POST',
      body: input,
      errorOptions: { suppressGlobalError: true },
    }),

  updateMcpServer: (id: string, input: UpdateAgentMcpServerInput) =>
    agentsRequest<AgentMcpServerDto>(`/api/v1/agents/mcp-servers/${encodeURIComponent(id)}`, {
      method: 'PATCH',
      body: input,
      errorOptions: { suppressGlobalError: true },
    }),

  deleteMcpServer: (id: string) =>
    agentsRequest<void>(`/api/v1/agents/mcp-servers/${encodeURIComponent(id)}`, {
      method: 'DELETE',
      errorOptions: { suppressGlobalError: true },
    }),

  testMcpServer: (id: string) =>
    agentsRequest<TestAgentMcpServerResponseDto>(
      `/api/v1/agents/mcp-servers/${encodeURIComponent(id)}/test`,
      {
        method: 'POST',
        errorOptions: { suppressGlobalError: true },
      },
    ),

  listSkills: (signal?: AbortSignal) =>
    agentsRequest<AgentSkillDto[]>('/api/v1/agents/skills', {
      signal,
      errorOptions: { suppressGlobalError: true },
    }),

  createSkill: (input: CreateAgentSkillInput) =>
    agentsRequest<AgentSkillDto>('/api/v1/agents/skills', {
      method: 'POST',
      body: input,
      errorOptions: { suppressGlobalError: true },
    }),

  updateSkill: (id: string, input: UpdateAgentSkillInput) =>
    agentsRequest<AgentSkillDto>(`/api/v1/agents/skills/${encodeURIComponent(id)}`, {
      method: 'PATCH',
      body: input,
      errorOptions: { suppressGlobalError: true },
    }),

  deleteSkill: (id: string) =>
    agentsRequest<void>(`/api/v1/agents/skills/${encodeURIComponent(id)}`, {
      method: 'DELETE',
      errorOptions: { suppressGlobalError: true },
    }),

  listDefinitions: (signal?: AbortSignal) =>
    agentsRequest<AgentDefinitionSummaryDto[]>('/api/v1/agents/definitions', {
      signal,
      errorOptions: { suppressGlobalError: true },
    }),

  getToolingCatalog: (signal?: AbortSignal) =>
    agentsRequest<AgentToolingCatalogResponseDto>('/api/v1/agents/definitions/tooling-catalog', {
      signal,
      errorOptions: { suppressGlobalError: true },
    }),

  getDefinition: (id: string, signal?: AbortSignal) =>
    agentsRequest<AgentDefinitionDetailDto>(
      `/api/v1/agents/definitions/${encodeURIComponent(id)}`,
      {
        signal,
        errorOptions: { suppressGlobalError: true },
      },
    ),

  createDefinition: (input: CreateAgentDefinitionInput) =>
    agentsRequest<AgentDefinitionDetailDto>('/api/v1/agents/definitions', {
      method: 'POST',
      body: input,
      errorOptions: { suppressGlobalError: true },
    }),

  updateDefinition: (id: string, input: UpdateAgentDefinitionInput) =>
    agentsRequest<AgentDefinitionDetailDto>(
      `/api/v1/agents/definitions/${encodeURIComponent(id)}`,
      {
        method: 'PUT',
        body: input,
        errorOptions: { suppressGlobalError: true },
      },
    ),

  cloneDefinition: (id: string, input: CloneAgentDefinitionInput = {}) =>
    agentsRequest<AgentDefinitionDetailDto>(
      `/api/v1/agents/definitions/${encodeURIComponent(id)}/clone`,
      {
        method: 'POST',
        body: input,
        errorOptions: { suppressGlobalError: true },
      },
    ),

  resetBuiltInDefinition: (id: string, input: ResetAgentDefinitionInput) =>
    agentsRequest<AgentDefinitionDetailDto>(
      `/api/v1/agents/definitions/${encodeURIComponent(id)}/reset-builtin`,
      {
        method: 'POST',
        body: input,
        errorOptions: { suppressGlobalError: true },
      },
    ),

  deleteDefinition: (id: string) =>
    agentsRequest<void>(`/api/v1/agents/definitions/${encodeURIComponent(id)}`, {
      method: 'DELETE',
      errorOptions: { suppressGlobalError: true },
    }),

  listDefinitionRevisions: (id: string, signal?: AbortSignal) =>
    agentsRequest<AgentDefinitionRevisionDto[]>(
      `/api/v1/agents/definitions/${encodeURIComponent(id)}/revisions`,
      {
        signal,
        errorOptions: { suppressGlobalError: true },
      },
    ),

  rollbackDefinition: (id: string, targetVersion: number, input: RollbackAgentDefinitionInput) =>
    agentsRequest<AgentDefinitionDetailDto>(
      `/api/v1/agents/definitions/${encodeURIComponent(id)}/revisions/${encodeURIComponent(String(targetVersion))}/rollback`,
      {
        method: 'POST',
        body: input,
        errorOptions: { suppressGlobalError: true },
      },
    ),

  exportDefinition: (id: string) =>
    agentsRequest<AgentDefinitionExportDto>(
      `/api/v1/agents/definitions/${encodeURIComponent(id)}/export`,
      {
        errorOptions: { suppressGlobalError: true },
      },
    ),

  importDefinition: (input: ImportAgentDefinitionInput) =>
    agentsRequest<ImportAgentDefinitionResponseDto>('/api/v1/agents/definitions/import', {
      method: 'POST',
      body: input,
      errorOptions: { suppressGlobalError: true },
    }),

  listDigests: (limit = 30, signal?: AbortSignal) =>
    agentsRequest<AgentOpsDigestSummaryDto[]>(
      `/api/v1/agents/digests?limit=${encodeURIComponent(String(limit))}`,
      {
        signal,
        errorOptions: { suppressGlobalError: true },
      },
    ),

  getDigestDetail: (id: string, signal?: AbortSignal) =>
    agentsRequest<AgentOpsDigestDetailDto>(
      `/api/v1/agents/digests/${encodeURIComponent(id)}`,
      {
        signal,
        errorOptions: { suppressGlobalError: true },
      },
    ),

  triggerDigest: () =>
    agentsRequest<TriggerOpsDigestResponseDto>('/api/v1/agents/digests/trigger', {
      method: 'POST',
      errorOptions: { suppressGlobalError: true },
    }),

  getAttachmentUrl: (sessionId: string, fileId: string, download = false) =>
    `/api/v1/agents/sessions/${encodeURIComponent(sessionId)}/attachments/${encodeURIComponent(fileId)}${download ? '?download=true' : ''}`,

  fetchAttachmentText: async (
    sessionId: string,
    fileId: string,
    signal?: AbortSignal,
  ): Promise<string> => {
    const url = `/api/v1/agents/sessions/${encodeURIComponent(sessionId)}/attachments/${encodeURIComponent(fileId)}`;
    let response: Response;
    try {
      response = await fetch(url, {
        method: 'GET',
        credentials: 'include',
        headers: { Accept: 'text/plain, application/json, */*' },
        signal,
      });
    } catch (err) {
      handleApiNetworkError(err, { suppressGlobalError: true });
    }

    if (!response.ok) {
      await handleApiErrorResponse(response, 'GET', { suppressGlobalError: true });
    }

    return await response.text();
  },

  // ── Isolated Vector Knowledge Base RAG ──
  getKnowledgeStatus: (refresh = false, signal?: AbortSignal) =>
    agentsRequest<AgentVectorStoreStatusDto>(
      `/api/v1/agents/knowledge/status${refresh ? '?refresh=true' : ''}`,
      { signal, errorOptions: { suppressGlobalError: true } },
    ),

  listKnowledgeCollections: (signal?: AbortSignal) =>
    agentsRequest<AgentKnowledgeCollectionDto[]>('/api/v1/agents/knowledge/collections', {
      signal,
      errorOptions: { suppressGlobalError: true },
    }),

  createKnowledgeCollection: (input: CreateAgentKnowledgeCollectionInput) =>
    agentsRequest<AgentKnowledgeCollectionDto>('/api/v1/agents/knowledge/collections', {
      method: 'POST',
      body: input,
      errorOptions: { suppressGlobalError: true },
    }),

  updateKnowledgeCollection: (id: string, input: UpdateAgentKnowledgeCollectionInput) =>
    agentsRequest<AgentKnowledgeCollectionDto>(
      `/api/v1/agents/knowledge/collections/${encodeURIComponent(id)}`,
      {
        method: 'PUT',
        body: input,
        errorOptions: { suppressGlobalError: true },
      },
    ),

  deleteKnowledgeCollection: (id: string) =>
    agentsRequest<void>(`/api/v1/agents/knowledge/collections/${encodeURIComponent(id)}`, {
      method: 'DELETE',
      errorOptions: { suppressGlobalError: true },
    }),

  listKnowledgeDocuments: (collectionId: string, signal?: AbortSignal) =>
    agentsRequest<AgentKnowledgeDocumentDto[]>(
      `/api/v1/agents/knowledge/collections/${encodeURIComponent(collectionId)}/documents`,
      { signal, errorOptions: { suppressGlobalError: true } },
    ),

  ingestKnowledgeDocument: (collectionId: string, input: IngestAgentKnowledgeDocumentInput) =>
    agentsRequest<AgentKnowledgeDocumentDto>(
      `/api/v1/agents/knowledge/collections/${encodeURIComponent(collectionId)}/documents`,
      {
        method: 'POST',
        body: input,
        errorOptions: { suppressGlobalError: true },
      },
    ),

  uploadKnowledgeDocument: async (
    collectionId: string,
    file: File,
    title?: string,
  ): Promise<AgentKnowledgeDocumentDto> => {
    const token = await ensureCsrfToken(false);
    const formData = new FormData();
    formData.append('file', file);
    if (title?.trim()) {
      formData.append('title', title.trim());
    }
    const url = `/api/v1/agents/knowledge/collections/${encodeURIComponent(collectionId)}/documents/upload`;
    let response: Response;
    try {
      response = await fetch(url, {
        method: 'POST',
        credentials: 'include',
        headers: {
          Accept: 'application/json',
          [getCsrfHeaderName()]: token,
        },
        body: formData,
      });
    } catch (err) {
      handleApiNetworkError(err, { suppressGlobalError: true });
    }
    if (!response.ok) {
      await handleApiErrorResponse(response, 'POST', { suppressGlobalError: true });
    }
    return (await response.json()) as AgentKnowledgeDocumentDto;
  },

  listKnowledgeChunks: (documentId: string, signal?: AbortSignal) =>
    agentsRequest<AgentKnowledgeChunkDto[]>(
      `/api/v1/agents/knowledge/documents/${encodeURIComponent(documentId)}/chunks`,
      { signal, errorOptions: { suppressGlobalError: true } },
    ),

  deleteKnowledgeDocument: (documentId: string) =>
    agentsRequest<void>(`/api/v1/agents/knowledge/documents/${encodeURIComponent(documentId)}`, {
      method: 'DELETE',
      errorOptions: { suppressGlobalError: true },
    }),

  syncKnowledgeDiagnoses: (collectionId: string) =>
    agentsRequest<SyncKnowledgeDiagnosesResponseDto>(
      `/api/v1/agents/knowledge/collections/${encodeURIComponent(collectionId)}/sync-diagnoses`,
      { method: 'POST', errorOptions: { suppressGlobalError: true } },
    ),

  searchKnowledge: (input: AgentKnowledgeSearchInput) =>
    agentsRequest<AgentKnowledgeSearchHitDto[]>('/api/v1/agents/knowledge/search', {
      method: 'POST',
      body: input,
      errorOptions: { suppressGlobalError: true },
    }),

  // ── Cross-Session Long-Term Memories ──
  listMemories: (
    params: { scope?: string | null; category?: string | null; moduleKey?: string | null; keyword?: string | null } = {},
    signal?: AbortSignal,
  ) => {
    const qs = new URLSearchParams();
    if (params.scope) qs.set('scope', params.scope);
    if (params.category) qs.set('category', params.category);
    if (params.moduleKey) qs.set('moduleKey', params.moduleKey);
    if (params.keyword) qs.set('keyword', params.keyword);
    const q = qs.toString();
    return agentsRequest<AgentMemoryDto[]>(`/api/v1/agents/memories${q ? `?${q}` : ''}`, {
      signal,
      errorOptions: { suppressGlobalError: true },
    });
  },

  createMemory: (input: CreateAgentMemoryInput) =>
    agentsRequest<AgentMemoryDto>('/api/v1/agents/memories', {
      method: 'POST',
      body: input,
      errorOptions: { suppressGlobalError: true },
    }),

  updateMemory: (id: string, input: UpdateAgentMemoryInput) =>
    agentsRequest<AgentMemoryDto>(`/api/v1/agents/memories/${encodeURIComponent(id)}`, {
      method: 'PUT',
      body: input,
      errorOptions: { suppressGlobalError: true },
    }),

  deleteMemory: (id: string) =>
    agentsRequest<void>(`/api/v1/agents/memories/${encodeURIComponent(id)}`, {
      method: 'DELETE',
      errorOptions: { suppressGlobalError: true },
    }),

  // ── Parameter-Level Dynamic Policy Guardrails ──
  listGuardrailRules: (signal?: AbortSignal) =>
    agentsRequest<AgentGuardrailRuleDto[]>('/api/v1/agents/guardrails/rules', {
      signal,
      errorOptions: { suppressGlobalError: true },
    }),

  createGuardrailRule: (input: CreateAgentGuardrailRuleInput) =>
    agentsRequest<AgentGuardrailRuleDto>('/api/v1/agents/guardrails/rules', {
      method: 'POST',
      body: input,
      errorOptions: { suppressGlobalError: true },
    }),

  updateGuardrailRule: (id: string, input: UpdateAgentGuardrailRuleInput) =>
    agentsRequest<AgentGuardrailRuleDto>(
      `/api/v1/agents/guardrails/rules/${encodeURIComponent(id)}`,
      {
        method: 'PUT',
        body: input,
        errorOptions: { suppressGlobalError: true },
      },
    ),

  deleteGuardrailRule: (id: string) =>
    agentsRequest<void>(`/api/v1/agents/guardrails/rules/${encodeURIComponent(id)}`, {
      method: 'DELETE',
      errorOptions: { suppressGlobalError: true },
    }),

  evaluateGuardrail: (input: EvaluateAgentGuardrailInput) =>
    agentsRequest<EvaluateAgentGuardrailResponseDto>('/api/v1/agents/guardrails/evaluate', {
      method: 'POST',
      body: input,
      errorOptions: { suppressGlobalError: true },
    }),

  listGuardrailLogs: (
    params: { phase?: string | null; verdict?: string | null; limit?: number } = {},
    signal?: AbortSignal,
  ) => {
    const qs = new URLSearchParams();
    if (params.phase) qs.set('phase', params.phase);
    if (params.verdict) qs.set('verdict', params.verdict);
    if (params.limit) qs.set('limit', String(params.limit));
    const q = qs.toString();
    return agentsRequest<AgentGuardrailLogDto[]>(
      `/api/v1/agents/guardrails/logs${q ? `?${q}` : ''}`,
      { signal, errorOptions: { suppressGlobalError: true } },
    );
  },
};
