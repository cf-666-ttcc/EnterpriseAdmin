import React, { memo, useEffect, useMemo, useRef, useState } from 'react';
import {
  ActionBarPrimitive,
  AuiIf,
  ComposerPrimitive,
  getExternalStoreMessages,
  MessagePrimitive,
  useAui,
  useAuiState,
  useMessageTiming,
} from '@assistant-ui/react';
import {
  MarkdownTextPrimitive,
  type CodeHeaderProps,
} from '@assistant-ui/react-markdown';
import { Dropdown, Input, Modal, Tooltip, type MenuProps } from 'antd';
import remarkGfm from 'remark-gfm';
import {
  BulbOutlined,
  CheckCircleFilled,
  CheckOutlined,
  CloseCircleFilled,
  CopyOutlined,
  DislikeFilled,
  DislikeOutlined,
  DownOutlined,
  DownloadOutlined,
  EditOutlined,
  EllipsisOutlined,
  LeftOutlined,
  LikeFilled,
  LikeOutlined,
  LockOutlined,
  PauseCircleOutlined,
  PlayCircleOutlined,
  ReloadOutlined,
  RightOutlined,
  RobotOutlined,
  SafetyOutlined,
  SoundOutlined,
  StopOutlined,
  SwapOutlined,
  ToolOutlined,
  WarningOutlined,
} from '@ant-design/icons';
import { useDisplayFormat } from '@/app/providers/UserPreferencesContext';
import { useI18n } from '@/shared/i18n';
import type { WorkbenchDisplayMessage } from '../runtime/useEnterpriseAgentRuntime';
import type { AgentBranchNodeDto, AgentToolCallTraceDto } from '../types';
import { AgentAttachmentTile } from './AgentAttachments';
import type { PreviewableAttachment } from '../utils/attachments';
import { AgentMermaidBlock } from './AgentMermaidBlock';
import { AgentSyntaxHighlighter } from './AgentSyntaxHighlighter';
import { StructuredToolCard } from './tool-ui/StructuredToolCard';
import {
  hasStructuredToolPayload,
  STANDALONE_TOOL_NAMES,
} from './tool-ui/structuredToolUtils';

export interface AgentReloadModelOption {
  providerId: string;
  providerName: string;
  model: string;
}

function groupAssistantParts(
  part: Parameters<React.ComponentProps<typeof MessagePrimitive.GroupedParts>['groupBy']>[0],
): readonly ('group-tools')[] {
  if (part.type !== 'tool-call') return [];
  if (
    part.status.type !== 'running'
    && hasStructuredToolPayload(part.toolName, part.argsText, part.result, part.isError)
  ) {
    return [];
  }
  return ['group-tools'];
}

const MERMAID_LANGUAGE_COMPONENTS = {
  mermaid: {
    CodeHeader: () => null,
    SyntaxHighlighter: AgentMermaidBlock,
  },
};

const NEGATIVE_FEEDBACK_CATEGORIES = [
  { key: 'inaccurate', labelKey: 'agents.feedbackCategoryInaccurate' },
  { key: 'incomplete', labelKey: 'agents.feedbackCategoryIncomplete' },
  { key: 'tool_error', labelKey: 'agents.feedbackCategoryToolError' },
  { key: 'format', labelKey: 'agents.feedbackCategoryFormat' },
] as const;

function useElapsedSeconds(active: boolean, startedAt: number | null | undefined): number {
  const [now, setNow] = useState(() => Date.now());

  useEffect(() => {
    if (!active || !startedAt) return undefined;
    const timer = window.setInterval(() => setNow(Date.now()), 1000);
    return () => window.clearInterval(timer);
  }, [active, startedAt]);

  if (!startedAt) return 0;
  return Math.max(0, Math.floor((now - startedAt) / 1000));
}

const AgentCodeHeader: React.FC<CodeHeaderProps> = ({ language, code }) => {
  const { t } = useI18n();
  const [copied, setCopied] = useState(false);

  const handleCopy = async () => {
    if (!code || !navigator.clipboard) return;
    await navigator.clipboard.writeText(code);
    setCopied(true);
    window.setTimeout(() => setCopied(false), 2000);
  };

  return (
    <div className="agent-wb-code-header">
      <span>{language || t('agents.codeBlockFallbackLang')}</span>
      <button
        type="button"
        className="agent-wb-action-btn"
        onClick={() => {
          void handleCopy();
        }}
      >
        {copied ? <CheckOutlined /> : <CopyOutlined />}
        <span>{copied ? t('agents.actionCopied') : t('agents.actionCopy')}</span>
      </button>
    </div>
  );
};

const AgentMarkdownTextImpl: React.FC = () => {
  const markdownComponents = useMemo(
    () => ({
      CodeHeader: AgentCodeHeader,
      SyntaxHighlighter: AgentSyntaxHighlighter,
      a: ({
        children,
        href,
        ...props
      }: React.AnchorHTMLAttributes<HTMLAnchorElement>) => (
        <a {...props} href={href} target="_blank" rel="noreferrer">
          {children}
        </a>
      ),
      table: ({
        children,
        ...props
      }: React.TableHTMLAttributes<HTMLTableElement>) => (
        <div className="agent-wb-table-wrap">
          <table {...props}>{children}</table>
        </div>
      ),
    }),
    [],
  );

  return (
    <MarkdownTextPrimitive
      className="agent-wb-markdown"
      remarkPlugins={[remarkGfm]}
      components={markdownComponents}
      componentsByLanguage={MERMAID_LANGUAGE_COMPONENTS}
    />
  );
};

export const AgentMarkdownText = memo(AgentMarkdownTextImpl);

const AgentReasoningDisclosure: React.FC<{
  text: string;
  streaming: boolean;
  startedAt?: number | null;
  completedAt?: number | null;
}> = ({ text, streaming, startedAt, completedAt }) => {
  const { t } = useI18n();
  const [userOpen, setUserOpen] = useState<boolean | null>(null);
  const contentRef = useRef<HTMLDivElement | null>(null);
  const liveSeconds = useElapsedSeconds(streaming, startedAt);
  const isOpen = userOpen ?? streaming;

  useEffect(() => {
    if (streaming && isOpen && contentRef.current) {
      contentRef.current.scrollTop = contentRef.current.scrollHeight;
    }
  }, [isOpen, streaming, text]);

  const settledSeconds =
    startedAt && completedAt
      ? Math.max(1, Math.round((completedAt - startedAt) / 1000))
      : null;

  const label = streaming
    ? t('agents.reasoningLiveTitle', { seconds: liveSeconds })
    : settledSeconds !== null
      ? t('agents.reasoningDoneWithDuration', { seconds: settledSeconds })
      : t('agents.reasoningDoneTitle');

  return (
    <div className="aui-reasoning-root" data-testid="agent-reasoning-panel">
      <button
        type="button"
        className="aui-reasoning-trigger"
        aria-expanded={isOpen}
        onClick={() => setUserOpen((prev) => !(prev ?? streaming))}
      >
        {streaming ? <span className="aui-pulse-dot" /> : <BulbOutlined />}
        <span className={streaming ? 'aui-shimmer-label' : undefined}>{label}</span>
        <DownOutlined className={`aui-reasoning-chevron${isOpen ? ' is-open' : ''}`} />
      </button>
      {isOpen && (
        <div ref={contentRef} className="aui-reasoning-content">
          {text}
        </div>
      )}
    </div>
  );
};

function tryFormatToolSummary(raw: string): { formatted: string; isJson: boolean } {
  const trimmed = raw.trim();
  if (
    (trimmed.startsWith('{') && trimmed.endsWith('}'))
    || (trimmed.startsWith('[') && trimmed.endsWith(']'))
  ) {
    try {
      return { formatted: JSON.stringify(JSON.parse(trimmed), null, 2), isJson: true };
    } catch {
      return { formatted: raw, isJson: false };
    }
  }
  return { formatted: raw, isJson: false };
}

const AgentToolCallRow: React.FC<{ call: AgentToolCallTraceDto }> = ({ call }) => {
  const { t } = useI18n();
  const [expanded, setExpanded] = useState(false);
  const [copied, setCopied] = useState(false);

  const summaryInfo = useMemo(
    () => (call.summary ? tryFormatToolSummary(call.summary) : null),
    [call.summary],
  );

  const isLong = Boolean(summaryInfo && summaryInfo.formatted.length > 260);
  const displaySummary = useMemo(() => {
    if (!summaryInfo) return null;
    if (!isLong || expanded) return summaryInfo.formatted;
    return `${summaryInfo.formatted.slice(0, 260)}…`;
  }, [expanded, isLong, summaryInfo]);

  const handleCopy = async () => {
    if (!summaryInfo || !navigator.clipboard) return;
    await navigator.clipboard.writeText(summaryInfo.formatted);
    setCopied(true);
    window.setTimeout(() => setCopied(false), 1800);
  };

  return (
    <div className="aui-toolgroup-row">
      <div className="aui-toolgroup-row-head">
        <span className="aui-toolgroup-name">
          {call.status === 'running' ? (
            <span className="aui-pulse-dot" />
          ) : call.status === 'completed' ? (
            <CheckCircleFilled style={{ color: 'var(--aui-ok-fg)' }} />
          ) : call.status === 'denied' ? (
            <LockOutlined style={{ color: 'var(--aui-warn-fg)' }} />
          ) : (
            <CloseCircleFilled style={{ color: 'var(--aui-danger-fg)' }} />
          )}
          <span>{call.name}</span>
        </span>
        <span className="aui-toolgroup-actions">
          {summaryInfo && isLong && (
            <button
              type="button"
              className="agent-wb-action-btn"
              style={{ padding: '1px 6px', fontSize: 11 }}
              onClick={() => setExpanded((prev) => !prev)}
            >
              {expanded ? t('agents.toolTraceCollapse') : t('agents.toolTraceExpand')}
            </button>
          )}
          {summaryInfo && (
            <button
              type="button"
              className="aui-icon-btn"
              style={{ width: 20, height: 20 }}
              aria-label={t('agents.toolTraceCopyArgs')}
              title={t('agents.toolTraceCopyArgs')}
              onClick={() => {
                void handleCopy();
              }}
            >
              {copied ? <CheckOutlined /> : <CopyOutlined />}
            </button>
          )}
          <span style={{ color: 'var(--aui-fg-faint)', fontSize: 11.5 }}>
            {call.durationMs !== null
              ? t('agents.toolDurationMs', { ms: call.durationMs })
              : t(`agents.toolStatus.${call.status}`)}
          </span>
        </span>
      </div>
      {summaryInfo && displaySummary && (
        summaryInfo.isJson ? (
          <pre className="aui-toolgroup-json">{displaySummary}</pre>
        ) : (
          <p className="aui-toolgroup-summary">{displaySummary}</p>
        )
      )}
    </div>
  );
};

const AgentGroupedToolsDisclosure: React.FC<{
  indices: readonly number[];
  allToolCalls: AgentToolCallTraceDto[];
  children: React.ReactNode;
}> = ({ indices, allToolCalls, children }) => {
  const { t } = useI18n();
  const messageParts = useAuiState((s) => s.message.parts);
  const [userOpen, setUserOpen] = useState<boolean | null>(null);

  const groupedCalls = useMemo(() => {
    const matched: AgentToolCallTraceDto[] = [];
    for (const partIdx of indices) {
      const part = messageParts[partIdx];
      if (!part || part.type !== 'tool-call') continue;
      const found = allToolCalls.find(
        (c) => (c.callId && c.callId === part.toolCallId) || c.name === part.toolName,
      );
      if (found) {
        matched.push(found);
      } else {
        matched.push({
          callId: part.toolCallId,
          name: part.toolName,
          status: part.status.type === 'running' ? 'running' : part.isError ? 'failed' : 'completed',
          durationMs: null,
          summary: typeof part.result === 'string' ? part.result : part.argsText,
        });
      }
    }
    return matched;
  }, [allToolCalls, indices, messageParts]);

  if (groupedCalls.length === 0) return null;

  const runningCall = groupedCalls.find((c) => c.status === 'running');
  const isRunning = Boolean(runningCall);
  const doneCount = groupedCalls.filter((c) => c.status !== 'running').length;
  const failedCount = groupedCalls.filter((c) => c.status === 'failed' || c.status === 'denied').length;
  const totalMs = groupedCalls.reduce((sum, c) => sum + (c.durationMs ?? 0), 0);
  const isOpen = userOpen ?? isRunning;

  const triggerLabel = isRunning
    ? t('agents.toolGroupRunning', {
        done: doneCount,
        total: groupedCalls.length,
        name: runningCall?.name ?? '',
      })
    : `${
        totalMs > 0
          ? t('agents.toolGroupDoneWithMs', { count: groupedCalls.length, ms: totalMs })
          : t('agents.toolGroupDone', { count: groupedCalls.length })
      }${failedCount > 0 ? t('agents.toolGroupFailedSuffix', { failed: failedCount }) : ''}`;

  return (
    <div
      className="aui-toolgroup-root"
      data-testid="agent-tool-group"
      data-aui-quote-selectable="false"
    >
      <button
        type="button"
        className="aui-toolgroup-trigger"
        aria-expanded={isOpen}
        onClick={() => setUserOpen((prev) => !(prev ?? isRunning))}
      >
        {isRunning ? <span className="aui-pulse-dot" /> : <ToolOutlined />}
        <span className={isRunning ? 'aui-shimmer-label' : undefined}>{triggerLabel}</span>
        <DownOutlined className={`aui-reasoning-chevron${isOpen ? ' is-open' : ''}`} />
      </button>

      {isOpen && <div className="aui-toolgroup-list">{children}</div>}
    </div>
  );
};

const AgentThinkingIndicator: React.FC<{ startedAt?: number | null }> = ({ startedAt }) => {
  const { t } = useI18n();
  const seconds = useElapsedSeconds(true, startedAt);

  return (
    <div className="aui-thinking-indicator" data-testid="agent-thinking-indicator">
      <div className="aui-thinking-row">
        <span className="aui-pulse-dot" />
        <span className="aui-shimmer-label">
          {seconds > 0
            ? t('agents.thinkingElapsed', { seconds })
            : t('agents.streamingBadge')}
        </span>
      </div>
      <div className="aui-thinking-bars" aria-hidden="true">
        <div className="aui-skeleton-bar" style={{ width: '92%' }} />
        <div className="aui-skeleton-bar" style={{ width: '68%' }} />
      </div>
    </div>
  );
};

const AgentBranchNavigator: React.FC<{
  messageId?: string;
  branchNodes?: AgentBranchNodeDto[] | null;
  disabled?: boolean;
  onSwitchBranch?: (targetMessageId: string) => void;
}> = ({ messageId, branchNodes, disabled = false, onSwitchBranch }) => {
  const { t } = useI18n();

  const siblingInfo = useMemo(() => {
    if (!messageId || !branchNodes || branchNodes.length === 0) return null;
    const current = branchNodes.find((n) => n.id === messageId);
    if (!current) return null;
    const parentKey = current.parentMessageId ?? null;
    const siblings = branchNodes.filter(
      (n) => (n.parentMessageId ?? null) === parentKey && n.role === current.role,
    );
    if (siblings.length <= 1) return null;
    const currentIndex = siblings.findIndex((n) => n.id === messageId);
    if (currentIndex < 0) return null;
    return { siblings, currentIndex };
  }, [branchNodes, messageId]);

  if (!siblingInfo || !onSwitchBranch) return null;

  const { siblings, currentIndex } = siblingInfo;
  const prevSibling = currentIndex > 0 ? siblings[currentIndex - 1] : null;
  const nextSibling = currentIndex < siblings.length - 1 ? siblings[currentIndex + 1] : null;

  return (
    <div
      className="aui-branch-picker"
      data-testid={`agent-branch-picker-${messageId}`}
      data-aui-quote-selectable="false"
    >
      <button
        type="button"
        className="aui-branch-btn"
        disabled={disabled || !prevSibling}
        aria-label={t('agents.branchPrevAria')}
        data-testid={`agent-branch-prev-${messageId}`}
        onClick={() => {
          if (prevSibling) onSwitchBranch(prevSibling.id);
        }}
      >
        <LeftOutlined />
      </button>
      <span className="aui-branch-count" data-testid={`agent-branch-count-${messageId}`}>
        {currentIndex + 1} / {siblings.length}
      </span>
      <button
        type="button"
        className="aui-branch-btn"
        disabled={disabled || !nextSibling}
        aria-label={t('agents.branchNextAria')}
        data-testid={`agent-branch-next-${messageId}`}
        onClick={() => {
          if (nextSibling) onSwitchBranch(nextSibling.id);
        }}
      >
        <RightOutlined />
      </button>
    </div>
  );
};

function useSourceWorkbenchMessage(): WorkbenchDisplayMessage | undefined {
  const originals = useAuiState((s) =>
    getExternalStoreMessages<WorkbenchDisplayMessage>(s.message),
  );
  return originals[originals.length - 1];
}

export const AgentUserMessage: React.FC<{
  isReadOnly?: boolean;
  isStreaming?: boolean;
  branchNodes?: AgentBranchNodeDto[] | null;
  canEdit?: boolean;
  onSwitchBranch?: (targetMessageId: string) => void;
  onPreviewAttachment?: (attachment: PreviewableAttachment) => void;
}> = ({
  isReadOnly = false,
  isStreaming = false,
  branchNodes,
  canEdit = false,
  onSwitchBranch,
  onPreviewAttachment,
}) => {
  const { t } = useI18n();
  const original = useSourceWorkbenchMessage();
  const isEditing = useAuiState((s) => s.composer.isEditing);
  const canEditThisMessage =
    canEdit
    && !isReadOnly
    && !isStreaming
    && Boolean(original && !original.id.startsWith('__'));

  return (
    <MessagePrimitive.Root
      className="agent-wb-msg-user"
      data-message-id={original?.id}
    >
      {isEditing ? (
        <ComposerPrimitive.Root
          className="aui-edit-composer"
          data-testid={`agent-edit-composer-${original?.id ?? 'msg'}`}
          data-aui-quote-selectable="false"
        >
          <ComposerPrimitive.Input
            className="aui-edit-textarea"
            rows={3}
            autoFocus
            data-testid="agent-edit-textarea"
          />
          <div className="aui-edit-actions">
            <ComposerPrimitive.Cancel
              className="agent-wb-action-btn"
              data-testid="agent-edit-cancel-btn"
            >
              {t('agents.actionCancel')}
            </ComposerPrimitive.Cancel>
            <ComposerPrimitive.Send
              className="aui-edit-save-btn"
              data-testid="agent-edit-save-btn"
            >
              {t('agents.actionEditSave')}
            </ComposerPrimitive.Send>
          </div>
        </ComposerPrimitive.Root>
      ) : (
        <div className="agent-wb-msg-user-col">
          <div className="agent-wb-msg-user-bubble">
            {original && original.attachments.length > 0 && (
              <div
                className="aui-att-strip"
                style={{ marginBottom: 8 }}
                data-aui-quote-selectable="false"
              >
                {original.attachments.map((att, idx) => (
                  <AgentAttachmentTile
                    key={`${original.id}-${att.fileId ?? att.sha256Prefix}-${att.fileName}-${idx}`}
                    attachment={att}
                    onPreview={onPreviewAttachment}
                  />
                ))}
              </div>
            )}
            <div style={{ whiteSpace: 'pre-wrap' }}>
              <MessagePrimitive.Parts />
            </div>
          </div>

          {(canEditThisMessage || (branchNodes && branchNodes.length > 0)) && (
            <div className="agent-wb-user-footer" data-aui-quote-selectable="false">
              <AgentBranchNavigator
                messageId={original?.id}
                branchNodes={branchNodes}
                disabled={isStreaming}
                onSwitchBranch={onSwitchBranch}
              />
              {canEditThisMessage && (
                <ActionBarPrimitive.Root className="agent-wb-action-bar" hideWhenRunning>
                  <ActionBarPrimitive.Edit
                    className="agent-wb-action-btn"
                    data-testid={`agent-edit-btn-${original?.id ?? 'msg'}`}
                  >
                    <EditOutlined />
                    <span>{t('agents.actionEditMessage')}</span>
                  </ActionBarPrimitive.Edit>
                </ActionBarPrimitive.Root>
              )}
            </div>
          )}
        </div>
      )}
    </MessagePrimitive.Root>
  );
};

function downloadMarkdownContent(filename: string, content: string): void {
  if (typeof window === 'undefined' || typeof document === 'undefined' || !content.trim()) {
    return;
  }
  const blob = new Blob([content], { type: 'text/markdown;charset=utf-8' });
  const url = URL.createObjectURL(blob);
  const anchor = document.createElement('a');
  anchor.href = url;
  anchor.download = filename;
  document.body.appendChild(anchor);
  anchor.click();
  document.body.removeChild(anchor);
  window.setTimeout(() => URL.revokeObjectURL(url), 1000);
}

const AgentMessageMetaStats: React.FC<{
  inputTokens: number | null;
  outputTokens: number | null;
  isTruncated?: boolean;
}> = ({ inputTokens, outputTokens, isTruncated = false }) => {
  const { t } = useI18n();
  const timing = useMessageTiming();

  const compactTimingSegments: string[] = [];
  const fullTimingSegments: string[] = [];

  if (timing) {
    if (timing.firstTokenTime !== undefined) {
      const secs = (timing.firstTokenTime / 1000).toFixed(1);
      compactTimingSegments.push(t('agents.timingDurationCompact', { seconds: secs }));
      fullTimingSegments.push(t('agents.timingTtft', { seconds: secs }));
    }
    if (timing.tokensPerSecond !== undefined && timing.tokensPerSecond > 0) {
      const tps = timing.tokensPerSecond.toFixed(1);
      compactTimingSegments.push(t('agents.timingSpeed', { tps }));
      fullTimingSegments.push(t('agents.timingSpeed', { tps }));
    }
    if (timing.totalStreamTime !== undefined) {
      const secs = (timing.totalStreamTime / 1000).toFixed(1);
      compactTimingSegments.push(t('agents.timingDurationCompact', { seconds: secs }));
      fullTimingSegments.push(t('agents.timingDuration', { seconds: secs }));
    }
  }

  const hasTokens = inputTokens !== null || outputTokens !== null;
  if (compactTimingSegments.length === 0 && !hasTokens) return null;

  const fullTokenLine = hasTokens
    ? t('agents.tokenUsage', {
        input: (inputTokens ?? 0).toLocaleString(),
        output: (outputTokens ?? 0).toLocaleString(),
      })
    : null;

  const tooltipContent = (
    <div style={{ display: 'flex', flexDirection: 'column', gap: 2, fontSize: 12 }}>
      {fullTimingSegments.length > 0 && <span>{fullTimingSegments.join(' · ')}</span>}
      {fullTokenLine && <span>{fullTokenLine}</span>}
    </div>
  );

  return (
    <Tooltip title={tooltipContent} placement="topRight">
      <div className="agent-wb-meta-stats">
        {compactTimingSegments.length > 0 && (
          <span className="aui-msg-timing-meta" data-testid="agent-msg-timing">
            {compactTimingSegments.join(' · ')}
          </span>
        )}
        {hasTokens && (
          <span
            className={`agent-wb-token-meta${isTruncated ? ' is-limit' : ''}`}
            data-testid="agent-msg-tokens"
          >
            {t('agents.tokenUsageCompact', {
              input: (inputTokens ?? 0).toLocaleString(),
              output: (outputTokens ?? 0).toLocaleString(),
            })}
          </span>
        )}
      </div>
    </Tooltip>
  );
};

export interface AgentAssistantMessageProps {
  isReadOnly?: boolean;
  isStreaming?: boolean;
  hasPendingApprovals?: boolean;
  branchNodes?: AgentBranchNodeDto[] | null;
  reloadModelOptions?: AgentReloadModelOption[];
  canReload?: boolean;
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

export const AgentAssistantMessage: React.FC<AgentAssistantMessageProps> = ({
  isReadOnly = false,
  isStreaming = false,
  hasPendingApprovals = false,
  branchNodes,
  reloadModelOptions,
  canReload = false,
  onContinueStoppedRun,
  onContinueTruncatedRun,
  onOpenMemories,
  onSwitchBranch,
  onReloadWithModel,
  onSubmitFeedback,
  onClearFeedback,
}) => {
  const { t } = useI18n();
  const { formatDateTime } = useDisplayFormat();
  const aui = useAui();
  const original = useSourceWorkbenchMessage();
  const isLastMessage = useAuiState((s) => s.message.isLast);
  const isSpeaking = useAuiState((s) => s.message.speech != null);
  const [negModalOpen, setNegModalOpen] = useState(false);
  const [negCategory, setNegCategory] = useState<string | null>(null);
  const [negComment, setNegComment] = useState('');
  const [submittingNeg, setSubmittingNeg] = useState(false);

  const isStreamingPlaceholder = Boolean(original?.isStreamingPlaceholder);
  const isPersistedMessage = Boolean(original && !original.id.startsWith('__'));
  const hasReasoning = Boolean(original?.reasoning);
  const isReasoningStreaming =
    isStreamingPlaceholder && hasReasoning && !original?.content;
  const showWaitingIndicator =
    isStreamingPlaceholder
    && !original?.content
    && !hasReasoning
    && (original?.toolCalls.length ?? 0) === 0;
  const hasSpeechSynthesis =
    typeof window !== 'undefined' && typeof window.speechSynthesis !== 'undefined';

  const currentFeedbackRating = original?.feedback?.rating ?? null;
  const hasTextContent = Boolean(original?.content?.trim());

  const anomalyNotice = useMemo(() => {
    if (
      isStreamingPlaceholder
      || !original
      || original.status === 'cancelled'
      || Boolean(original.guardrailNotice)
      || (isLastMessage && hasPendingApprovals)
    ) {
      return null;
    }

    const phase = original.statusDetail?.phase ?? null;
    const isTruncated =
      phase === 'max_output_tokens'
      || (!hasTextContent
        && original.outputTokens !== null
        && original.outputTokens >= 2048
        && original.outputTokens % 1024 === 0);

    if (isTruncated) {
      const limitLabel =
        original.statusDetail?.ruleName
        ?? (original.outputTokens !== null ? original.outputTokens.toLocaleString() : '2048');
      if (!hasTextContent) {
        return {
          kind: 'truncated-empty' as const,
          title: t('agents.truncatedEmptyTitle'),
          desc: t('agents.truncatedEmptyDesc', { tokens: limitLabel }),
        };
      }
      return {
        kind: 'truncated-partial' as const,
        title: t('agents.truncatedPartialTitle'),
        desc: t('agents.truncatedPartialDesc', { tokens: limitLabel }),
      };
    }

    if (!hasTextContent || phase === 'empty_response') {
      return {
        kind: 'empty' as const,
        title: t('agents.emptyReplyTitle'),
        desc: t('agents.emptyReplyDesc'),
      };
    }

    return null;
  }, [hasPendingApprovals, hasTextContent, isLastMessage, isStreamingPlaceholder, original, t]);

  const reloadModelSubItems = useMemo<MenuProps['items']>(() => {
    if (!reloadModelOptions || reloadModelOptions.length <= 1 || !original || !onReloadWithModel) {
      return [];
    }
    return reloadModelOptions.map((opt) => ({
      key: `reload-model::${opt.providerId}::${opt.model}`,
      label: (
        <span>
          <strong>{opt.model}</strong>{' '}
          <span style={{ color: 'var(--aui-fg-muted)', fontSize: 11.5 }}>
            · {opt.providerName}
          </span>
        </span>
      ),
      onClick: () => {
        onReloadWithModel(original.id, opt.providerId, opt.model);
      },
    }));
  }, [onReloadWithModel, original, reloadModelOptions]);

  const moreMenuItems = useMemo<MenuProps['items']>(() => {
    const items: NonNullable<MenuProps['items']> = [];

    if (
      canReload
      && isPersistedMessage
      && !isReadOnly
      && reloadModelSubItems
      && reloadModelSubItems.length > 0
    ) {
      items.push({
        key: 'reload-with-model',
        icon: <SwapOutlined />,
        label: t('agents.actionRegenerateWithModel'),
        disabled: isStreaming,
        children: reloadModelSubItems,
      });
    }

    items.push({
      key: 'export-markdown',
      icon: <DownloadOutlined />,
      label: t('agents.actionExportMarkdown'),
      disabled: !hasTextContent,
      onClick: () => {
        if (!original?.content) return;
        downloadMarkdownContent(
          `agent-reply-${(original.id ?? 'export').slice(0, 8)}.md`,
          original.content,
        );
      },
    });

    if (hasSpeechSynthesis) {
      items.push({
        key: 'speak-toggle',
        icon: isSpeaking ? <StopOutlined /> : <SoundOutlined />,
        label: isSpeaking ? t('agents.actionStopSpeaking') : t('agents.actionSpeak'),
        disabled: !isSpeaking && !hasTextContent,
        onClick: () => {
          if (isSpeaking) {
            aui.message().stopSpeaking();
          } else {
            aui.message().speak();
          }
        },
      });
    }

    return items;
  }, [
    aui,
    canReload,
    hasSpeechSynthesis,
    hasTextContent,
    isPersistedMessage,
    isReadOnly,
    isSpeaking,
    isStreaming,
    original,
    reloadModelSubItems,
    t,
  ]);

  const handleNegativeFeedbackSubmit = async () => {
    if (!original || !onSubmitFeedback) return;
    setSubmittingNeg(true);
    try {
      await onSubmitFeedback(
        original.id,
        'negative',
        negCategory,
        negComment.trim() || null,
      );
      setNegModalOpen(false);
      setNegCategory(null);
      setNegComment('');
    } finally {
      setSubmittingNeg(false);
    }
  };

  const findToolTrace = (toolCallId: string, toolName: string): AgentToolCallTraceDto => {
    const found = original?.toolCalls.find(
      (c) => (c.callId && c.callId === toolCallId) || c.name === toolName,
    );
    return (
      found ?? {
        callId: toolCallId,
        name: toolName,
        status: 'completed',
        durationMs: null,
        summary: null,
      }
    );
  };

  return (
    <MessagePrimitive.Root
      className={`agent-wb-msg-assistant${isLastMessage ? ' is-last-message' : ''}`}
      data-message-id={original?.id}
    >
      <div
        className="agent-wb-assistant-avatar"
        aria-hidden="true"
        data-aui-quote-selectable="false"
      >
        <RobotOutlined />
      </div>

      <div className="agent-wb-msg-assistant-body">
        <div className="agent-wb-msg-meta-row" data-aui-quote-selectable="false">
          <span className="agent-wb-msg-role">{t('agents.roleAssistant')}</span>
          {original?.modelSnapshot && (
            <span
              className="aui-msg-model-badge"
              data-testid={`agent-msg-model-${original.id}`}
              title={
                original.providerNameSnapshot
                  ? `${original.providerNameSnapshot} · ${original.modelSnapshot}`
                  : original.modelSnapshot
              }
            >
              {original.modelSnapshot}
            </span>
          )}
          {original?.createdAtUtc && (
            <span>{formatDateTime(original.createdAtUtc)}</span>
          )}
        </div>

        <MessagePrimitive.GroupedParts
          groupBy={groupAssistantParts}
          indicator="no-text"
        >
          {({ part, children }) => {
            switch (part.type) {
              case 'reasoning':
                return (
                  <div data-aui-quote-selectable="false">
                    <AgentReasoningDisclosure
                      text={part.text}
                      streaming={isReasoningStreaming}
                      startedAt={original?.reasoningStartedAt}
                      completedAt={original?.reasoningCompletedAt}
                    />
                  </div>
                );
              case 'group-tools':
                return (
                  <AgentGroupedToolsDisclosure
                    indices={part.indices}
                    allToolCalls={original?.toolCalls ?? []}
                  >
                    {children}
                  </AgentGroupedToolsDisclosure>
                );
              case 'tool-call': {
                const trace = findToolTrace(part.toolCallId, part.toolName);
                const isStandalone = STANDALONE_TOOL_NAMES.has(part.toolName.toLowerCase());
                if (
                  isStandalone
                  && part.status.type !== 'running'
                  && hasStructuredToolPayload(part.toolName, part.argsText, part.result, part.isError)
                ) {
                  return (
                    <StructuredToolCard
                      toolName={part.toolName}
                      argsText={part.argsText}
                      result={part.result}
                      isError={part.isError}
                      onOpenMemories={onOpenMemories}
                    />
                  );
                }
                return <AgentToolCallRow call={trace} />;
              }
              case 'text':
                return <AgentMarkdownText />;
              case 'indicator':
                return showWaitingIndicator ? (
                  <div data-aui-quote-selectable="false">
                    <AgentThinkingIndicator startedAt={original?.runStartedAt} />
                  </div>
                ) : null;
              default:
                return null;
            }
          }}
        </MessagePrimitive.GroupedParts>

        {original?.guardrailNotice && (
          <div
            className="aui-inline-notice is-guardrail"
            role="status"
            data-testid="agent-guardrail-notice"
            data-aui-quote-selectable="false"
          >
            <SafetyOutlined className="aui-inline-notice-icon" />
            <div className="aui-inline-notice-content">
              <div className="aui-inline-notice-head">
                <span className="aui-inline-notice-title">
                  {t('agents.guardrailNoticeTitle', { rule: original.guardrailNotice.ruleName })}
                </span>
                <span className="aui-inline-notice-pill">
                  {original.guardrailNotice.phase === 'PreModelCall'
                    ? t('agents.guardrailPhasePre')
                    : t('agents.guardrailPhasePost')}
                </span>
              </div>
              <div className="aui-inline-notice-desc">{original.guardrailNotice.message}</div>
            </div>
          </div>
        )}

        {original?.status === 'cancelled' && !isStreamingPlaceholder && (
          <div
            className="aui-inline-notice is-stopped"
            role="status"
            data-testid="agent-stopped-notice"
            data-aui-quote-selectable="false"
          >
            <PauseCircleOutlined className="aui-inline-notice-icon" />
            <div className="aui-inline-notice-content">
              <div className="aui-inline-notice-title">{t('agents.stoppedRunTitle')}</div>
              <div className="aui-inline-notice-desc">{t('agents.stoppedRunDesc')}</div>
            </div>
            {onContinueStoppedRun && !isReadOnly && (
              <button
                type="button"
                className="agent-wb-action-btn aui-inline-notice-cta"
                disabled={isStreaming}
                data-testid="agent-stopped-continue-btn"
                onClick={onContinueStoppedRun}
              >
                <PlayCircleOutlined />
                <span>{t('agents.stoppedRunContinue')}</span>
              </button>
            )}
          </div>
        )}

        {anomalyNotice && (
          <div
            className="aui-inline-notice is-warning"
            role="status"
            data-testid="agent-empty-or-truncated-notice"
            data-anomaly-kind={anomalyNotice.kind}
            data-aui-quote-selectable="false"
          >
            <WarningOutlined className="aui-inline-notice-icon" />
            <div className="aui-inline-notice-content">
              <div className="aui-inline-notice-title">{anomalyNotice.title}</div>
              <div className="aui-inline-notice-desc">{anomalyNotice.desc}</div>
            </div>
            {!isReadOnly && (
              <div className="aui-inline-notice-actions">
                {onContinueTruncatedRun && (
                  <button
                    type="button"
                    className="agent-wb-action-btn aui-inline-notice-cta"
                    disabled={isStreaming}
                    data-testid="agent-truncated-continue-btn"
                    onClick={onContinueTruncatedRun}
                  >
                    <PlayCircleOutlined />
                    <span>{t('agents.stoppedRunContinue')}</span>
                  </button>
                )}
                {canReload && isPersistedMessage && (
                  <button
                    type="button"
                    className="agent-wb-action-btn aui-inline-notice-cta"
                    disabled={isStreaming}
                    data-testid="agent-truncated-reload-btn"
                    onClick={() => aui.message().reload()}
                  >
                    <ReloadOutlined />
                    <span>{t('agents.actionRegenerate')}</span>
                  </button>
                )}
              </div>
            )}
          </div>
        )}

        {!isStreamingPlaceholder && (
          <div className="agent-wb-msg-footer" data-aui-quote-selectable="false">
            <div className="agent-wb-footer-left">
              <AgentBranchNavigator
                messageId={original?.id}
                branchNodes={branchNodes}
                disabled={isStreaming}
                onSwitchBranch={onSwitchBranch}
              />

              <ActionBarPrimitive.Root className="agent-wb-action-bar" hideWhenRunning>
                <Tooltip title={t('agents.actionCopy')}>
                  <ActionBarPrimitive.Copy
                    className="agent-wb-action-btn aui-action-icon-btn"
                    aria-label={t('agents.actionCopy')}
                    data-testid={`agent-copy-btn-${original?.id ?? 'msg'}`}
                  >
                    <AuiIf condition={(s) => s.message.isCopied}>
                      <CheckOutlined />
                    </AuiIf>
                    <AuiIf condition={(s) => !s.message.isCopied}>
                      <CopyOutlined />
                    </AuiIf>
                  </ActionBarPrimitive.Copy>
                </Tooltip>

                {canReload && isPersistedMessage && !isReadOnly && (
                  <Tooltip title={t('agents.actionRegenerate')}>
                    <ActionBarPrimitive.Reload
                      className="agent-wb-action-btn aui-action-icon-btn"
                      aria-label={t('agents.actionRegenerate')}
                      data-testid={`agent-reload-btn-${original?.id ?? 'msg'}`}
                    >
                      <ReloadOutlined />
                    </ActionBarPrimitive.Reload>
                  </Tooltip>
                )}

                {isPersistedMessage && onSubmitFeedback && (
                  <>
                    <Tooltip title={t('agents.actionFeedbackPositive')}>
                      {currentFeedbackRating === 'positive' ? (
                        <button
                          type="button"
                          className="agent-wb-action-btn aui-action-icon-btn is-active"
                          aria-label={t('agents.actionFeedbackPositive')}
                          data-testid={`agent-feedback-pos-${original?.id}`}
                          onClick={() => {
                            if (original && onClearFeedback) {
                              void onClearFeedback(original.id);
                            }
                          }}
                        >
                          <LikeFilled />
                        </button>
                      ) : (
                        <ActionBarPrimitive.FeedbackPositive
                          className="agent-wb-action-btn aui-action-icon-btn"
                          aria-label={t('agents.actionFeedbackPositive')}
                          data-testid={`agent-feedback-pos-${original?.id}`}
                        >
                          <LikeOutlined />
                        </ActionBarPrimitive.FeedbackPositive>
                      )}
                    </Tooltip>

                    <Tooltip title={t('agents.actionFeedbackNegative')}>
                      <button
                        type="button"
                        className={`agent-wb-action-btn aui-action-icon-btn${currentFeedbackRating === 'negative' ? ' is-active' : ''}`}
                        aria-label={t('agents.actionFeedbackNegative')}
                        data-testid={`agent-feedback-neg-${original?.id}`}
                        onClick={() => {
                          if (currentFeedbackRating === 'negative' && original && onClearFeedback) {
                            void onClearFeedback(original.id);
                            return;
                          }
                          setNegCategory(original?.feedback?.category ?? null);
                          setNegComment(original?.feedback?.comment ?? '');
                          setNegModalOpen(true);
                        }}
                      >
                        {currentFeedbackRating === 'negative' ? <DislikeFilled /> : <DislikeOutlined />}
                      </button>
                    </Tooltip>
                  </>
                )}

                {hasSpeechSynthesis && isSpeaking && (
                  <Tooltip title={t('agents.actionStopSpeaking')}>
                    <ActionBarPrimitive.StopSpeaking
                      className="agent-wb-action-btn aui-action-icon-btn is-active"
                      aria-label={t('agents.actionStopSpeaking')}
                      data-testid={`agent-stop-speak-btn-${original?.id ?? 'msg'}`}
                    >
                      <StopOutlined />
                    </ActionBarPrimitive.StopSpeaking>
                  </Tooltip>
                )}

                {moreMenuItems && moreMenuItems.length > 0 && (
                  <Dropdown
                    trigger={['click']}
                    disabled={isStreaming}
                    menu={{ items: moreMenuItems }}
                  >
                    <Tooltip title={t('agents.actionMore')}>
                      <button
                        type="button"
                        className="agent-wb-action-btn aui-action-icon-btn"
                        disabled={isStreaming}
                        aria-label={t('agents.actionMore')}
                        data-testid={`agent-more-actions-btn-${original?.id ?? 'msg'}`}
                      >
                        <EllipsisOutlined />
                      </button>
                    </Tooltip>
                  </Dropdown>
                )}
              </ActionBarPrimitive.Root>
            </div>

            <AgentMessageMetaStats
              inputTokens={original?.inputTokens ?? null}
              outputTokens={original?.outputTokens ?? null}
              isTruncated={
                anomalyNotice?.kind === 'truncated-empty'
                || anomalyNotice?.kind === 'truncated-partial'
              }
            />
          </div>
        )}
      </div>

      <Modal
        title={t('agents.feedbackModalTitle')}
        open={negModalOpen}
        confirmLoading={submittingNeg}
        okText={t('agents.actionFeedbackNegative')}
        cancelText={t('agents.actionCancel')}
        onCancel={() => setNegModalOpen(false)}
        onOk={() => {
          void handleNegativeFeedbackSubmit();
        }}
      >
        <div className="aui-feedback-modal-body">
          <div className="aui-feedback-cat-label">{t('agents.feedbackCategoryLabel')}</div>
          <div className="aui-feedback-cat-row">
            {NEGATIVE_FEEDBACK_CATEGORIES.map((cat) => (
              <button
                key={cat.key}
                type="button"
                className={`aui-feedback-cat-chip${negCategory === cat.key ? ' is-selected' : ''}`}
                data-testid={`agent-feedback-cat-${cat.key}`}
                onClick={() => setNegCategory((prev) => (prev === cat.key ? null : cat.key))}
              >
                {t(cat.labelKey)}
              </button>
            ))}
          </div>
          <Input.TextArea
            rows={3}
            maxLength={500}
            value={negComment}
            placeholder={t('agents.feedbackCommentPlaceholder')}
            data-testid="agent-feedback-comment-input"
            onChange={(e) => setNegComment(e.target.value)}
          />
        </div>
      </Modal>
    </MessagePrimitive.Root>
  );
};
