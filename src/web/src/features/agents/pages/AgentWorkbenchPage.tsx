import React, { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { AssistantRuntimeProvider } from '@assistant-ui/react';
import {
  Alert,
  App as AntdApp,
  Form,
  Input,
  Modal,
  Select,
  Space,
} from 'antd';
import { LockOutlined } from '@ant-design/icons';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useSearchParams } from 'react-router-dom';
import { ApiError } from '@/api/client';
import { useAuth } from '@/app/providers/AuthContext';
import { useI18n } from '@/shared/i18n';
import { agentsApi } from '../api';
import { agentsKeys } from '../api/queryKeys';
import { AgentContextBar } from '../components/AgentContextBar';
import { AgentSessionSidebar } from '../components/AgentSessionSidebar';
import { AgentThreadView } from '../components/AgentThreadView';
import { AgentToolsDrawer } from '../components/AgentToolsDrawer';
import { AgentUsageDrawer } from '../components/AgentUsageDrawer';
import { AgentMemoriesDrawer } from '../components/AgentMemoriesDrawer';
import { useAgentSessionStream } from '../hooks/useAgentSessionStream';
import { useAgentSessionActions } from '../hooks/useAgentSessionActions';
import { useEnterpriseAgentRuntime } from '../runtime/useEnterpriseAgentRuntime';
import { exportConversationAsMarkdown } from '../utils/exportConversation';
import type { AgentSlashCommandHandlers } from '../components/AgentComposerTriggers';
import '../styles/workbench.css';
import type {
  AgentApprovalDecisionItem,
  AgentCatalogItemDto,
  AgentOperatingMode,
  AgentReasoningEffort,
  AgentSessionSummaryDto,
  CreateAgentSessionInput,
  SubmitAgentApprovalInput,
} from '../types';

export const AgentWorkbenchPage: React.FC = () => {
  const { message } = AntdApp.useApp();
  const { t, locale } = useI18n();
  const { hasPermission } = useAuth();
  const qc = useQueryClient();
  const [searchParams, setSearchParams] = useSearchParams();

  const canManageProviders = hasPermission('agents.manage');
  const alertIdFromQuery = searchParams.get('alertId')?.trim() ?? '';
  const agentFromQuery = searchParams.get('agent')?.trim() ?? '';
  const sessionIdFromQuery = searchParams.get('sessionId')?.trim() ?? '';

  const [selectedSessionId, setSelectedSessionId] = useState<string | null>(() => sessionIdFromQuery || null);
  const [isDraftMode, setIsDraftMode] = useState<boolean>(() => Boolean(!sessionIdFromQuery && agentFromQuery));
  const [draftAgentName, setDraftAgentName] = useState<string | null>(() => agentFromQuery || null);
  const appliedAlertIdRef = useRef('');
  const appliedAgentSlugRef = useRef('');
  const appliedSessionIdRef = useRef('');
  const [pendingFiles, setPendingFiles] = useState<File[]>([]);
  const [toolsDrawerOpen, setToolsDrawerOpen] = useState(false);
  const [usageDrawerOpen, setUsageDrawerOpen] = useState(false);
  const [memoriesDrawerOpen, setMemoriesDrawerOpen] = useState(false);
  const [renameTarget, setRenameTarget] = useState<AgentSessionSummaryDto | null>(null);
  const [renameValue, setRenameValue] = useState('');
  const [todoToggleOverrides, setTodoToggleOverrides] = useState<Record<string, boolean>>({});
  const [sidebarCollapsed, setSidebarCollapsed] = useState(false);
  const [searchOpen, setSearchOpen] = useState(false);

  // New session modal state (agent role + provider + model)
  const [createModalOpen, setCreateModalOpen] = useState(false);
  const [newSessionAgentName, setNewSessionAgentName] = useState<string | undefined>(undefined);
  const [newSessionProviderId, setNewSessionProviderId] = useState<string | undefined>(undefined);
  const [newSessionModel, setNewSessionModel] = useState<string | undefined>(undefined);
  const [newSessionTitle, setNewSessionTitle] = useState('');
  const [draftProviderId, setDraftProviderId] = useState<string | null>(null);
  const [draftModel, setDraftModel] = useState<string | null>(null);
  const [draftAgentMode, setDraftAgentMode] = useState<AgentOperatingMode>('execute');
  const [reasoningEffortOverride, setReasoningEffortOverride] = useState<AgentReasoningEffort | null>(null);

  const notifiedUnconfiguredRef = useRef(false);
  const lastNotifiedErrorRef = useRef<unknown>(null);

  const catalogQuery = useQuery({
    queryKey: agentsKeys.catalog,
    queryFn: ({ signal }) => agentsApi.getCatalog(signal),
  });

  const sessionsQuery = useQuery({
    queryKey: agentsKeys.sessions,
    queryFn: ({ signal }) => agentsApi.listSessions(signal),
  });

  const activeSessionId = useMemo(() => {
    if (isDraftMode) return null;
    const sessions = sessionsQuery.data ?? [];
    if (
      selectedSessionId
      && (sessionsQuery.isFetching || sessions.length === 0 || sessions.some((s) => s.id === selectedSessionId))
    ) {
      return selectedSessionId;
    }
    return sessions[0]?.id ?? null;
  }, [isDraftMode, selectedSessionId, sessionsQuery.data, sessionsQuery.isFetching]);

  const detailQuery = useQuery({
    queryKey: agentsKeys.sessionDetail(activeSessionId ?? ''),
    queryFn: ({ signal }) => agentsApi.getSession(activeSessionId!, signal),
    enabled: Boolean(activeSessionId),
  });

  const {
    isStreaming,
    activeRunId,
    streamingUserText,
    streamingAttachments,
    streamingReasoningText,
    reasoningStartedAt,
    reasoningCompletedAt,
    runStartedAt,
    streamingAssistantText,
    streamingTools,
    streamingApprovals,
    streamingTodos,
    streamingGuardrail,
    connectionState,
    cancelledTurn,
    liveSuggestions,
    timingByMessageId,
    guardrailByMessageId,
    executeStreamTurn,
    cancelRun,
    injectActiveRunMessage,
  } = useAgentSessionStream({ activeSessionId });

  const createSessionMutation = useMutation({
    mutationFn: (input: CreateAgentSessionInput) => agentsApi.createSession(input),
    onSuccess: async (created) => {
      setIsDraftMode(false);
      setSelectedSessionId(created.id);
      setCreateModalOpen(false);
      setNewSessionTitle('');
      await qc.invalidateQueries({ queryKey: agentsKeys.sessions });
    },
    onError: (err) => {
      message.error(err instanceof ApiError ? err.localizedMessage : t('agents.loadError'));
    },
  });

  const renameSessionMutation = useMutation({
    mutationFn: (payload: { id: string; title: string; rowVersion: string }) =>
      agentsApi.renameSession(payload.id, { title: payload.title, rowVersion: payload.rowVersion }),
    onSuccess: async (updated) => {
      setRenameTarget(null);
      setRenameValue('');
      message.success(t('agents.sessionRenameSuccess'));
      await qc.invalidateQueries({ queryKey: agentsKeys.sessions });
      await qc.invalidateQueries({ queryKey: agentsKeys.sessionDetail(updated.id) });
    },
    onError: (err) => {
      message.error(err instanceof ApiError ? err.localizedMessage : t('agents.loadError'));
    },
  });

  const deleteSessionMutation = useMutation({
    mutationFn: (id: string) => agentsApi.deleteSession(id),
    onSuccess: async (_data, deletedId) => {
      if (selectedSessionId === deletedId) {
        setSelectedSessionId(null);
      }
      message.success(t('agents.sessionDeleteSuccess'));
      await qc.invalidateQueries({ queryKey: agentsKeys.sessions });
    },
    onError: (err) => {
      message.error(err instanceof ApiError ? err.localizedMessage : t('agents.loadError'));
    },
  });

  const switchModelMutation = useMutation({
    mutationFn: (payload: { id: string; providerId: string | null; model: string; rowVersion: string }) =>
      agentsApi.switchSessionModel(payload.id, {
        providerId: payload.providerId,
        model: payload.model,
        rowVersion: payload.rowVersion,
      }),
    onSuccess: async (updated) => {
      qc.setQueryData(agentsKeys.sessionDetail(updated.id), updated);
      const providerLabel =
        updated.providerNameSnapshot
        ?? updated.providerTypeSnapshot
        ?? (updated.providerSource === 'env' ? t('agents.providersEnvOrigin') : '-');
      message.success(
        t('agents.modelSwitcherSuccess', {
          provider: providerLabel,
          model: updated.modelSnapshot ?? '-',
        }),
      );
      await qc.invalidateQueries({ queryKey: agentsKeys.sessions, exact: true });
    },
    onError: (err) => {
      message.error(err instanceof ApiError ? err.localizedMessage : t('agents.loadError'));
    },
  });

  const switchModeMutation = useMutation({
    mutationFn: (payload: { id: string; mode: AgentOperatingMode; rowVersion: string }) =>
      agentsApi.switchSessionMode(payload.id, {
        mode: payload.mode,
        rowVersion: payload.rowVersion,
      }),
    onSuccess: (updated) => {
      qc.setQueryData(agentsKeys.sessionDetail(updated.id), updated);
      const nextMode = updated.agentMode === 'plan' ? 'plan' : 'execute';
      message.success(
        t('agents.modeSwitchedSuccess', {
          mode: nextMode === 'plan' ? t('agents.modePlan') : t('agents.modeExecute'),
        }),
      );
    },
    onError: (err) => {
      message.error(err instanceof ApiError ? err.localizedMessage : t('agents.loadError'));
    },
  });

  const catalog = catalogQuery.data;

  useEffect(() => {
    if (!catalog) return;
    if (catalog.isConfigured) {
      notifiedUnconfiguredRef.current = false;
      return;
    }
    if (notifiedUnconfiguredRef.current) return;
    notifiedUnconfiguredRef.current = true;
    const desc =
      catalog.unconfiguredReason === 'AGENT_NO_ENABLED_PROVIDER'
        ? t('agents.providerNoEnabledDesc')
        : t('agents.providerNotReadyDesc', {
            provider: catalog.defaultProviderName ?? catalog.provider,
            model: catalog.model,
          });
    message.warning(`${t('agents.providerNotReadyTitle')}：${desc}`);
  }, [catalog, message, t]);

  useEffect(() => {
    const queryError = catalogQuery.error ?? sessionsQuery.error ?? detailQuery.error;
    if (!queryError || lastNotifiedErrorRef.current === queryError) return;
    lastNotifiedErrorRef.current = queryError;
    message.error(
      queryError instanceof ApiError ? queryError.localizedMessage : t('agents.loadError'),
    );
  }, [catalogQuery.error, detailQuery.error, message, sessionsQuery.error, t]);
  const availableAgents = useMemo(() => catalog?.agents ?? [], [catalog?.agents]);
  const detail = detailQuery.data;
  const activeAgent = useMemo(() => {
    if (detail) {
      return availableAgents.find((a) => a.name === detail.agentName);
    }
    if (draftAgentName) {
      return availableAgents.find((a) => a.name === draftAgentName) ?? availableAgents[0];
    }
    return availableAgents[0];
  }, [availableAgents, detail, draftAgentName]);
  const enabledProviders = useMemo(() => catalog?.providers ?? [], [catalog?.providers]);
  const isDbProviderMode = catalog?.providerSource === 'db';
  const sessions = sessionsQuery.data ?? [];
  const effectiveDraftProvider = useMemo(() => {
    const agentPreferredProviderId = !detail ? activeAgent?.defaultProviderId : null;
    return (
      enabledProviders.find((p) => p.id === draftProviderId)
      ?? (agentPreferredProviderId
        ? enabledProviders.find((p) => p.id === agentPreferredProviderId)
        : undefined)
      ?? enabledProviders.find((p) => p.id === catalog?.defaultProviderId)
      ?? enabledProviders[0]
      ?? null
    );
  }, [activeAgent, catalog?.defaultProviderId, detail, draftProviderId, enabledProviders]);
  const effectiveDraftModel = useMemo(() => {
    if (!effectiveDraftProvider) return null;
    if (draftModel && effectiveDraftProvider.models.includes(draftModel)) {
      return draftModel;
    }
    if (
      !detail
      && !draftProviderId
      && activeAgent?.defaultModel
      && effectiveDraftProvider.models.includes(activeAgent.defaultModel)
    ) {
      return activeAgent.defaultModel;
    }
    return effectiveDraftProvider.defaultModel ?? effectiveDraftProvider.models[0] ?? null;
  }, [activeAgent, detail, draftModel, draftProviderId, effectiveDraftProvider]);
  const reasoningEffort = useMemo<AgentReasoningEffort>(() => {
    if (reasoningEffortOverride) return reasoningEffortOverride;
    const preset = !detail ? activeAgent?.defaultReasoningEffort : null;
    if (
      preset === 'none'
      || preset === 'low'
      || preset === 'medium'
      || preset === 'high'
      || preset === 'xhigh'
    ) {
      return preset;
    }
    return 'auto';
  }, [activeAgent, detail, reasoningEffortOverride]);
  const isAgentUnavailable = Boolean(detail && detail.isAgentAvailable === false);
  const isProviderUnavailable = Boolean(detail && !detail.isProviderAvailable);
  const isActiveSessionReadOnly = isAgentUnavailable || isProviderUnavailable;
  const effectiveAgentMode: AgentOperatingMode = detail
    ? (detail.agentMode === 'plan' ? 'plan' : 'execute')
    : draftAgentMode;

  const handleSwitchAgentMode = useCallback(
    (nextMode: AgentOperatingMode) => {
      if (nextMode === effectiveAgentMode) return;
      if (detail) {
        switchModeMutation.mutate({
          id: detail.id,
          mode: nextMode,
          rowVersion: detail.rowVersion,
        });
        return;
      }
      setDraftAgentMode(nextMode);
    },
    [detail, effectiveAgentMode, switchModeMutation],
  );

  const handleToggleAgentMode = useCallback(() => {
    handleSwitchAgentMode(effectiveAgentMode === 'plan' ? 'execute' : 'plan');
  }, [effectiveAgentMode, handleSwitchAgentMode]);

  const handleSelectDraftAgent = useCallback((agent: AgentCatalogItemDto) => {
    setDraftAgentName(agent.name);
    setDraftProviderId(null);
    setDraftModel(null);
    setReasoningEffortOverride(null);
  }, []);
  const canCreateNewSession = !(isDbProviderMode && enabledProviders.length === 0);
  const visiblePendingApprovals = isStreaming
    ? streamingApprovals
    : (detail?.pendingApprovals ?? []);
  const visibleTodos = isStreaming && streamingTodos !== null
    ? streamingTodos
    : (detail?.todos ?? []);

  const todoSessionKey = activeSessionId ?? '__none__';
  const hasIncompleteTodo = visibleTodos.some((item) => !item.isComplete);
  const todosExpanded = todoToggleOverrides[todoSessionKey] ?? hasIncompleteTodo;
  const handleToggleTodos = useCallback(() => {
    setTodoToggleOverrides((prev) => ({
      ...prev,
      [todoSessionKey]: !(prev[todoSessionKey] ?? hasIncompleteTodo),
    }));
  }, [hasIncompleteTodo, todoSessionKey]);

  const selectedModalProvider = useMemo(
    () => enabledProviders.find((p) => p.id === newSessionProviderId) ?? enabledProviders[0],
    [enabledProviders, newSessionProviderId],
  );

  const handleOpenNewSession = useCallback(() => {
    const preferredAgent = activeAgent ?? availableAgents[0];
    if (isDbProviderMode && enabledProviders.length > 0) {
      const preferred =
        (preferredAgent?.defaultProviderId
          ? enabledProviders.find((p) => p.id === preferredAgent.defaultProviderId)
          : undefined)
        ?? enabledProviders.find((p) => p.id === catalog?.defaultProviderId)
        ?? enabledProviders[0]!;
      const preferredModel =
        preferredAgent?.defaultModel && preferred.models.includes(preferredAgent.defaultModel)
          ? preferredAgent.defaultModel
          : preferred.defaultModel;
      setNewSessionAgentName(preferredAgent?.name);
      setNewSessionProviderId(preferred.id);
      setNewSessionModel(preferredModel);
      setNewSessionTitle('');
      setCreateModalOpen(true);
      return;
    }

    createSessionMutation.mutate({ agentName: preferredAgent?.name });
  }, [
    activeAgent,
    availableAgents,
    catalog?.defaultProviderId,
    createSessionMutation,
    enabledProviders,
    isDbProviderMode,
  ]);

  const sendMessage = useCallback(
    async (text: string, includePendingFiles = true) => {
      const content = text.trim();
      if (!content || isStreaming || isActiveSessionReadOnly) return;

      const filesToSend = includePendingFiles ? pendingFiles : [];
      let targetRowVersion = detailQuery.data?.rowVersion ?? null;

      await executeStreamTurn({
        optimisticUserText: content,
        files: filesToSend,
        prepareSession: async () => {
          if (activeSessionId) {
            if (includePendingFiles && filesToSend.length > 0) {
              setPendingFiles([]);
            }
            return { sessionId: activeSessionId };
          }
          const initialAgentName = activeAgent?.name ?? availableAgents[0]?.name;
          const initialProvider = effectiveDraftProvider ?? enabledProviders[0];
          const initialModel = effectiveDraftModel ?? initialProvider?.defaultModel;
          const created = await agentsApi.createSession(
            isDbProviderMode && initialProvider
              ? {
                  agentName: initialAgentName,
                  providerId: initialProvider.id,
                  model: initialModel,
                }
              : { agentName: initialAgentName },
          );
          targetRowVersion = created.rowVersion;
          qc.setQueryData(agentsKeys.sessionDetail(created.id), created);
          setIsDraftMode(false);
          setSelectedSessionId(created.id);
          await qc.invalidateQueries({ queryKey: agentsKeys.sessions });
          if (includePendingFiles && filesToSend.length > 0) {
            setPendingFiles([]);
          }
          return { sessionId: created.id };
        },
        startRun: (targetSessionId, signal) => {
          const effortPayload = reasoningEffort === 'auto' ? null : reasoningEffort;
          const modePayload = !detail && draftAgentMode !== 'execute' ? draftAgentMode : undefined;
          if (filesToSend.length > 0) {
            return agentsApi.startSessionRunWithAttachments(
              targetSessionId,
              {
                message: content,
                rowVersion: targetRowVersion,
                reasoningEffort: effortPayload,
                ...(modePayload ? { agentMode: modePayload } : {}),
                files: filesToSend,
              },
              signal,
            );
          }
          return agentsApi.startSessionRun(targetSessionId, {
            message: content,
            rowVersion: targetRowVersion,
            reasoningEffort: effortPayload,
            ...(modePayload ? { agentMode: modePayload } : {}),
          });
        },
      });
    },
    [
      activeAgent,
      activeSessionId,
      availableAgents,
      detail,
      detailQuery.data?.rowVersion,
      draftAgentMode,
      effectiveDraftModel,
      effectiveDraftProvider,
      enabledProviders,
      executeStreamTurn,
      isActiveSessionReadOnly,
      isDbProviderMode,
      isStreaming,
      pendingFiles,
      qc,
      reasoningEffort,
    ],
  );

  const submitApprovalRun = useCallback(
    async (payload: SubmitAgentApprovalInput) => {
      if (!activeSessionId || isStreaming || isActiveSessionReadOnly) return;

      await executeStreamTurn({
        startRun: (sessionId) =>
          agentsApi.startApprovalRun(sessionId, {
            ...payload,
            rowVersion: detailQuery.data?.rowVersion ?? null,
            reasoningEffort: reasoningEffort === 'auto' ? null : reasoningEffort,
          }),
        onSuccessMessage: t('agents.approvalSubmitted'),
      });
    },
    [
      activeSessionId,
      detailQuery.data?.rowVersion,
      executeStreamTurn,
      isActiveSessionReadOnly,
      isStreaming,
      reasoningEffort,
      t,
    ],
  );

  const handleApprovalDecision = useCallback(
    async (requestId: string, approved: boolean, reason?: string) => {
      await submitApprovalRun({
        requestId,
        approved,
        reason: reason ?? null,
      });
    },
    [submitApprovalRun],
  );

  const handleBatchApprovalDecision = useCallback(
    async (decisions: AgentApprovalDecisionItem[]) => {
      if (decisions.length === 0) return;
      await submitApprovalRun({
        approved: decisions.every((d) => d.approved),
        decisions,
      });
    },
    [submitApprovalRun],
  );

  const handleRuntimeSend = useCallback(
    async (text: string) => {
      await sendMessage(text, true);
    },
    [sendMessage],
  );

  const handleSelectSession = useCallback((id: string) => {
    setIsDraftMode(false);
    setSelectedSessionId(id);
  }, []);

  const handleDeleteSession = useCallback(
    (id: string) => {
      deleteSessionMutation.mutate(id);
    },
    [deleteSessionMutation],
  );

  const handleSelectModel = useCallback(
    (providerId: string, model: string) => {
      if (isStreaming || switchModelMutation.isPending) return;

      if (detail) {
        switchModelMutation.mutate({
          id: detail.id,
          providerId,
          model,
          rowVersion: detail.rowVersion,
        });
        return;
      }

      setDraftProviderId(providerId);
      setDraftModel(model);
    },
    [detail, isStreaming, switchModelMutation],
  );

  const isLoadingSession = detailQuery.isLoading && !isStreaming;

  const {
    allPersistedMessages,
    hasEarlierMessages,
    handleLoadEarlier,
    reloadModelOptions,
    handleReloadMessage,
    handleReloadWithModel,
    handleEditMessage,
    handleSwitchBranch,
    handleSubmitFeedback,
    handleClearFeedback,
    handleRuntimeFeedback,
  } = useAgentSessionActions({
    activeSessionId,
    detail,
    isStreaming,
    isReadOnly: isActiveSessionReadOnly,
    reasoningEffort,
    providers: enabledProviders,
    executeStreamTurn,
  });

  const followUpSuggestions = useMemo(
    () => liveSuggestions ?? detail?.followUpSuggestions ?? [],
    [detail?.followUpSuggestions, liveSuggestions],
  );

  const { runtime } = useEnterpriseAgentRuntime({
    activeSessionId,
    activeRunId,
    sessions,
    persistedMessages: allPersistedMessages,
    followUpSuggestions,
    hasEarlier: hasEarlierMessages,
    onLoadEarlier: handleLoadEarlier,
    isLoadingSession,
    isStreaming,
    isReadOnly: isActiveSessionReadOnly,
    streamingUserText,
    streamingAttachments,
    streamingReasoningText,
    reasoningStartedAt,
    reasoningCompletedAt,
    runStartedAt,
    streamingAssistantText,
    streamingTools,
    streamingGuardrail,
    cancelledTurn,
    timingByMessageId,
    guardrailByMessageId,
    speechLanguage: locale,
    onSelectSession: handleSelectSession,
    onNewSession: handleOpenNewSession,
    onDeleteSession: handleDeleteSession,
    onSendMessage: handleRuntimeSend,
    onReloadMessage: handleReloadMessage,
    onEditMessage: handleEditMessage,
    onSubmitFeedback: handleRuntimeFeedback,
    onSteerMessage: injectActiveRunMessage,
    onCancelRun: cancelRun,
  });

  const slashHandlers = useMemo<AgentSlashCommandHandlers>(
    () => ({
      onSwitchMode: handleSwitchAgentMode,
      onNewSession: handleOpenNewSession,
      onOpenTools: () => setToolsDrawerOpen(true),
      onOpenMemories: () => setMemoriesDrawerOpen(true),
      onOpenUsage: () => setUsageDrawerOpen(true),
      onExportConversation: () => {
        const exported = exportConversationAsMarkdown(
          detail?.title ?? activeAgent?.displayName ?? 'Agent Conversation',
          allPersistedMessages,
        );
        if (exported) {
          message.success(t('agents.slashExportSuccess'));
        } else {
          message.info(t('agents.slashExportEmpty'));
        }
      },
      onInsertPrompt: (prompt) => {
        runtime.thread.composer.setText(prompt);
      },
    }),
    [
      activeAgent?.displayName,
      allPersistedMessages,
      detail?.title,
      handleOpenNewSession,
      handleSwitchAgentMode,
      message,
      runtime,
      t,
    ],
  );

  const handleContinueStoppedRun = useCallback(() => {
    void sendMessage(t('agents.stoppedRunContinuePrompt'), false);
  }, [sendMessage, t]);

  const handleContinueTruncatedRun = useCallback(() => {
    void sendMessage(t('agents.truncatedContinuePrompt'), false);
  }, [sendMessage, t]);

  useEffect(() => {
    if (!sessionIdFromQuery || appliedSessionIdRef.current === sessionIdFromQuery) return;
    appliedSessionIdRef.current = sessionIdFromQuery;
    const targetId = sessionIdFromQuery;
    let cancelled = false;
    void Promise.resolve().then(() => {
      if (cancelled) return;
      setIsDraftMode(false);
      setSelectedSessionId(targetId);
      void qc.invalidateQueries({ queryKey: agentsKeys.sessions });
      void qc.invalidateQueries({ queryKey: agentsKeys.activeSessionRun(targetId) });
      const next = new URLSearchParams(searchParams);
      next.delete('sessionId');
      setSearchParams(next, { replace: true });
    });
    return () => {
      cancelled = true;
    };
  }, [qc, searchParams, sessionIdFromQuery, setSearchParams]);

  useEffect(() => {
    if (!agentFromQuery || appliedAgentSlugRef.current === agentFromQuery) return;
    appliedAgentSlugRef.current = agentFromQuery;
    const next = new URLSearchParams(searchParams);
    next.delete('agent');
    setSearchParams(next, { replace: true });
  }, [agentFromQuery, searchParams, setSearchParams]);

  useEffect(() => {
    if (!alertIdFromQuery || appliedAlertIdRef.current === alertIdFromQuery) return;
    appliedAlertIdRef.current = alertIdFromQuery;
    runtime.thread.composer.setText(
      t('agents.alertPrefillPrompt', { alertId: alertIdFromQuery }),
    );
    const next = new URLSearchParams(searchParams);
    next.delete('alertId');
    setSearchParams(next, { replace: true });
  }, [alertIdFromQuery, runtime, searchParams, setSearchParams, t]);

  const formatPinnedProviderName = useCallback(
    (
      providerNameSnapshot: string | null,
      providerTypeSnapshot: string | null,
      providerSource: string,
    ) => {
      if (providerNameSnapshot) return providerNameSnapshot;
      if (providerTypeSnapshot) return providerTypeSnapshot;
      return providerSource === 'env' ? t('agents.providersEnvOrigin') : '-';
    },
    [t],
  );

  const sessionUnavailableState = useMemo(() => {
    if (!detail) return null;

    if (detail.isAgentAvailable === false) {
      const agentLabel = detail.agentDisplayName ?? detail.agentName;
      let description: string;
      if (detail.agentUnavailableCode === 'AGENT_DEFINITION_DELETED') {
        description = t('agents.sessionAgentDeletedDesc', { agent: agentLabel });
      } else if (detail.agentUnavailableCode === 'AGENT_DEFINITION_FORBIDDEN') {
        description = t('agents.sessionAgentForbiddenDesc', { agent: agentLabel });
      } else {
        description = t('agents.sessionAgentDisabledDesc', { agent: agentLabel });
      }
      return {
        title: t('agents.sessionAgentUnavailableTitle'),
        description,
        placeholder: t('agents.inputAgentReadOnlyPlaceholder'),
      };
    }

    if (!detail.isProviderAvailable) {
      const providerLabel = formatPinnedProviderName(
        detail.providerNameSnapshot,
        detail.providerTypeSnapshot,
        detail.providerSource,
      );
      const modelLabel = detail.modelSnapshot ?? '-';

      let description: string;
      if (detail.providerUnavailableCode === 'AGENT_SESSION_PROVIDER_DELETED') {
        description = t('agents.sessionProviderDeletedDesc', {
          provider: providerLabel,
          model: modelLabel,
        });
      } else if (detail.providerUnavailableCode === 'AGENT_SESSION_PROVIDER_DISABLED') {
        description = t('agents.sessionProviderDisabledDesc', {
          provider: providerLabel,
          model: modelLabel,
        });
      } else {
        description = t('agents.sessionProviderOtherUnavailableDesc', {
          provider: providerLabel,
          model: modelLabel,
        });
      }
      return {
        title: t('agents.sessionProviderUnavailableTitle'),
        description,
        placeholder: t('agents.inputReadOnlyPlaceholder'),
      };
    }

    return null;
  }, [detail, formatPinnedProviderName, t]);

  const handleRefreshAll = useCallback(() => {
    void qc.invalidateQueries({ queryKey: agentsKeys.catalog });
    void qc.invalidateQueries({ queryKey: agentsKeys.sessions });
    if (activeSessionId) {
      void qc.invalidateQueries({ queryKey: agentsKeys.sessionDetail(activeSessionId) });
    }
  }, [activeSessionId, qc]);

  return (
    <div className="agent-wb">
      <AssistantRuntimeProvider runtime={runtime}>
        <div className={`agent-wb-shell${sidebarCollapsed ? ' is-sidebar-collapsed' : ''}`}>
          <AgentSessionSidebar
            catalog={catalog}
            sessions={sessions}
            loading={sessionsQuery.isLoading}
            activeSessionId={activeSessionId}
            isStreaming={isStreaming}
            canCreateSession={canCreateNewSession}
            creatingSession={createSessionMutation.isPending}
            onSelectSession={handleSelectSession}
            onNewSession={handleOpenNewSession}
            onRenameSession={(session) => {
              setRenameTarget(session);
              setRenameValue(session.title);
            }}
            onDeleteSession={handleDeleteSession}
            onOpenUsage={() => setUsageDrawerOpen(true)}
            onOpenTools={() => setToolsDrawerOpen(true)}
            onRefresh={handleRefreshAll}
            onCollapseSidebar={() => setSidebarCollapsed(true)}
            formatPinnedProviderName={formatPinnedProviderName}
          />

          <section className="agent-wb-main">
            <AgentContextBar
              detail={detail}
              agentDisplayName={activeAgent?.displayName ?? detail?.agentDisplayName ?? detail?.agentName}
              todos={visibleTodos}
              todosExpanded={todosExpanded}
              onToggleTodos={handleToggleTodos}
              onOpenMemories={() => setMemoriesDrawerOpen(true)}
              onOpenSearch={() => setSearchOpen((prev) => !prev)}
              sidebarCollapsed={sidebarCollapsed}
              onExpandSidebar={() => setSidebarCollapsed(false)}
              formatPinnedProviderName={formatPinnedProviderName}
            />

            <AgentThreadView
              sessionId={activeSessionId}
              loadingMessages={isLoadingSession}
              isStreaming={isStreaming}
              isReadOnly={isActiveSessionReadOnly}
              readOnlyTitle={sessionUnavailableState?.title ?? null}
              readOnlyDescription={sessionUnavailableState?.description ?? null}
              readOnlyPlaceholder={sessionUnavailableState?.placeholder ?? null}
              canCreateNewSession={canCreateNewSession}
              availableAgents={availableAgents}
              availableSkills={catalog?.availableSkills ?? undefined}
              activeAgent={activeAgent}
              slashHandlers={slashHandlers}
              connectionState={connectionState}
              showDraftAgentPicker={!detail}
              showConversationMap
              searchOpen={searchOpen}
              onSearchOpenChange={setSearchOpen}
              hasEarlierMessages={hasEarlierMessages}
              branchNodes={detail?.branchNodes}
              reloadModelOptions={reloadModelOptions}
              canReload={Boolean(activeSessionId)}
              canEdit={Boolean(activeSessionId)}
              suggestedPrompts={activeAgent?.suggestedPrompts ?? []}
              todos={visibleTodos}
              todosExpanded={todosExpanded}
              onToggleTodos={handleToggleTodos}
              pendingApprovals={visiblePendingApprovals}
              pendingFiles={pendingFiles}
              agentMode={effectiveAgentMode}
              modeSwitching={switchModeMutation.isPending}
              onToggleAgentMode={handleToggleAgentMode}
              modelSwitcher={
                detail || enabledProviders.length > 0
                  ? {
                      providers: enabledProviders,
                      selectedProviderId: detail
                        ? detail.providerId
                        : (effectiveDraftProvider?.id ?? null),
                      selectedModel: detail ? detail.modelSnapshot : effectiveDraftModel,
                      fallbackProviderName: detail
                        ? formatPinnedProviderName(
                            detail.providerNameSnapshot,
                            detail.providerTypeSnapshot,
                            detail.providerSource,
                          )
                        : (effectiveDraftProvider?.name ?? null),
                      isProviderAvailable: detail
                        ? detail.isProviderAvailable
                        : enabledProviders.length > 0,
                      disabled: isStreaming || switchModelMutation.isPending || isAgentUnavailable,
                      switching: switchModelMutation.isPending,
                      blockedByApproval: Boolean(detail && visiblePendingApprovals.length > 0),
                      endpointHost: detail?.endpointHostSnapshot ?? effectiveDraftProvider?.endpointHost,
                      reasoningEffort,
                      onReasoningEffortChange: setReasoningEffortOverride,
                      onSelect: handleSelectModel,
                    }
                  : undefined
              }
              onPendingFilesChange={setPendingFiles}
              onSelectDraftAgent={handleSelectDraftAgent}
              onSendSuggestion={(prompt) => {
                void sendMessage(prompt, false);
              }}
              onContinueStoppedRun={handleContinueStoppedRun}
              onContinueTruncatedRun={handleContinueTruncatedRun}
              onOpenMemories={() => setMemoriesDrawerOpen(true)}
              onSwitchBranch={handleSwitchBranch}
              onReloadWithModel={handleReloadWithModel}
              onSubmitFeedback={handleSubmitFeedback}
              onClearFeedback={handleClearFeedback}
              onApprovalDecision={(reqId, approved, reason) => {
                void handleApprovalDecision(reqId, approved, reason);
              }}
              onBatchApprovalDecision={(decisions) => {
                void handleBatchApprovalDecision(decisions);
              }}
              onOpenNewSession={handleOpenNewSession}
            />
          </section>
        </div>
      </AssistantRuntimeProvider>

      <AgentToolsDrawer
        open={toolsDrawerOpen}
        tools={activeAgent?.availableTools ?? []}
        onClose={() => setToolsDrawerOpen(false)}
      />

      <AgentUsageDrawer
        open={usageDrawerOpen}
        canViewAll={canManageProviders}
        onClose={() => setUsageDrawerOpen(false)}
      />

      <AgentMemoriesDrawer
        open={memoriesDrawerOpen}
        onClose={() => setMemoriesDrawerOpen(false)}
      />

      <Modal
        title={t('agents.newSessionModalTitle')}
        open={createModalOpen}
        okText={t('agents.actionCreateConfirm')}
        cancelText={t('agents.actionCancel')}
        confirmLoading={createSessionMutation.isPending}
        okButtonProps={{ disabled: !selectedModalProvider || !newSessionModel }}
        onCancel={() => setCreateModalOpen(false)}
        onOk={() => {
          if (!selectedModalProvider || !newSessionModel) return;
          createSessionMutation.mutate({
            agentName: newSessionAgentName ?? availableAgents[0]?.name,
            providerId: selectedModalProvider.id,
            model: newSessionModel,
            title: newSessionTitle.trim() || null,
          });
        }}
      >
        <Space orientation="vertical" size="middle" style={{ width: '100%' }}>
          <Alert type="info" showIcon icon={<LockOutlined />} title={t('agents.newSessionPinNotice')} />
          <Form layout="vertical">
            {availableAgents.length > 1 && (
              <Form.Item label={t('agents.newSessionRoleLabel')} required>
                <Select
                  data-testid="new-session-role-select"
                  value={newSessionAgentName ?? availableAgents[0]?.name}
                  options={availableAgents.map((agent) => ({
                    value: agent.name,
                    label: agent.displayName,
                  }))}
                  onChange={(val) => {
                    setNewSessionAgentName(val);
                    const picked = availableAgents.find((a) => a.name === val);
                    if (picked?.defaultProviderId) {
                      const matchedProvider = enabledProviders.find((p) => p.id === picked.defaultProviderId);
                      if (matchedProvider) {
                        setNewSessionProviderId(matchedProvider.id);
                        setNewSessionModel(
                          picked.defaultModel && matchedProvider.models.includes(picked.defaultModel)
                            ? picked.defaultModel
                            : (matchedProvider.defaultModel ?? matchedProvider.models[0]),
                        );
                      }
                    }
                  }}
                />
              </Form.Item>
            )}
            <Form.Item label={t('agents.newSessionProviderLabel')} required>
              <Select
                data-testid="new-session-provider-select"
                value={selectedModalProvider?.id}
                placeholder={t('agents.newSessionProviderPlaceholder')}
                options={enabledProviders.map((p) => ({
                  value: p.id,
                  label: p.isDefault
                    ? `${p.name} (${t('agents.providersDefaultTag')})`
                    : p.name,
                }))}
                onChange={(providerId) => {
                  setNewSessionProviderId(providerId);
                  const found = enabledProviders.find((p) => p.id === providerId);
                  setNewSessionModel(found?.defaultModel ?? found?.models[0]);
                }}
              />
            </Form.Item>
            <Form.Item label={t('agents.newSessionModelLabel')} required>
              <Select
                data-testid="new-session-model-select"
                value={newSessionModel}
                placeholder={t('agents.newSessionModelPlaceholder')}
                options={(selectedModalProvider?.models ?? []).map((m) => ({
                  value: m,
                  label: m,
                }))}
                onChange={(model) => setNewSessionModel(model)}
              />
            </Form.Item>
            <Form.Item label={t('agents.newSessionTitleLabel')}>
              <Input
                value={newSessionTitle}
                onChange={(e) => setNewSessionTitle(e.target.value)}
                maxLength={200}
                placeholder={t('agents.newSessionTitlePlaceholder')}
              />
            </Form.Item>
          </Form>
        </Space>
      </Modal>

      <Modal
        title={t('agents.sessionRenameTitle')}
        open={Boolean(renameTarget)}
        okText={t('agents.actionSaveTitle')}
        cancelText={t('agents.actionCancel')}
        confirmLoading={renameSessionMutation.isPending}
        onCancel={() => {
          setRenameTarget(null);
          setRenameValue('');
        }}
        onOk={() => {
          if (!renameTarget || !renameValue.trim()) return;
          renameSessionMutation.mutate({
            id: renameTarget.id,
            title: renameValue.trim(),
            rowVersion: renameTarget.rowVersion,
          });
        }}
      >
        <Input
          value={renameValue}
          onChange={(e) => setRenameValue(e.target.value)}
          maxLength={200}
          placeholder={t('agents.sessionRenamePlaceholder')}
        />
      </Modal>
    </div>
  );
};

export default AgentWorkbenchPage;
