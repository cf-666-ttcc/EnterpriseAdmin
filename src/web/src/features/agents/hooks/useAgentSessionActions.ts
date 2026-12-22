import { useCallback, useMemo, useState } from 'react';
import { App as AntdApp } from 'antd';
import { useMutation, useQueryClient } from '@tanstack/react-query';
import { ApiError } from '@/api/client';
import { useI18n } from '@/shared/i18n';
import { agentsApi } from '../api';
import { agentsKeys } from '../api/queryKeys';
import type { AgentReloadModelOption } from '../components/AgentMessageItems';
import type {
  AgentMessageDto,
  AgentProviderOptionDto,
  AgentReasoningEffort,
  AgentSessionDetailDto,
} from '../types';
import type { ExecuteStreamTurnOptions } from './useAgentSessionStream';

interface EarlierPagesState {
  sessionId: string;
  activeLeafId: string | null;
  messages: AgentMessageDto[];
  hasEarlier: boolean;
  oldestId: string | null;
}

interface UseAgentSessionActionsOptions {
  activeSessionId: string | null;
  detail: AgentSessionDetailDto | null | undefined;
  isStreaming: boolean;
  isReadOnly: boolean;
  reasoningEffort: AgentReasoningEffort;
  providers: AgentProviderOptionDto[];
  executeStreamTurn: (options: ExecuteStreamTurnOptions) => Promise<boolean>;
}

export function useAgentSessionActions({
  activeSessionId,
  detail,
  isStreaming,
  isReadOnly,
  reasoningEffort,
  providers,
  executeStreamTurn,
}: UseAgentSessionActionsOptions) {
  const { message } = AntdApp.useApp();
  const { t } = useI18n();
  const qc = useQueryClient();

  const [earlierState, setEarlierState] = useState<EarlierPagesState | null>(null);

  const activeLeafId = detail?.activeLeafMessageId ?? null;
  const activeEarlier =
    earlierState
    && earlierState.sessionId === activeSessionId
    && earlierState.activeLeafId === activeLeafId
      ? earlierState
      : null;

  const allPersistedMessages = useMemo<AgentMessageDto[]>(() => {
    const base = detail?.messages ?? [];
    if (!activeEarlier || activeEarlier.messages.length === 0) {
      return base;
    }
    const existingIds = new Set(base.map((m) => m.id));
    const prepended = activeEarlier.messages.filter((m) => !existingIds.has(m.id));
    return [...prepended, ...base];
  }, [activeEarlier, detail?.messages]);

  const hasEarlierMessages = activeEarlier
    ? activeEarlier.hasEarlier
    : Boolean(detail?.hasEarlierMessages);

  const oldestLoadedMessageId =
    activeEarlier?.oldestId
    ?? detail?.oldestLoadedMessageId
    ?? detail?.messages[0]?.id
    ?? null;

  const handleLoadEarlier = useCallback(async () => {
    if (!activeSessionId || !oldestLoadedMessageId || !hasEarlierMessages) {
      return;
    }
    try {
      const page = await agentsApi.getSessionMessages(activeSessionId, {
        beforeMessageId: oldestLoadedMessageId,
        limit: 50,
      });
      setEarlierState((prev) => {
        const sameContext =
          prev
          && prev.sessionId === activeSessionId
          && prev.activeLeafId === activeLeafId;
        const prior = sameContext ? prev.messages : [];
        const seen = new Set(prior.map((m) => m.id));
        const merged = [
          ...page.messages.filter((m) => !seen.has(m.id)),
          ...prior,
        ];
        return {
          sessionId: activeSessionId,
          activeLeafId,
          messages: merged,
          hasEarlier: page.hasEarlierMessages,
          oldestId: page.oldestLoadedMessageId ?? merged[0]?.id ?? null,
        };
      });
    } catch (err) {
      message.error(err instanceof ApiError ? err.localizedMessage : t('agents.loadError'));
    }
  }, [activeLeafId, activeSessionId, hasEarlierMessages, message, oldestLoadedMessageId, t]);

  const reloadModelOptions = useMemo<AgentReloadModelOption[]>(() => {
    const list: AgentReloadModelOption[] = [];
    for (const provider of providers) {
      for (const model of provider.models) {
        list.push({
          providerId: provider.id,
          providerName: provider.name,
          model,
        });
      }
    }
    return list;
  }, [providers]);

  const handleReloadMessage = useCallback(
    async (targetMessageId: string) => {
      if (!activeSessionId || isStreaming || isReadOnly) return;
      await executeStreamTurn({
        startRun: (sessionId) =>
          agentsApi.startReloadRun(sessionId, targetMessageId, {
            rowVersion: detail?.rowVersion ?? null,
            reasoningEffort: reasoningEffort === 'auto' ? null : reasoningEffort,
          }),
      });
    },
    [activeSessionId, detail?.rowVersion, executeStreamTurn, isReadOnly, isStreaming, reasoningEffort],
  );

  const handleReloadWithModel = useCallback(
    (targetMessageId: string, providerId: string, model: string) => {
      if (!activeSessionId || isStreaming || isReadOnly) return;
      void executeStreamTurn({
        startRun: (sessionId) =>
          agentsApi.startReloadRun(sessionId, targetMessageId, {
            rowVersion: detail?.rowVersion ?? null,
            providerId,
            model,
            reasoningEffort: reasoningEffort === 'auto' ? null : reasoningEffort,
          }),
      });
    },
    [activeSessionId, detail?.rowVersion, executeStreamTurn, isReadOnly, isStreaming, reasoningEffort],
  );

  const handleEditMessage = useCallback(
    async (targetMessageId: string, newText: string) => {
      const trimmed = newText.trim();
      if (!activeSessionId || !trimmed || isStreaming || isReadOnly) return;
      await executeStreamTurn({
        startRun: (sessionId) =>
          agentsApi.startEditRun(sessionId, targetMessageId, {
            message: trimmed,
            rowVersion: detail?.rowVersion ?? null,
            reasoningEffort: reasoningEffort === 'auto' ? null : reasoningEffort,
          }),
      });
    },
    [activeSessionId, detail?.rowVersion, executeStreamTurn, isReadOnly, isStreaming, reasoningEffort],
  );

  const switchBranchMutation = useMutation({
    mutationFn: (payload: { sessionId: string; targetMessageId: string }) =>
      agentsApi.switchActiveBranch(payload.sessionId, payload.targetMessageId),
    onSuccess: (updated) => {
      setEarlierState(null);
      qc.setQueryData(agentsKeys.sessionDetail(updated.id), updated);
    },
    onError: (err) => {
      message.error(err instanceof ApiError ? err.localizedMessage : t('agents.loadError'));
    },
  });

  const handleSwitchBranch = useCallback(
    (targetMessageId: string) => {
      if (!activeSessionId || isStreaming || switchBranchMutation.isPending) return;
      switchBranchMutation.mutate({ sessionId: activeSessionId, targetMessageId });
    },
    [activeSessionId, isStreaming, switchBranchMutation],
  );

  const updateCachedMessageFeedback = useCallback(
    (
      sessionId: string,
      messageId: string,
      feedback: AgentMessageDto['feedback'],
    ) => {
      qc.setQueryData<AgentSessionDetailDto | undefined>(
        agentsKeys.sessionDetail(sessionId),
        (prev) => {
          if (!prev) return prev;
          return {
            ...prev,
            messages: prev.messages.map((m) =>
              m.id === messageId ? { ...m, feedback } : m,
            ),
          };
        },
      );
      setEarlierState((prev) => {
        if (!prev || prev.sessionId !== sessionId) return prev;
        return {
          ...prev,
          messages: prev.messages.map((m) =>
            m.id === messageId ? { ...m, feedback } : m,
          ),
        };
      });
    },
    [qc],
  );

  const handleSubmitFeedback = useCallback(
    async (
      messageId: string,
      rating: 'positive' | 'negative',
      category?: string | null,
      comment?: string | null,
    ) => {
      if (!activeSessionId) return;
      try {
        const saved = await agentsApi.submitMessageFeedback(activeSessionId, messageId, {
          rating,
          category: category ?? null,
          comment: comment ?? null,
        });
        updateCachedMessageFeedback(activeSessionId, messageId, saved);
        message.success(t('agents.feedbackSavedSuccess'));
      } catch (err) {
        message.error(err instanceof ApiError ? err.localizedMessage : t('agents.loadError'));
      }
    },
    [activeSessionId, message, t, updateCachedMessageFeedback],
  );

  const handleClearFeedback = useCallback(
    async (messageId: string) => {
      if (!activeSessionId) return;
      try {
        await agentsApi.deleteMessageFeedback(activeSessionId, messageId);
        updateCachedMessageFeedback(activeSessionId, messageId, null);
        message.info(t('agents.feedbackClearedSuccess'));
      } catch (err) {
        message.error(err instanceof ApiError ? err.localizedMessage : t('agents.loadError'));
      }
    },
    [activeSessionId, message, t, updateCachedMessageFeedback],
  );

  const handleRuntimeFeedback = useCallback(
    async (messageId: string, rating: 'positive' | 'negative', comment?: string) => {
      await handleSubmitFeedback(messageId, rating, null, comment ?? null);
    },
    [handleSubmitFeedback],
  );

  return {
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
  };
}
