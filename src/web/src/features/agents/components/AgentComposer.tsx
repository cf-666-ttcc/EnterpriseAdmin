import React, { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import {
  AuiIf,
  ComposerPrimitive,
  QueueItemPrimitive,
  unstable_useComposerInputHistory,
  useAuiState,
  WebSpeechDictationAdapter,
} from '@assistant-ui/react';
import { App as AntdApp } from 'antd';
import {
  ArrowUpOutlined,
  AudioMutedOutlined,
  AudioOutlined,
  BorderOutlined,
  CloseOutlined,
  CompassOutlined,
  FastForwardOutlined,
  HistoryOutlined,
  MessageOutlined,
  PaperClipOutlined,
  ThunderboltOutlined,
} from '@ant-design/icons';
import { useI18n } from '@/shared/i18n';
import type {
  AgentCatalogItemDto,
  AgentOperatingMode,
  AgentPageContextDto,
  AgentToolInfoDto,
} from '../types';
import { AgentAttachmentTile } from './AgentAttachments';
import {
  AgentComposerTriggers,
  type AgentSlashCommandHandlers,
  type AgentSlashSkillSummary,
} from './AgentComposerTriggers';
import { AgentModelSwitcher, type AgentModelSwitcherProps } from './AgentModelSwitcher';
import { clearStoredComposerDraft, useComposerDraft } from '../hooks/useComposerDraft';
import {
  isAllowedAgentAttachmentFile,
  isImageAttachment,
  type PreviewableAttachment,
} from '../utils/attachments';

interface AgentComposerProps {
  sessionId?: string | null;
  isStreaming: boolean;
  isReadOnly: boolean;
  readOnlyTitle?: string | null;
  readOnlyDescription: string | null;
  readOnlyPlaceholder?: string | null;
  canCreateNewSession: boolean;
  pendingFiles: File[];
  modelSwitcher?: AgentModelSwitcherProps;
  agentMode?: AgentOperatingMode;
  modeSwitching?: boolean;
  availableTools?: AgentToolInfoDto[];
  availableAgents?: AgentCatalogItemDto[];
  availableSkills?: AgentSlashSkillSummary[];
  pageContext?: AgentPageContextDto | null;
  slashHandlers?: AgentSlashCommandHandlers;
  onToggleAgentMode?: () => void;
  onPendingFilesChange: React.Dispatch<React.SetStateAction<File[]>>;
  onPreviewAttachment: (attachment: PreviewableAttachment) => void;
  onOpenNewSession: () => void;
}

function normalizeClipboardFile(file: File): File {
  if (file.name && file.name !== 'image.png' && file.name !== 'blob') {
    return file;
  }
  const ext = file.type === 'image/jpeg' ? '.jpg' : '.png';
  const stamp = new Date().toISOString().replace(/[-:T.]/g, '').slice(0, 14);
  return new File([file], `screenshot-${stamp}${ext}`, {
    type: file.type || 'image/png',
    lastModified: Date.now(),
  });
}

export const AgentComposer: React.FC<AgentComposerProps> = ({
  sessionId = null,
  isStreaming,
  isReadOnly,
  readOnlyTitle,
  readOnlyDescription,
  readOnlyPlaceholder,
  canCreateNewSession,
  pendingFiles,
  modelSwitcher,
  agentMode,
  modeSwitching,
  availableTools,
  availableAgents,
  availableSkills,
  pageContext,
  slashHandlers,
  onToggleAgentMode,
  onPendingFilesChange,
  onPreviewAttachment,
  onOpenNewSession,
}) => {
  const { t } = useI18n();
  const { message } = AntdApp.useApp();
  const fileInputRef = useRef<HTMLInputElement | null>(null);
  const [isDragOver, setIsDragOver] = useState(false);
  const textLength = useAuiState((s) => s.composer.text.length);
  const hasComposerText = useAuiState((s) => s.composer.text.trim().length > 0);
  const queueCount = useAuiState((s) => s.composer.queue.length);
  const inputHistory = unstable_useComposerInputHistory();
  const { restorableDraft, restoreDraft, dismissDraft } = useComposerDraft(sessionId, isReadOnly);
  const dictationSupported =
    typeof window !== 'undefined' && WebSpeechDictationAdapter.isSupported();

  const addIncomingFiles = useCallback(
    (incoming: File[]) => {
      if (isStreaming || isReadOnly || incoming.length === 0) return;

      const validFiles: File[] = [];
      let rejectedCount = 0;
      for (const file of incoming) {
        if (isAllowedAgentAttachmentFile(file)) {
          validFiles.push(file);
        } else {
          rejectedCount += 1;
        }
      }

      if (rejectedCount > 0) {
        message.warning(t('agents.attachmentUnsupportedType'));
      }
      if (validFiles.length === 0) return;

      onPendingFilesChange((prev) => {
        const merged = [...prev, ...validFiles].slice(0, 2);
        if (prev.length + validFiles.length > 2) {
          message.warning(t('agents.attachmentLimitWarning'));
        }
        return merged;
      });
    },
    [isReadOnly, isStreaming, message, onPendingFilesChange, t],
  );

  const pendingPreviewItems = useMemo<PreviewableAttachment[]>(
    () =>
      pendingFiles.map((file, idx) => {
        const isImg = isImageAttachment({
          kind: file.type.startsWith('image/') ? 'image' : 'text',
          contentType: file.type,
          fileName: file.name,
        });
        return {
          fileName: file.name,
          contentType: file.type || (isImg ? 'image/png' : 'text/plain'),
          sizeBytes: file.size,
          kind: isImg ? 'image' : 'text',
          sha256Prefix: `local-${idx}-${file.size}`,
          localFile: file,
          localPreviewUrl:
            typeof URL !== 'undefined' && typeof URL.createObjectURL === 'function'
              ? URL.createObjectURL(file)
              : undefined,
        };
      }),
    [pendingFiles],
  );

  useEffect(() => {
    return () => {
      if (typeof URL !== 'undefined' && typeof URL.revokeObjectURL === 'function') {
        for (const item of pendingPreviewItems) {
          if (item.localPreviewUrl) {
            URL.revokeObjectURL(item.localPreviewUrl);
          }
        }
      }
    };
  }, [pendingPreviewItems]);

  const handlePaste = useCallback(
    (e: React.ClipboardEvent<HTMLTextAreaElement>) => {
      if (isStreaming || isReadOnly) return;
      const items = Array.from(e.clipboardData?.items ?? []);
      const files: File[] = [];
      for (const item of items) {
        if (item.kind === 'file') {
          const rawFile = item.getAsFile();
          if (rawFile) {
            files.push(normalizeClipboardFile(rawFile));
          }
        }
      }
      if (files.length > 0) {
        e.preventDefault();
        addIncomingFiles(files);
      }
    },
    [addIncomingFiles, isReadOnly, isStreaming],
  );

  const handleDragOver = useCallback(
    (e: React.DragEvent<HTMLFormElement>) => {
      if (isStreaming || isReadOnly) return;
      if (Array.from(e.dataTransfer.types).includes('Files')) {
        e.preventDefault();
        setIsDragOver(true);
      }
    },
    [isReadOnly, isStreaming],
  );

  const handleDragLeave = useCallback((e: React.DragEvent<HTMLFormElement>) => {
    if (!e.currentTarget.contains(e.relatedTarget as Node | null)) {
      setIsDragOver(false);
    }
  }, []);

  const handleDrop = useCallback(
    (e: React.DragEvent<HTMLFormElement>) => {
      e.preventDefault();
      setIsDragOver(false);
      if (isStreaming || isReadOnly) return;
      const dropped = Array.from(e.dataTransfer.files ?? []);
      if (dropped.length > 0) {
        addIncomingFiles(dropped);
      }
    },
    [addIncomingFiles, isReadOnly, isStreaming],
  );

  return (
    <div>
      {isReadOnly && readOnlyDescription && (
        <div
          className="aui-readonly-banner"
          role="alert"
          data-testid="agent-session-readonly-alert"
        >
          <div>
            <div className="aui-readonly-banner-title">
              {readOnlyTitle ?? t('agents.sessionProviderUnavailableTitle')}
            </div>
            <div>{readOnlyDescription}</div>
          </div>
          <button
            type="button"
            className="aui-send-btn"
            disabled={!canCreateNewSession}
            onClick={onOpenNewSession}
          >
            {t('agents.actionNewSession')}
          </button>
        </div>
      )}

      {restorableDraft && !isReadOnly && (
        <div
          className="aui-draft-banner"
          role="status"
          data-testid="agent-draft-restore-banner"
        >
          <span className="aui-draft-banner-text">
            <HistoryOutlined />
            <span>{t('agents.draftRestoreNotice')}</span>
            <span className="aui-draft-banner-preview">{restorableDraft}</span>
          </span>
          <span className="aui-draft-banner-actions">
            <button
              type="button"
              className="aui-draft-btn is-primary"
              data-testid="agent-draft-restore-btn"
              onClick={restoreDraft}
            >
              {t('agents.draftRestoreAction')}
            </button>
            <button
              type="button"
              className="aui-draft-btn"
              data-testid="agent-draft-dismiss-btn"
              onClick={dismissDraft}
            >
              {t('agents.draftDismissAction')}
            </button>
          </span>
        </div>
      )}

      <input
        ref={fileInputRef}
        type="file"
        multiple
        accept=".png,.jpg,.jpeg,.txt,.log,.json"
        style={{ display: 'none' }}
        onChange={(e) => {
          const chosen = Array.from(e.target.files ?? []);
          e.target.value = '';
          addIncomingFiles(chosen);
        }}
      />

      <ComposerPrimitive.TriggerPopoverRoot>
        <ComposerPrimitive.Root
          className={`agent-wb-composer${isDragOver ? ' is-drag-over' : ''}`}
          onDragOver={handleDragOver}
          onDragLeave={handleDragLeave}
          onDrop={handleDrop}
          onSubmit={() => {
            clearStoredComposerDraft(sessionId);
          }}
        >
          {isDragOver && (
            <div className="aui-drop-banner">{t('agents.attachmentDropHint')}</div>
          )}

          {queueCount > 0 && (
            <div className="aui-queue-strip" data-testid="agent-composer-queue">
              <div className="aui-queue-header">
                {t('agents.queueHeader', { count: queueCount })}
              </div>
              <div className="aui-queue-list">
                <ComposerPrimitive.Queue>
                  {({ queueItem }) => (
                    <div
                      key={queueItem.id}
                      className="aui-queue-item"
                      data-testid="agent-queue-item"
                    >
                      <span className="aui-queue-item-text">
                        <QueueItemPrimitive.Text />
                      </span>
                      <span className="aui-queue-item-actions">
                        <QueueItemPrimitive.Steer
                          className="aui-queue-action-btn"
                          title={t('agents.queueSteerAction')}
                          data-testid="agent-queue-steer-btn"
                        >
                          <FastForwardOutlined />
                          <span>{t('agents.queueSteerAction')}</span>
                        </QueueItemPrimitive.Steer>
                        <QueueItemPrimitive.Remove
                          className="aui-icon-btn"
                          style={{ width: 20, height: 20 }}
                          aria-label={t('agents.queueRemoveAria')}
                          title={t('agents.queueRemoveAria')}
                          data-testid="agent-queue-remove-btn"
                        >
                          <CloseOutlined style={{ fontSize: 10 }} />
                        </QueueItemPrimitive.Remove>
                      </span>
                    </div>
                  )}
                </ComposerPrimitive.Queue>
              </div>
            </div>
          )}

          <ComposerPrimitive.Quote
            className="aui-quote-preview"
            data-testid="agent-composer-quote"
          >
            <MessageOutlined className="aui-quote-preview-icon" />
            <ComposerPrimitive.QuoteText className="aui-quote-preview-text" />
            <ComposerPrimitive.QuoteDismiss
              className="aui-icon-btn"
              style={{ width: 22, height: 22, flexShrink: 0 }}
              aria-label={t('agents.quoteDismissAria')}
              title={t('agents.quoteDismissAria')}
              data-testid="agent-quote-dismiss-btn"
            >
              <CloseOutlined style={{ fontSize: 10 }} />
            </ComposerPrimitive.QuoteDismiss>
          </ComposerPrimitive.Quote>

          {pendingPreviewItems.length > 0 && (
            <div className="aui-att-strip" data-testid="agent-composer-attachments">
              {pendingPreviewItems.map((item, idx) => (
                <AgentAttachmentTile
                  key={`${item.fileName}-${idx}`}
                  attachment={item}
                  compact
                  onPreview={onPreviewAttachment}
                  onRemove={() =>
                    onPendingFilesChange((prev) => prev.filter((_, i) => i !== idx))
                  }
                />
              ))}
            </div>
          )}

          <AgentComposerTriggers
            disabled={isReadOnly}
            isStreaming={isStreaming}
            availableTools={availableTools}
            availableAgents={availableAgents}
            availableSkills={availableSkills}
            pageContext={pageContext}
            slashHandlers={slashHandlers}
          />

          <ComposerPrimitive.Input
            className="agent-wb-composer-input"
            submitMode="ctrlEnter"
            rows={2}
            maxLength={8000}
            disabled={isReadOnly}
            onPaste={handlePaste}
            {...inputHistory}
            placeholder={
              isReadOnly
                ? (readOnlyPlaceholder ?? t('agents.inputReadOnlyPlaceholder'))
                : t('agents.inputPlaceholder')
            }
          />

          <div className="agent-wb-composer-toolbar">
            <div className="agent-wb-composer-left">
              <button
                type="button"
                className="aui-ghost-btn"
                disabled={isStreaming || isReadOnly || pendingFiles.length >= 2}
                aria-label={t('agents.actionAttachFile')}
                title={t('agents.attachmentPasteHint')}
                data-testid="agent-attach-btn"
                onClick={() => fileInputRef.current?.click()}
              >
                <PaperClipOutlined />
                <span className="aui-attach-label">{t('agents.actionAttachFile')}</span>
                {pendingFiles.length > 0 && (
                  <span className="aui-attach-count-badge" data-testid="agent-attach-count">
                    {`${pendingFiles.length}/2`}
                  </span>
                )}
              </button>

              {modelSwitcher && (
                <AgentModelSwitcher
                  {...modelSwitcher}
                  side="top"
                  align="start"
                />
              )}

              {agentMode && onToggleAgentMode && (
                <button
                  type="button"
                  className={`aui-mode-btn${agentMode === 'plan' ? ' is-plan' : ''}`}
                  disabled={isStreaming || isReadOnly || modeSwitching}
                  aria-label={t('agents.modeToggleAria')}
                  aria-pressed={agentMode === 'plan'}
                  title={
                    agentMode === 'plan'
                      ? t('agents.modePlanTooltip')
                      : t('agents.modeExecuteTooltip')
                  }
                  data-testid="agent-mode-toggle-btn"
                  data-mode={agentMode}
                  onClick={onToggleAgentMode}
                >
                  {agentMode === 'plan' ? <CompassOutlined /> : <ThunderboltOutlined />}
                  <span>
                    {agentMode === 'plan' ? t('agents.modePlan') : t('agents.modeExecute')}
                  </span>
                </button>
              )}
            </div>

            <div className="agent-wb-composer-right">
              {textLength >= 6000 && (
                <span
                  className={`aui-char-counter${textLength >= 7500 ? ' is-near-limit' : ''}`}
                  data-testid="agent-composer-char-counter"
                >
                  {t('agents.composerCharCounter', { count: textLength, max: 8000 })}
                </span>
              )}
              <span className="agent-wb-shortcut-hint">
                {t('agents.composerShortcutHint')}
              </span>

              {dictationSupported && !isReadOnly && (
                <>
                  <AuiIf condition={(s) => s.composer.dictation == null}>
                    <ComposerPrimitive.Dictate
                      className="aui-icon-btn"
                      aria-label={t('agents.actionDictate')}
                      title={t('agents.actionDictate')}
                      data-testid="agent-dictate-btn"
                    >
                      <AudioOutlined />
                    </ComposerPrimitive.Dictate>
                  </AuiIf>
                  <AuiIf condition={(s) => s.composer.dictation != null}>
                    <ComposerPrimitive.StopDictation
                      className="aui-icon-btn is-dictating"
                      aria-label={t('agents.actionStopDictation')}
                      title={t('agents.actionStopDictation')}
                      data-testid="agent-stop-dictate-btn"
                    >
                      <AudioMutedOutlined />
                    </ComposerPrimitive.StopDictation>
                  </AuiIf>
                </>
              )}

              <AuiIf condition={(s) => s.thread.isRunning}>
                {hasComposerText && !isReadOnly && (
                  <ComposerPrimitive.Send
                    className="aui-queue-send-btn"
                    data-testid="agent-queue-send-btn"
                  >
                    <ArrowUpOutlined />
                    <span>{t('agents.queueAddAction')}</span>
                  </ComposerPrimitive.Send>
                )}
                <ComposerPrimitive.Cancel
                  className="aui-cancel-btn"
                  data-testid="agent-cancel-btn"
                >
                  <BorderOutlined style={{ fontSize: 11 }} />
                  <span>{t('agents.actionStop')}</span>
                </ComposerPrimitive.Cancel>
              </AuiIf>
              <AuiIf condition={(s) => !s.thread.isRunning}>
                <ComposerPrimitive.Send
                  className="aui-send-btn"
                  disabled={isReadOnly}
                  data-testid="agent-send-btn"
                >
                  <ArrowUpOutlined />
                  <span>{t('agents.actionSend')}</span>
                </ComposerPrimitive.Send>
              </AuiIf>
            </div>
          </div>
        </ComposerPrimitive.Root>
      </ComposerPrimitive.TriggerPopoverRoot>
    </div>
  );
};
