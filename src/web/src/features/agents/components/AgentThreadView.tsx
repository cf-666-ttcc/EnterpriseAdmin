import React, { createContext, useCallback, useContext, useMemo, useRef, useState } from 'react';
import {
  AuiIf,
  SelectionToolbarPrimitive,
  ThreadPrimitive,
  useAuiState,
} from '@assistant-ui/react';
import { useVirtualizer } from '@tanstack/react-virtual';
import {
  CheckCircleFilled,
  ClockCircleOutlined,
  DownOutlined,
  HistoryOutlined,
  LoadingOutlined,
  MessageOutlined,
  OrderedListOutlined,
  RobotOutlined,
  ThunderboltOutlined,
  UpOutlined,
} from '@ant-design/icons';
import { useI18n } from '@/shared/i18n';
import { renderMenuIcon } from '@/shared/utils/iconRegistry';
import type {
  AgentApprovalDecisionItem,
  AgentBranchNodeDto,
  AgentCatalogItemDto,
  AgentOperatingMode,
  AgentPageContextDto,
  AgentPendingApprovalDto,
  AgentTodoItemDto,
} from '../types';
import type { AgentConnectionState } from '../hooks/useAgentSessionStream';
import { AgentApprovalCard, AgentBatchApprovalPanel } from './AgentApprovalCard';
import { AgentAttachmentPreviewModal } from './AgentAttachments';
import type { PreviewableAttachment } from '../utils/attachments';
import { AgentComposer } from './AgentComposer';
import type {
  AgentSlashCommandHandlers,
  AgentSlashSkillSummary,
} from './AgentComposerTriggers';
import { AgentConversationMap } from './AgentConversationMap';
import { AgentConversationSearch } from './AgentConversationSearch';
import {
  AgentAssistantMessage,
  AgentUserMessage,
  type AgentReloadModelOption,
} from './AgentMessageItems';
import type { AgentModelSwitcherProps } from './AgentModelSwitcher';

const VIRTUALIZATION_THRESHOLD = 80;

interface AgentThreadMessageContextValue {
  isReadOnly: boolean;
  isStreaming: boolean;
  hasPendingApprovals: boolean;
  branchNodes?: AgentBranchNodeDto[] | null;
  reloadModelOptions?: AgentReloadModelOption[];
  canReload: boolean;
  canEdit: boolean;
  onPreviewAttachment: (attachment: PreviewableAttachment) => void;
  onContinueStoppedRun?: () => void;
  onContinueTruncatedRun?: () => void;
  onOpenMemories?: () => void;
  onSwitchBranch?: (targetMessageId: string) => void;
  onReloadWithModel?: (messageId: string, providerId: string, model: string) => void;
  onSubmitFeedback?: (
    messageId: string,
    rating: 'positive' | 'negative',
    category?: string | null,
    comment?: string | null,
  ) => Promise<void> | void;
  onClearFeedback?: (messageId: string) => Promise<void> | void;
}

const AgentThreadMessageContext = createContext<AgentThreadMessageContextValue>({
  isReadOnly: false,
  isStreaming: false,
  hasPendingApprovals: false,
  canReload: false,
  canEdit: false,
  onPreviewAttachment: () => undefined,
});

const ThreadUserMessage: React.FC = () => {
  const ctx = useContext(AgentThreadMessageContext);
  return (
    <AgentUserMessage
      isReadOnly={ctx.isReadOnly}
      isStreaming={ctx.isStreaming}
      branchNodes={ctx.branchNodes}
      canEdit={ctx.canEdit}
      onSwitchBranch={ctx.onSwitchBranch}
      onPreviewAttachment={ctx.onPreviewAttachment}
    />
  );
};

const ThreadAssistantMessage: React.FC = () => {
  const ctx = useContext(AgentThreadMessageContext);
  return (
    <AgentAssistantMessage
      isReadOnly={ctx.isReadOnly}
      isStreaming={ctx.isStreaming}
      hasPendingApprovals={ctx.hasPendingApprovals}
      branchNodes={ctx.branchNodes}
      reloadModelOptions={ctx.reloadModelOptions}
      canReload={ctx.canReload}
      onContinueStoppedRun={ctx.onContinueStoppedRun}
      onContinueTruncatedRun={ctx.onContinueTruncatedRun}
      onOpenMemories={ctx.onOpenMemories}
      onSwitchBranch={ctx.onSwitchBranch}
      onReloadWithModel={ctx.onReloadWithModel}
      onSubmitFeedback={ctx.onSubmitFeedback}
      onClearFeedback={ctx.onClearFeedback}
    />
  );
};

const VIRTUALIZED_MESSAGE_COMPONENTS = {
  UserMessage: ThreadUserMessage,
  AssistantMessage: ThreadAssistantMessage,
};

const AgentLoadEarlierControl: React.FC = () => {
  const { t } = useI18n();
  const isLoadingEarlier = useAuiState((s) => s.thread.isLoadingEarlier);

  return (
    <div className="aui-load-earlier-wrap" data-aui-quote-selectable="false">
      <ThreadPrimitive.LoadEarlier
        className="aui-load-earlier-btn"
        data-testid="agent-load-earlier-btn"
      >
        {isLoadingEarlier ? <LoadingOutlined /> : <HistoryOutlined />}
        <span>
          {isLoadingEarlier ? t('agents.loadingEarlierLabel') : t('agents.loadEarlierBtn')}
        </span>
      </ThreadPrimitive.LoadEarlier>
    </div>
  );
};

const AgentVirtualizedThreadMessages: React.FC<{
  viewportRef: React.RefObject<HTMLDivElement | null>;
}> = ({ viewportRef }) => {
  const messages = useAuiState((s) => s.thread.messages);
  // eslint-disable-next-line react-hooks/incompatible-library
  const virtualizer = useVirtualizer({
    count: messages.length,
    getScrollElement: () => viewportRef.current,
    estimateSize: () => 180,
    overscan: 6,
    getItemKey: (index) => messages[index]?.id ?? index,
  });

  return (
    <div
      className="aui-virtual-list"
      style={{ height: `${virtualizer.getTotalSize()}px` }}
      data-testid="agent-virtualized-messages"
    >
      {virtualizer.getVirtualItems().map((vRow) => {
        const msg = messages[vRow.index];
        if (!msg) return null;
        return (
          <div
            key={vRow.key}
            data-index={vRow.index}
            ref={virtualizer.measureElement}
            className="aui-virtual-row"
            style={{ transform: `translateY(${vRow.start}px)` }}
          >
            <ThreadPrimitive.Unstable_MessageById
              messageId={msg.id}
              components={VIRTUALIZED_MESSAGE_COMPONENTS}
            />
          </div>
        );
      })}
    </div>
  );
};

interface AgentThreadViewProps {
  sessionId?: string | null;
  loadingMessages: boolean;
  isStreaming: boolean;
  isReadOnly: boolean;
  readOnlyTitle?: string | null;
  readOnlyDescription: string | null;
  readOnlyPlaceholder?: string | null;
  canCreateNewSession: boolean;
  availableAgents?: AgentCatalogItemDto[];
  availableSkills?: AgentSlashSkillSummary[];
  activeAgent?: AgentCatalogItemDto;
  pageContext?: AgentPageContextDto | null;
  slashHandlers?: AgentSlashCommandHandlers;
  connectionState?: AgentConnectionState;
  showDraftAgentPicker?: boolean;
  showConversationMap?: boolean;
  searchOpen?: boolean;
  onSearchOpenChange?: (open: boolean) => void;
  hasEarlierMessages?: boolean;
  branchNodes?: AgentBranchNodeDto[] | null;
  reloadModelOptions?: AgentReloadModelOption[];
  canReload?: boolean;
  canEdit?: boolean;
  suggestedPrompts: string[];
  todos: AgentTodoItemDto[];
  todosExpanded: boolean;
  onToggleTodos: () => void;
  pendingApprovals: AgentPendingApprovalDto[];
  pendingFiles: File[];
  modelSwitcher?: AgentModelSwitcherProps;
  agentMode?: AgentOperatingMode;
  modeSwitching?: boolean;
  onToggleAgentMode?: () => void;
  onPendingFilesChange: React.Dispatch<React.SetStateAction<File[]>>;
  onSelectDraftAgent?: (agent: AgentCatalogItemDto) => void;
  onSendSuggestion: (prompt: string) => void;
  onContinueStoppedRun?: () => void;
  onContinueTruncatedRun?: () => void;
  onOpenMemories?: () => void;
  onSwitchBranch?: (targetMessageId: string) => void;
  onReloadWithModel?: (messageId: string, providerId: string, model: string) => void;
  onSubmitFeedback?: (
    messageId: string,
    rating: 'positive' | 'negative',
    category?: string | null,
    comment?: string | null,
  ) => Promise<void> | void;
  onClearFeedback?: (messageId: string) => Promise<void> | void;
  onApprovalDecision: (requestId: string, approved: boolean, reason?: string) => void;
  onBatchApprovalDecision?: (decisions: AgentApprovalDecisionItem[]) => void;
  onOpenNewSession: () => void;
}

export const AgentThreadView: React.FC<AgentThreadViewProps> = ({
  sessionId = null,
  loadingMessages,
  isStreaming,
  isReadOnly,
  readOnlyTitle,
  readOnlyDescription,
  readOnlyPlaceholder,
  canCreateNewSession,
  availableAgents,
  availableSkills,
  activeAgent,
  pageContext,
  slashHandlers,
  connectionState,
  showDraftAgentPicker,
  showConversationMap = false,
  searchOpen: controlledSearchOpen,
  onSearchOpenChange: controlledOnSearchOpenChange,
  hasEarlierMessages = false,
  branchNodes,
  reloadModelOptions,
  canReload = false,
  canEdit = false,
  suggestedPrompts,
  todos,
  todosExpanded,
  onToggleTodos,
  pendingApprovals,
  pendingFiles,
  modelSwitcher,
  agentMode,
  modeSwitching,
  onToggleAgentMode,
  onPendingFilesChange,
  onSelectDraftAgent,
  onSendSuggestion,
  onContinueStoppedRun,
  onContinueTruncatedRun,
  onOpenMemories,
  onSwitchBranch,
  onReloadWithModel,
  onSubmitFeedback,
  onClearFeedback,
  onApprovalDecision,
  onBatchApprovalDecision,
  onOpenNewSession,
}) => {
  const { t } = useI18n();
  const [previewAttachment, setPreviewAttachment] = useState<PreviewableAttachment | null>(null);
  const [internalSearchOpen, setInternalSearchOpen] = useState(false);
  const viewportRef = useRef<HTMLDivElement | null>(null);
  const useVirtualizedList = useAuiState((s) => s.thread.messages.length > VIRTUALIZATION_THRESHOLD);

  const searchOpen = controlledSearchOpen ?? internalSearchOpen;
  const handleSearchOpenChange = controlledOnSearchOpenChange ?? setInternalSearchOpen;

  const handlePreviewAttachment = useCallback((attachment: PreviewableAttachment) => {
    setPreviewAttachment(attachment);
  }, []);

  const handleContinueTruncated = useCallback(() => {
    if (onContinueTruncatedRun) {
      onContinueTruncatedRun();
      return;
    }
    onSendSuggestion(t('agents.truncatedContinuePrompt'));
  }, [onContinueTruncatedRun, onSendSuggestion, t]);

  const messageCtx = useMemo<AgentThreadMessageContextValue>(
    () => ({
      isReadOnly,
      isStreaming,
      hasPendingApprovals: pendingApprovals.length > 0,
      branchNodes,
      reloadModelOptions,
      canReload,
      canEdit,
      onPreviewAttachment: handlePreviewAttachment,
      onContinueStoppedRun,
      onContinueTruncatedRun: handleContinueTruncated,
      onOpenMemories,
      onSwitchBranch,
      onReloadWithModel,
      onSubmitFeedback,
      onClearFeedback,
    }),
    [
      branchNodes,
      canEdit,
      canReload,
      handleContinueTruncated,
      handlePreviewAttachment,
      isReadOnly,
      isStreaming,
      onClearFeedback,
      onContinueStoppedRun,
      onOpenMemories,
      onReloadWithModel,
      onSubmitFeedback,
      onSwitchBranch,
      pendingApprovals.length,
      reloadModelOptions,
    ],
  );

  return (
    <AgentThreadMessageContext.Provider value={messageCtx}>
      <ThreadPrimitive.Root className="agent-wb-thread-root">
        {!isReadOnly && (
          <SelectionToolbarPrimitive.Root
            className="aui-selection-toolbar"
            data-testid="agent-selection-toolbar"
          >
            <SelectionToolbarPrimitive.Quote
              className="aui-selection-toolbar-btn"
              data-testid="agent-selection-quote-btn"
            >
              <MessageOutlined />
              <span>{t('agents.quoteAction')}</span>
            </SelectionToolbarPrimitive.Quote>
          </SelectionToolbarPrimitive.Root>
        )}

        <AgentConversationSearch open={searchOpen} onOpenChange={handleSearchOpenChange} />

        {showConversationMap && <AgentConversationMap />}

        {connectionState && connectionState.status !== 'idle' && (
          <div
            className={`aui-connection-banner${connectionState.status === 'resumed' ? ' is-resumed' : ' is-reconnecting'}`}
            role="status"
            aria-live="polite"
            data-testid="agent-connection-banner"
          >
            {connectionState.status === 'reconnecting' ? (
              <>
                <LoadingOutlined />
                <span>
                  {t('agents.connectionReconnecting', { attempt: connectionState.attempt })}
                </span>
              </>
            ) : (
              <>
                <CheckCircleFilled />
                <span>{t('agents.connectionResumed')}</span>
              </>
            )}
          </div>
        )}

        <ThreadPrimitive.Viewport
          ref={viewportRef}
          className="agent-wb-viewport"
          scrollToBottomOnThreadSwitch
          scrollToBottomOnRunStart
        >
          <div className="agent-wb-column agent-wb-messages">
            {todos.length > 0 && todosExpanded && (
              <div className="agent-wb-todo-strip" data-testid="agent-todo-panel">
                <div className="agent-wb-todo-strip-header">
                  <span style={{ display: 'inline-flex', alignItems: 'center', gap: 6 }}>
                    <OrderedListOutlined />
                    <span>
                      {t('agents.todosHeader', {
                        completed: todos.filter((item) => item.isComplete).length,
                        total: todos.length,
                      })}
                    </span>
                  </span>
                  <button
                    type="button"
                    className="aui-icon-btn"
                    aria-label={t('agents.actionCollapseTodos')}
                    onClick={onToggleTodos}
                  >
                    <UpOutlined />
                  </button>
                </div>
                <div className="agent-wb-todo-list">
                  {todos.map((item) => (
                    <div
                      key={item.id}
                      className={`agent-wb-todo-row${item.isComplete ? ' is-done' : ''}`}
                    >
                      {item.isComplete ? (
                        <CheckCircleFilled style={{ color: 'var(--aui-ok-fg)', marginTop: 3 }} />
                      ) : (
                        <ClockCircleOutlined style={{ color: 'var(--aui-fg-muted)', marginTop: 3 }} />
                      )}
                      <div>
                        <div style={{ fontWeight: item.isComplete ? 400 : 500 }}>{item.title}</div>
                        {item.description && (
                          <div style={{ fontSize: 11.5, color: 'var(--aui-fg-muted)' }}>
                            {item.description}
                          </div>
                        )}
                      </div>
                    </div>
                  ))}
                </div>
              </div>
            )}

            {loadingMessages ? (
              <div className="aui-thread-skeleton" data-testid="agent-thread-skeleton">
                <div className="aui-skeleton-bar aui-skeleton-user" />
                <div className="aui-skeleton-assistant">
                  <div className="aui-skeleton-bar aui-skeleton-avatar" />
                  <div className="aui-skeleton-lines">
                    <div className="aui-skeleton-bar" style={{ width: '78%' }} />
                    <div className="aui-skeleton-bar" style={{ width: '94%' }} />
                    <div className="aui-skeleton-bar" style={{ width: '56%' }} />
                  </div>
                </div>
                <div className="aui-skeleton-caption">{t('agents.sessionLoadingLabel')}</div>
              </div>
            ) : (
              <>
                {hasEarlierMessages && <AgentLoadEarlierControl />}

                <AuiIf condition={(s) => s.thread.isEmpty}>
                  <div className="agent-wb-welcome">
                    <div className="agent-wb-welcome-icon">
                      {renderMenuIcon(activeAgent?.icon) ?? <RobotOutlined />}
                    </div>
                    <h2 className="agent-wb-welcome-title">
                      {activeAgent && (availableAgents?.length ?? 0) > 1
                        ? activeAgent.displayName
                        : t('agents.welcomeTitle')}
                    </h2>
                    <p className="agent-wb-welcome-sub">
                      {activeAgent && (availableAgents?.length ?? 0) > 1
                        ? activeAgent.description
                        : t('agents.welcomeSubtitle')}
                    </p>

                    {showDraftAgentPicker
                      && availableAgents
                      && availableAgents.length > 1
                      && onSelectDraftAgent && (
                        <div
                          className="aui-welcome-agent-pills"
                          role="radiogroup"
                          aria-label={t('agents.welcomeRoleSelectLabel')}
                          data-testid="agent-welcome-role-picker"
                        >
                          {availableAgents.map((agent) => {
                            const isSelected = activeAgent?.name === agent.name;
                            return (
                              <button
                                key={agent.name}
                                type="button"
                                role="radio"
                                aria-checked={isSelected}
                                data-testid={`agent-welcome-role-${agent.name}`}
                                className={`aui-welcome-agent-pill${isSelected ? ' is-active' : ''}`}
                                disabled={isStreaming}
                                onClick={() => onSelectDraftAgent(agent)}
                              >
                                <span className="aui-welcome-agent-pill-icon">
                                  {renderMenuIcon(agent.icon) ?? <RobotOutlined />}
                                </span>
                                <span>{agent.displayName}</span>
                              </button>
                            );
                          })}
                        </div>
                      )}

                    {suggestedPrompts.length > 0 && (
                      <div className="agent-wb-suggestions">
                        {suggestedPrompts.map((prompt) => (
                          <button
                            key={prompt}
                            type="button"
                            className="agent-wb-suggestion-card"
                            disabled={isStreaming || isReadOnly}
                            onClick={() => onSendSuggestion(prompt)}
                          >
                            <ThunderboltOutlined
                              style={{ color: 'var(--aui-fg-muted)', marginTop: 3, flexShrink: 0 }}
                            />
                            <span>{prompt}</span>
                          </button>
                        ))}
                      </div>
                    )}
                  </div>
                </AuiIf>

                {useVirtualizedList ? (
                  <AgentVirtualizedThreadMessages viewportRef={viewportRef} />
                ) : (
                  <ThreadPrimitive.Messages>
                    {({ message }) =>
                      message.role === 'user' ? (
                        <ThreadUserMessage />
                      ) : (
                        <ThreadAssistantMessage />
                      )
                    }
                  </ThreadPrimitive.Messages>
                )}

                {pendingApprovals.length > 1 && onBatchApprovalDecision ? (
                  <AgentBatchApprovalPanel
                    approvals={pendingApprovals}
                    disabled={isStreaming || isReadOnly}
                    onSubmitBatch={onBatchApprovalDecision}
                  />
                ) : (
                  pendingApprovals.map((approval) => (
                    <AgentApprovalCard
                      key={approval.requestId}
                      approval={approval}
                      disabled={isStreaming || isReadOnly}
                      onDecide={onApprovalDecision}
                    />
                  ))
                )}

                {!isReadOnly && (
                  <AuiIf
                    condition={(s) =>
                      !s.thread.isRunning
                      && !s.thread.isEmpty
                      && s.thread.suggestions.length > 0
                    }
                  >
                    <div
                      className="aui-followup-row"
                      data-testid="agent-followup-suggestions"
                      data-aui-quote-selectable="false"
                    >
                      <span className="aui-followup-label">
                        <ThunderboltOutlined />
                        <span>{t('agents.followUpSuggestionsLabel')}</span>
                      </span>
                      <div className="aui-followup-chips">
                        <ThreadPrimitive.Suggestions>
                          {({ suggestion }) => (
                            <ThreadPrimitive.Suggestion
                              prompt={suggestion.prompt}
                              send
                              className="aui-followup-chip"
                              data-testid="agent-followup-chip"
                            >
                              {suggestion.title ?? suggestion.prompt}
                            </ThreadPrimitive.Suggestion>
                          )}
                        </ThreadPrimitive.Suggestions>
                      </div>
                    </div>
                  </AuiIf>
                )}
              </>
            )}
          </div>

          <ThreadPrimitive.ViewportFooter className="agent-wb-footer">
            <div className="agent-wb-column">
              <div className="agent-wb-scroll-btn-wrap">
                <ThreadPrimitive.ScrollToBottom className="agent-wb-scroll-btn">
                  <DownOutlined />
                  <span>{t('agents.actionScrollToBottom')}</span>
                </ThreadPrimitive.ScrollToBottom>
              </div>

              <AgentComposer
                sessionId={sessionId}
                isStreaming={isStreaming}
                isReadOnly={isReadOnly}
                readOnlyTitle={readOnlyTitle}
                readOnlyDescription={readOnlyDescription}
                readOnlyPlaceholder={readOnlyPlaceholder}
                canCreateNewSession={canCreateNewSession}
                pendingFiles={pendingFiles}
                modelSwitcher={modelSwitcher}
                agentMode={agentMode}
                modeSwitching={modeSwitching}
                availableTools={activeAgent?.availableTools}
                availableAgents={availableAgents}
                availableSkills={availableSkills}
                pageContext={pageContext}
                slashHandlers={slashHandlers}
                onToggleAgentMode={onToggleAgentMode}
                onPendingFilesChange={onPendingFilesChange}
                onPreviewAttachment={handlePreviewAttachment}
                onOpenNewSession={onOpenNewSession}
              />
            </div>
          </ThreadPrimitive.ViewportFooter>
        </ThreadPrimitive.Viewport>

        <AgentAttachmentPreviewModal
          attachment={previewAttachment}
          onClose={() => setPreviewAttachment(null)}
        />
      </ThreadPrimitive.Root>
    </AgentThreadMessageContext.Provider>
  );
};
