import React, { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { AssistantRuntimeProvider } from '@assistant-ui/react';
import {
  App as AntdApp,
  Button,
  Drawer,
  Dropdown,
  Select,
  Space,
  Tooltip,
  type MenuProps,
} from 'antd';
import {
  BookOutlined,
  ExpandOutlined,
  HistoryOutlined,
  OrderedListOutlined,
  PlusOutlined,
  RobotOutlined,
  SearchOutlined,
  SendOutlined,
  ThunderboltOutlined,
} from '@ant-design/icons';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useLocation, useNavigate } from 'react-router-dom';
import { ApiError } from '@/api/client';
import { findFeatureRoute, getRouteAgentActions } from '@/app/router/features';
import { useAgentCopilot } from '@/shared/agent/context';
import { hasTranslation, useI18n } from '@/shared/i18n';
import { matchRoutePattern, normalizePath } from '@/shared/utils/navigation';
import { agentsApi } from '../api';
import { agentsKeys } from '../api/queryKeys';
import { useAgentSessionStream } from '../hooks/useAgentSessionStream';
import { useAgentSessionActions } from '../hooks/useAgentSessionActions';
import { useEnterpriseAgentRuntime } from '../runtime/useEnterpriseAgentRuntime';
import { exportConversationAsMarkdown } from '../utils/exportConversation';
import type { AgentSlashCommandHandlers } from './AgentComposerTriggers';
import { AgentThreadView } from './AgentThreadView';
import { AgentMemoriesDrawer } from './AgentMemoriesDrawer';
import type { AgentModelSwitcherProps } from './AgentModelSwitcher';
import '../styles/workbench.css';
import type {
  AgentApprovalDecisionItem,
  AgentCatalogItemDto,
  AgentOperatingMode,
  AgentPageContextDto,
  AgentReasoningEffort,
  SubmitAgentApprovalInput,
} from '../types';

interface CopilotQuickActionItem {
  code: string;
  label: string;
  defaultAgentSlug: string | null;
  prompt: string;
  autoSend: boolean;
}

export const AgentCopilotDrawer: React.FC = () => {
  const { t, locale } = useI18n();
  const { message } = AntdApp.useApp();
  const location = useLocation();
  const navigate = useNavigate();
  const qc = useQueryClient();
  const copilot = useAgentCopilot();

  const isOpen = Boolean(copilot?.open);
  const registeredContext = copilot?.pageContext ?? null;
  const pendingRequest = copilot?.pendingRequest ?? null;
  const closeCopilot = copilot?.closeCopilot;
  const consumePendingRequest = copilot?.consumePendingRequest;

  const [activeSessionId, setActiveSessionId] = useState<string | null>(null);
  const [selectedAgentOverride, setSelectedAgentOverride] = useState<string | null>(null);
  const [draftProviderId, setDraftProviderId] = useState<string | null>(null);
  const [draftModel, setDraftModel] = useState<string | null>(null);
  const [draftAgentMode, setDraftAgentMode] = useState<AgentOperatingMode>('execute');
  const [reasoningEffort, setReasoningEffort] = useState<AgentReasoningEffort>('auto');
  const [pendingFiles, setPendingFiles] = useState<File[]>([]);
  const [todoToggleOverrides, setTodoToggleOverrides] = useState<Record<string, boolean>>({});
  const [memoriesOpen, setMemoriesOpen] = useState(false);
  const [searchOpen, setSearchOpen] = useState(false);

  const autoSentRequestRef = useRef<unknown>(null);

  const catalogQuery = useQuery({
    queryKey: agentsKeys.catalog,
    queryFn: ({ signal }) => agentsApi.getCatalog(signal),
    enabled: isOpen,
  });

  const sessionsQuery = useQuery({
    queryKey: agentsKeys.sessions,
    queryFn: ({ signal }) => agentsApi.listSessions(signal).catch(() => []),
    enabled: isOpen,
    retry: false,
  });

  const detailQuery = useQuery({
    queryKey: agentsKeys.sessionDetail(activeSessionId ?? ''),
    queryFn: ({ signal }) => agentsApi.getSession(activeSessionId!, signal),
    enabled: isOpen && Boolean(activeSessionId),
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
    detachStream,
    injectActiveRunMessage,
    clearTransientOverlays,
  } = useAgentSessionStream({
    activeSessionId,
    enabled: isOpen,
  });

  const catalog = catalogQuery.data;
  const activeDetail = activeSessionId ? detailQuery.data ?? null : null;
  const effectiveAgentMode: AgentOperatingMode = activeDetail
    ? (activeDetail.agentMode === 'plan' ? 'plan' : 'execute')
    : draftAgentMode;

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

  const handleSwitchAgentMode = useCallback(
    (nextMode: AgentOperatingMode) => {
      if (nextMode === effectiveAgentMode) return;
      if (activeDetail) {
        switchModeMutation.mutate({
          id: activeDetail.id,
          mode: nextMode,
          rowVersion: activeDetail.rowVersion,
        });
        return;
      }
      setDraftAgentMode(nextMode);
    },
    [activeDetail, effectiveAgentMode, switchModeMutation],
  );

  const handleToggleAgentMode = useCallback(() => {
    handleSwitchAgentMode(effectiveAgentMode === 'plan' ? 'execute' : 'plan');
  }, [effectiveAgentMode, handleSwitchAgentMode]);

  const matchedFeatureRoute = useMemo(
    () => findFeatureRoute(location.pathname),
    [location.pathname],
  );
  const routeModuleKey = registeredContext?.moduleKey ?? matchedFeatureRoute?.meta?.moduleKey ?? null;

  const effectivePageContext = useMemo<AgentPageContextDto>(
    () => ({
      moduleKey: routeModuleKey,
      routePath: registeredContext?.routePath ?? location.pathname,
      entityType: registeredContext?.entityType ?? null,
      entityId: registeredContext?.entityId ?? null,
      titleHint: registeredContext?.title ?? null,
    }),
    [
      location.pathname,
      registeredContext?.entityId,
      registeredContext?.entityType,
      registeredContext?.routePath,
      registeredContext?.title,
      routeModuleKey,
    ],
  );

  const availableAgents = useMemo(() => catalog?.agents ?? [], [catalog]);
  const routeDefaultAgentSlug = routeModuleKey
    ? catalog?.modulePolicies?.[routeModuleKey]?.defaultAgentSlug ?? null
    : null;

  const effectiveAgentSlug = useMemo(() => {
    if (activeDetail?.agentName) {
      return activeDetail.agentName;
    }
    const candidates = [
      selectedAgentOverride,
      pendingRequest?.agentSlug ?? null,
      routeDefaultAgentSlug,
      availableAgents[0]?.name ?? null,
    ];
    for (const candidate of candidates) {
      if (candidate && availableAgents.some((a) => a.name === candidate)) {
        return candidate;
      }
    }
    return availableAgents[0]?.name ?? null;
  }, [
    activeDetail,
    availableAgents,
    pendingRequest,
    routeDefaultAgentSlug,
    selectedAgentOverride,
  ]);

  const activeAgent = useMemo<AgentCatalogItemDto | undefined>(
    () => availableAgents.find((a) => a.name === effectiveAgentSlug) ?? availableAgents[0],
    [availableAgents, effectiveAgentSlug],
  );

  const quickActions = useMemo<CopilotQuickActionItem[]>(() => {
    const normPath = normalizePath(location.pathname);
    const seen = new Set<string>();
    const items: CopilotQuickActionItem[] = [];

    for (const action of catalog?.quickActions ?? []) {
      const pattern = action.targetRoutePattern;
      if (
        normalizePath(pattern) === normPath
        || matchRoutePattern(pattern, normPath)
      ) {
        if (!seen.has(action.code)) {
          seen.add(action.code);
          items.push({
            code: action.code,
            label: hasTranslation(action.titleKey) ? t(action.titleKey) : action.titleKey,
            defaultAgentSlug: action.defaultAgentSlug,
            prompt: action.promptTemplate,
            autoSend: action.autoSend,
          });
        }
      }
    }

    for (const action of getRouteAgentActions(location.pathname)) {
      if (!seen.has(action.code)) {
        seen.add(action.code);
        items.push({
          code: action.code,
          label: hasTranslation(action.titleKey) ? t(action.titleKey) : action.titleKey,
          defaultAgentSlug: action.defaultAgentSlug ?? null,
          prompt: action.prompt,
          autoSend: Boolean(action.autoSend),
        });
      }
    }

    return items;
  }, [catalog, location.pathname, t]);

  const switchModelMutation = useMutation({
    mutationFn: (payload: { id: string; providerId: string | null; model: string; rowVersion: string }) =>
      agentsApi.switchSessionModel(payload.id, {
        providerId: payload.providerId,
        model: payload.model,
        rowVersion: payload.rowVersion,
      }),
    onSuccess: async (updated) => {
      qc.setQueryData(agentsKeys.sessionDetail(updated.id), updated);
      await qc.invalidateQueries({ queryKey: agentsKeys.sessions, exact: true });
    },
    onError: (err) => {
      message.error(err instanceof ApiError ? err.localizedMessage : t('agents.loadError'));
    },
  });

  const selectedProvider = useMemo(() => {
    const providers = catalog?.providers ?? [];
    const targetId =
      activeDetail?.providerId
      ?? draftProviderId
      ?? activeAgent?.defaultProviderId
      ?? catalog?.defaultProviderId
      ?? providers[0]?.id
      ?? null;
    return providers.find((p) => p.id === targetId) ?? providers[0] ?? null;
  }, [activeAgent, activeDetail, catalog, draftProviderId]);

  const effectiveModel =
    activeDetail?.modelSnapshot
    ?? draftModel
    ?? activeAgent?.defaultModel
    ?? selectedProvider?.defaultModel
    ?? catalog?.model
    ?? null;

  const sendMessage = useCallback(
    async (rawText: string, overrideAgentSlug?: string | null) => {
      const trimmed = rawText.trim();
      if (!trimmed || isStreaming) return;
      if (!catalog?.enabled || !catalog.isConfigured) {
        message.warning(t('agents.copilotNotConfigured'));
        return;
      }

      const targetAgentSlug = overrideAgentSlug ?? effectiveAgentSlug ?? undefined;
      const shouldStartFresh =
        !activeSessionId
        || (overrideAgentSlug && activeDetail && activeDetail.agentName !== overrideAgentSlug);

      const filesToSend = pendingFiles;
      setPendingFiles([]);
      let rowVersion = shouldStartFresh ? null : activeDetail?.rowVersion ?? null;

      await executeStreamTurn({
        optimisticUserText: trimmed,
        files: filesToSend,
        prepareSession: async () => {
          const existingId = shouldStartFresh ? null : activeSessionId;
          if (existingId) {
            return { sessionId: existingId };
          }
          const created = await agentsApi.createSession({
            agentName: targetAgentSlug,
            providerId: draftProviderId ?? selectedProvider?.id ?? null,
            model: draftModel ?? effectiveModel ?? null,
          });
          rowVersion = created.rowVersion;
          setActiveSessionId(created.id);
          qc.setQueryData(agentsKeys.sessionDetail(created.id), created);
          await qc.invalidateQueries({ queryKey: agentsKeys.sessions, exact: true });
          return { sessionId: created.id };
        },
        startRun: (sessionId, signal) => {
          const effortPayload = reasoningEffort === 'auto' ? null : reasoningEffort;
          const modePayload = !activeDetail && draftAgentMode !== 'execute' ? draftAgentMode : undefined;
          if (filesToSend.length > 0) {
            return agentsApi.startSessionRunWithAttachments(
              sessionId,
              {
                message: trimmed,
                rowVersion,
                reasoningEffort: effortPayload,
                pageContext: effectivePageContext,
                ...(modePayload ? { agentMode: modePayload } : {}),
                files: filesToSend,
              },
              signal,
            );
          }
          return agentsApi.startSessionRun(sessionId, {
            message: trimmed,
            rowVersion,
            reasoningEffort: effortPayload,
            pageContext: effectivePageContext,
            ...(modePayload ? { agentMode: modePayload } : {}),
          });
        },
      });
    },
    [
      activeDetail,
      activeSessionId,
      catalog,
      draftAgentMode,
      draftModel,
      draftProviderId,
      effectiveAgentSlug,
      effectiveModel,
      effectivePageContext,
      executeStreamTurn,
      isStreaming,
      message,
      pendingFiles,
      qc,
      reasoningEffort,
      selectedProvider,
      t,
    ],
  );

  // Auto-send when a caller explicitly passed `{ autoSend: true, prompt }`
  useEffect(() => {
    if (!isOpen || !pendingRequest?.autoSend || !pendingRequest.prompt || !catalog?.isConfigured) {
      return;
    }
    if (autoSentRequestRef.current === pendingRequest) {
      return;
    }
    autoSentRequestRef.current = pendingRequest;
    const promptToSend = pendingRequest.prompt;
    const agentSlugToUse = pendingRequest.agentSlug ?? null;
    let cancelled = false;
    void Promise.resolve().then(async () => {
      if (cancelled) return;
      consumePendingRequest?.();
      await sendMessage(promptToSend, agentSlugToUse);
    });
    return () => {
      cancelled = true;
    };
  }, [catalog?.isConfigured, consumePendingRequest, isOpen, pendingRequest, sendMessage]);

  const submitApprovalRun = useCallback(
    async (payload: SubmitAgentApprovalInput) => {
      if (!activeSessionId || isStreaming) return;
      await executeStreamTurn({
        startRun: (sessionId) =>
          agentsApi.startApprovalRun(sessionId, {
            ...payload,
            rowVersion: activeDetail?.rowVersion ?? null,
            reasoningEffort: reasoningEffort === 'auto' ? null : reasoningEffort,
          }),
      });
    },
    [activeDetail?.rowVersion, activeSessionId, executeStreamTurn, isStreaming, reasoningEffort],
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

  const handleNewChat = useCallback(() => {
    if (isStreaming) return;
    setActiveSessionId(null);
    setPendingFiles([]);
    clearTransientOverlays();
  }, [clearTransientOverlays, isStreaming]);

  const isReadOnly =
    !catalog?.enabled
    || !catalog?.isConfigured
    || (activeDetail ? activeDetail.isProviderAvailable === false || activeDetail.isAgentAvailable === false : false);

  const pendingApprovals = useMemo(
    () => (streamingApprovals.length > 0 ? streamingApprovals : activeDetail?.pendingApprovals ?? []),
    [activeDetail, streamingApprovals],
  );
  const effectiveTodos = useMemo(
    () => streamingTodos ?? activeDetail?.todos ?? [],
    [activeDetail, streamingTodos],
  );
  const todoSessionKey = activeSessionId ?? '__draft__';
  const hasIncompleteTodo = effectiveTodos.some((item) => !item.isComplete);
  const todosExpanded = todoToggleOverrides[todoSessionKey] ?? hasIncompleteTodo;
  const completedTodos = effectiveTodos.filter((item) => item.isComplete).length;

  const handleToggleTodos = useCallback(() => {
    setTodoToggleOverrides((prev) => ({
      ...prev,
      [todoSessionKey]: !(prev[todoSessionKey] ?? hasIncompleteTodo),
    }));
  }, [hasIncompleteTodo, todoSessionKey]);

  const setCopilotLiveStatus = copilot?.setLiveStatus;
  const otherPendingApprovalsCount = useMemo(
    () =>
      (sessionsQuery.data ?? []).filter(
        (s) => s.hasPendingApproval && s.id !== activeSessionId,
      ).length,
    [activeSessionId, sessionsQuery.data],
  );

  useEffect(() => {
    setCopilotLiveStatus?.({
      hasActiveRun: isStreaming,
      pendingApprovalCount: pendingApprovals.length + otherPendingApprovalsCount,
    });
  }, [isStreaming, otherPendingApprovalsCount, pendingApprovals.length, setCopilotLiveStatus]);

  const recentSessionMenuItems = useMemo<MenuProps['items']>(() => {
    const recent = (sessionsQuery.data ?? []).slice(0, 10);
    if (recent.length === 0) {
      return [
        {
          key: 'empty',
          label: t('agents.copilotRecentEmpty'),
          disabled: true,
        },
      ];
    }
    return recent.map((item) => ({
      key: item.id,
      label: (
        <Space size={6}>
          <span style={{ maxWidth: 220, overflow: 'hidden', textOverflow: 'ellipsis', whiteSpace: 'nowrap', display: 'inline-block' }}>
            {item.title}
          </span>
          {item.hasPendingApproval && (
            <span className="aui-mini-badge">{t('agents.sessionPendingApprovalTag')}</span>
          )}
        </Space>
      ),
      onClick: () => {
        if (!isStreaming) {
          setActiveSessionId(item.id);
        }
      },
    }));
  }, [isStreaming, sessionsQuery.data, t]);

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
    detail: activeDetail,
    isStreaming,
    isReadOnly,
    reasoningEffort,
    providers: catalog?.providers ?? [],
    executeStreamTurn,
  });

  const followUpSuggestions = useMemo(
    () => liveSuggestions ?? activeDetail?.followUpSuggestions ?? [],
    [activeDetail?.followUpSuggestions, liveSuggestions],
  );

  const { runtime } = useEnterpriseAgentRuntime({
    activeSessionId,
    activeRunId,
    sessions: [],
    persistedMessages: allPersistedMessages,
    followUpSuggestions,
    hasEarlier: hasEarlierMessages,
    onLoadEarlier: handleLoadEarlier,
    isLoadingSession: Boolean(activeSessionId) && detailQuery.isLoading,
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
    streamingGuardrail,
    cancelledTurn,
    timingByMessageId,
    guardrailByMessageId,
    speechLanguage: locale,
    onSelectSession: setActiveSessionId,
    onNewSession: handleNewChat,
    onDeleteSession: () => undefined,
    onSendMessage: (text) => sendMessage(text),
    onReloadMessage: handleReloadMessage,
    onEditMessage: handleEditMessage,
    onSubmitFeedback: handleRuntimeFeedback,
    onSteerMessage: injectActiveRunMessage,
    onCancelRun: cancelRun,
  });

  const slashHandlers = useMemo<AgentSlashCommandHandlers>(
    () => ({
      onSwitchMode: handleSwitchAgentMode,
      onNewSession: handleNewChat,
      onOpenMemories: () => setMemoriesOpen(true),
      onExportConversation: () => {
        const exported = exportConversationAsMarkdown(
          activeDetail?.title ?? activeAgent?.displayName ?? 'Copilot Conversation',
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
      activeDetail?.title,
      allPersistedMessages,
      handleNewChat,
      handleSwitchAgentMode,
      message,
      runtime,
      t,
    ],
  );

  const handleContinueStoppedRun = useCallback(() => {
    void sendMessage(t('agents.stoppedRunContinuePrompt'));
  }, [sendMessage, t]);

  const modelSwitcherProps = useMemo<AgentModelSwitcherProps | undefined>(() => {
    if (!catalog) return undefined;
    return {
      providers: catalog.providers,
      selectedProviderId: selectedProvider?.id ?? null,
      selectedModel: effectiveModel,
      fallbackProviderName: activeDetail?.providerNameSnapshot ?? catalog.defaultProviderName,
      isProviderAvailable: activeDetail ? activeDetail.isProviderAvailable : catalog.isConfigured,
      disabled: isStreaming || !catalog.isConfigured,
      switching: switchModelMutation.isPending,
      blockedByApproval: pendingApprovals.length > 0,
      endpointHost: activeDetail?.endpointHostSnapshot ?? selectedProvider?.endpointHost ?? catalog.endpointHost,
      reasoningEffort,
      onReasoningEffortChange: setReasoningEffort,
      onSelect: (providerId: string, model: string) => {
        if (activeSessionId && activeDetail) {
          switchModelMutation.mutate({
            id: activeSessionId,
            providerId,
            model,
            rowVersion: activeDetail.rowVersion,
          });
        } else {
          setDraftProviderId(providerId);
          setDraftModel(model);
        }
      },
    };
  }, [
    activeDetail,
    activeSessionId,
    catalog,
    effectiveModel,
    isStreaming,
    pendingApprovals.length,
    reasoningEffort,
    selectedProvider,
    switchModelMutation,
  ]);

  const handleOpenFullWorkbench = () => {
    // Detach local SSE reader only; keep any in-flight background run alive for the full workbench to resume.
    detachStream();
    closeCopilot?.();
    const params = new URLSearchParams();
    if (activeSessionId) {
      params.set('sessionId', activeSessionId);
    } else if (effectiveAgentSlug) {
      params.set('agent', effectiveAgentSlug);
    }
    const qs = params.toString();
    navigate(qs ? `/agents?${qs}` : '/agents');
  };

  const localizedModuleName = routeModuleKey
    ? (hasTranslation(`modules.name.${routeModuleKey}`) ? t(`modules.name.${routeModuleKey}`) : routeModuleKey)
    : null;

  const contextLabel = effectivePageContext.titleHint
    ?? (effectivePageContext.entityType && effectivePageContext.entityId
      ? `${effectivePageContext.entityType} · ${effectivePageContext.entityId.slice(0, 8)}`
      : localizedModuleName ?? location.pathname);

  const hasEntityContext = Boolean(effectivePageContext.entityId);

  return (
    <Drawer
      open={isOpen}
      onClose={() => closeCopilot?.()}
      size={560}
      className="agent-copilot-drawer"
      styles={{
        body: { padding: 0, display: 'flex', flexDirection: 'column', overflow: 'hidden' },
      }}
      title={
        <Space size={8}>
          <RobotOutlined />
          <span>{t('agents.copilotTitle')}</span>
        </Space>
      }
      extra={
        <Space size={4}>
          <Dropdown
            trigger={['click']}
            disabled={isStreaming}
            menu={{
              items: recentSessionMenuItems,
              selectedKeys: activeSessionId ? [activeSessionId] : [],
            }}
          >
            <Tooltip title={t('agents.copilotRecentSessions')}>
              <Button
                size="small"
                type="text"
                icon={<HistoryOutlined />}
                disabled={isStreaming}
                aria-label={t('agents.copilotRecentSessions')}
                data-testid="copilot-recent-sessions-btn"
              />
            </Tooltip>
          </Dropdown>
          <Tooltip title={t('agents.searchOpenBtn')}>
            <Button
              size="small"
              type="text"
              icon={<SearchOutlined />}
              aria-label={t('agents.searchOpenBtn')}
              data-testid="copilot-search-btn"
              onClick={() => setSearchOpen((prev) => !prev)}
            />
          </Tooltip>
          <Tooltip title={t('agents.memoriesActionOpen')}>
            <Button
              size="small"
              type="text"
              icon={<BookOutlined />}
              data-testid="copilot-memories-btn"
              onClick={() => setMemoriesOpen(true)}
            />
          </Tooltip>
          <Tooltip title={t('agents.copilotNewChat')}>
            <Button
              size="small"
              type="text"
              icon={<PlusOutlined />}
              disabled={isStreaming}
              data-testid="copilot-new-chat-btn"
              onClick={handleNewChat}
            />
          </Tooltip>
          <Tooltip title={t('agents.copilotOpenWorkbench')}>
            <Button
              size="small"
              type="text"
              icon={<ExpandOutlined />}
              data-testid="copilot-open-workbench-btn"
              onClick={handleOpenFullWorkbench}
            />
          </Tooltip>
        </Space>
      }
    >
      <div
        className="agent-wb agent-copilot"
        data-testid="agent-copilot-drawer"
      >
        <div
          className="agent-copilot-topbar"
          data-testid="copilot-context-bar"
        >
          <div className="agent-copilot-topbar-row">
            <Tooltip title={t('agents.copilotContextPrefix', { target: contextLabel })}>
              <span
                className={`agent-copilot-ctx-pill${hasEntityContext ? ' has-entity' : ''}`}
                data-testid="copilot-context-pill"
              >
                <span className="agent-copilot-ctx-dot" aria-hidden="true" />
                <span className="agent-copilot-ctx-text">
                  {t('agents.copilotContextPrefix', { target: contextLabel })}
                </span>
              </span>
            </Tooltip>
            <Space size={6} style={{ flexShrink: 0 }}>
              {effectiveTodos.length > 0 && (
                <button
                  type="button"
                  className="agent-wb-meta-pill is-clickable"
                  aria-expanded={todosExpanded}
                  data-testid="copilot-todo-toggle-btn"
                  onClick={handleToggleTodos}
                >
                  <OrderedListOutlined />
                  <span>
                    {t('agents.todosCompactBadge', {
                      completed: completedTodos,
                      total: effectiveTodos.length,
                    })}
                  </span>
                </button>
              )}
              {availableAgents.length > 0 && (
                <Select
                  size="small"
                  variant="filled"
                  value={effectiveAgentSlug ?? undefined}
                  disabled={isStreaming}
                  className="agent-copilot-agent-select"
                  data-testid="copilot-agent-select"
                  options={availableAgents.map((a) => ({
                    value: a.name,
                    label: a.displayName,
                  }))}
                  onChange={(val) => {
                    setSelectedAgentOverride(val);
                    if (activeDetail && activeDetail.agentName !== val) {
                      setActiveSessionId(null);
                    }
                  }}
                />
              )}
            </Space>
          </div>

          {quickActions.length > 0 && (
            <div
              className="agent-copilot-quick-row"
              data-testid="copilot-quick-actions"
            >
              {quickActions.map((action) => (
                <button
                  key={action.code}
                  type="button"
                  className="agent-copilot-quick-chip"
                  disabled={isStreaming || isReadOnly}
                  data-testid={`copilot-quick-action-${action.code}`}
                  onClick={() => {
                    void sendMessage(action.prompt, action.defaultAgentSlug);
                  }}
                >
                  <ThunderboltOutlined style={{ fontSize: 11, color: 'var(--aui-fg-muted)' }} />
                  <span>{action.label}</span>
                </button>
              ))}
            </div>
          )}

          {pendingRequest?.prompt && !pendingRequest.autoSend && (
            <div
              className="agent-copilot-pending-card"
              data-testid="copilot-pending-prompt"
            >
              <Tooltip title={pendingRequest.prompt}>
                <span className="agent-copilot-pending-text">{pendingRequest.prompt}</span>
              </Tooltip>
              <Space size={4} style={{ flexShrink: 0 }}>
                <Button
                  size="small"
                  type="primary"
                  icon={<SendOutlined />}
                  disabled={isStreaming || isReadOnly}
                  data-testid="copilot-send-pending-btn"
                  onClick={() => {
                    const prompt = pendingRequest.prompt!;
                    const slug = pendingRequest.agentSlug ?? null;
                    consumePendingRequest?.();
                    void sendMessage(prompt, slug);
                  }}
                >
                  {t('agents.actionSend')}
                </Button>
                <Button
                  size="small"
                  type="text"
                  onClick={() => consumePendingRequest?.()}
                >
                  {t('common.cancel')}
                </Button>
              </Space>
            </div>
          )}
        </div>

        <div className="agent-copilot-thread-wrap">
          <AssistantRuntimeProvider runtime={runtime}>
            <AgentThreadView
              sessionId={activeSessionId}
              loadingMessages={Boolean(activeSessionId) && detailQuery.isLoading}
              isStreaming={isStreaming}
              isReadOnly={isReadOnly}
              readOnlyDescription={
                !catalog?.isConfigured ? t('agents.copilotNotConfigured') : null
              }
              canCreateNewSession={!isStreaming && Boolean(catalog?.isConfigured)}
              availableAgents={availableAgents}
              availableSkills={catalog?.availableSkills ?? undefined}
              activeAgent={activeAgent}
              pageContext={effectivePageContext}
              slashHandlers={slashHandlers}
              connectionState={connectionState}
              showDraftAgentPicker={false}
              searchOpen={searchOpen}
              onSearchOpenChange={setSearchOpen}
              hasEarlierMessages={hasEarlierMessages}
              branchNodes={activeDetail?.branchNodes}
              reloadModelOptions={reloadModelOptions}
              canReload={Boolean(activeSessionId)}
              canEdit={Boolean(activeSessionId)}
              suggestedPrompts={activeAgent?.suggestedPrompts ?? []}
              todos={effectiveTodos}
              todosExpanded={todosExpanded}
              onToggleTodos={handleToggleTodos}
              pendingApprovals={pendingApprovals}
              pendingFiles={pendingFiles}
              agentMode={effectiveAgentMode}
              modeSwitching={switchModeMutation.isPending}
              onToggleAgentMode={handleToggleAgentMode}
              modelSwitcher={modelSwitcherProps}
              onPendingFilesChange={setPendingFiles}
              onSendSuggestion={(prompt) => {
                void sendMessage(prompt);
              }}
              onContinueStoppedRun={handleContinueStoppedRun}
              onOpenMemories={() => setMemoriesOpen(true)}
              onSwitchBranch={handleSwitchBranch}
              onReloadWithModel={handleReloadWithModel}
              onSubmitFeedback={handleSubmitFeedback}
              onClearFeedback={handleClearFeedback}
              onApprovalDecision={(requestId, approved, reason) => {
                void handleApprovalDecision(requestId, approved, reason);
              }}
              onBatchApprovalDecision={(decisions) => {
                void handleBatchApprovalDecision(decisions);
              }}
              onOpenNewSession={handleNewChat}
            />
          </AssistantRuntimeProvider>
        </div>
      </div>
      {memoriesOpen ? (
        <AgentMemoriesDrawer
          open={memoriesOpen}
          defaultModuleKey={routeModuleKey}
          onClose={() => setMemoriesOpen(false)}
        />
      ) : null}
    </Drawer>
  );
};

export default AgentCopilotDrawer;
