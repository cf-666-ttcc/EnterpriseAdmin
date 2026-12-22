import React, { useEffect, useMemo, useState } from 'react';
import { App as AntdApp, Tooltip } from 'antd';
import {
  CheckOutlined,
  CloseOutlined,
  CopyOutlined,
  DownloadOutlined,
  EyeOutlined,
  FileTextOutlined,
  ZoomInOutlined,
  ZoomOutOutlined,
} from '@ant-design/icons';
import { ApiError } from '@/api/client';
import { useI18n } from '@/shared/i18n';
import { agentsApi } from '../api';
import {
  formatAttachmentSize,
  formatTextForPreview,
  getDocumentBadgeLabel,
  isImageAttachment,
  type PreviewableAttachment,
} from '../utils/attachments';

interface AgentAttachmentTileProps {
  attachment: PreviewableAttachment;
  compact?: boolean;
  onPreview?: (attachment: PreviewableAttachment) => void;
  onRemove?: () => void;
}

export const AgentAttachmentTile: React.FC<AgentAttachmentTileProps> = ({
  attachment,
  compact = false,
  onPreview,
  onRemove,
}) => {
  const { t } = useI18n();
  const isImage = isImageAttachment(attachment);
  const resolvedUrl = useMemo(() => {
    if (attachment.localPreviewUrl) return attachment.localPreviewUrl;
    if (attachment.sessionId && attachment.fileId) {
      return agentsApi.getAttachmentUrl(attachment.sessionId, attachment.fileId, false);
    }
    return null;
  }, [attachment.fileId, attachment.localPreviewUrl, attachment.sessionId]);

  const canPreview = Boolean(
    onPreview && (attachment.localFile || (attachment.sessionId && attachment.fileId)),
  );

  const handleOpen = () => {
    if (canPreview && onPreview) {
      onPreview(attachment);
    }
  };

  if (isImage && resolvedUrl) {
    return (
      <div
        className={`aui-att-image-tile${compact ? ' is-compact' : ''}`}
        data-testid={`agent-att-tile-${attachment.fileId ?? attachment.fileName}`}
      >
        <button
          type="button"
          className="aui-att-image-btn"
          aria-label={`${t('agents.attachmentPreviewAction')} ${attachment.fileName}`}
          onClick={handleOpen}
        >
          <img src={resolvedUrl} alt={attachment.fileName} loading="lazy" />
          <span className="aui-att-image-overlay">
            <EyeOutlined />
          </span>
        </button>
        {onRemove && (
          <button
            type="button"
            className="aui-att-remove-badge"
            aria-label={t('agents.actionDelete')}
            onClick={(e) => {
              e.stopPropagation();
              onRemove();
            }}
          >
            <CloseOutlined style={{ fontSize: 9 }} />
          </button>
        )}
      </div>
    );
  }

  const badge = getDocumentBadgeLabel(attachment.fileName);
  const tileContent = (
    <div
      className={`aui-att-doc-tile${canPreview ? ' is-clickable' : ' is-readonly'}`}
      data-testid={`agent-att-tile-${attachment.fileId ?? attachment.fileName}`}
    >
      <button
        type="button"
        className="aui-att-doc-main"
        disabled={!canPreview}
        aria-label={`${t('agents.attachmentPreviewAction')} ${attachment.fileName}`}
        onClick={handleOpen}
      >
        <span className="aui-att-doc-badge">
          <FileTextOutlined />
          <span>{badge}</span>
        </span>
        <span className="aui-att-doc-info">
          <span className="aui-att-doc-name" title={attachment.fileName}>
            {attachment.fileName}
          </span>
          <span className="aui-att-doc-size">
            {formatAttachmentSize(attachment.sizeBytes)}
          </span>
        </span>
      </button>
      {onRemove && (
        <button
          type="button"
          className="aui-file-chip-remove"
          aria-label={t('agents.actionDelete')}
          onClick={(e) => {
            e.stopPropagation();
            onRemove();
          }}
        >
          <CloseOutlined style={{ fontSize: 10 }} />
        </button>
      )}
    </div>
  );

  if (!canPreview && !onRemove) {
    return <Tooltip title={t('agents.attachmentLegacyUnavailable')}>{tileContent}</Tooltip>;
  }

  return tileContent;
};

interface AgentAttachmentPreviewModalProps {
  attachment: PreviewableAttachment | null;
  onClose: () => void;
}

export const AgentAttachmentPreviewModal: React.FC<AgentAttachmentPreviewModalProps> = ({
  attachment,
  onClose,
}) => {
  const { message } = AntdApp.useApp();
  const { t } = useI18n();
  const [textContent, setTextContent] = useState<string | null>(null);
  const [loadingText, setLoadingText] = useState(false);
  const [loadError, setLoadError] = useState<string | null>(null);
  const [zoomed, setZoomed] = useState(false);
  const [copied, setCopied] = useState(false);

  const isImage = attachment ? isImageAttachment(attachment) : false;

  const imageUrl = useMemo(() => {
    if (!attachment || !isImage) return null;
    if (attachment.localPreviewUrl) return attachment.localPreviewUrl;
    if (attachment.sessionId && attachment.fileId) {
      return agentsApi.getAttachmentUrl(attachment.sessionId, attachment.fileId, false);
    }
    return null;
  }, [attachment, isImage]);

  const downloadUrl = useMemo(() => {
    if (!attachment) return null;
    if (attachment.localPreviewUrl) return attachment.localPreviewUrl;
    if (attachment.sessionId && attachment.fileId) {
      return agentsApi.getAttachmentUrl(attachment.sessionId, attachment.fileId, true);
    }
    return null;
  }, [attachment]);

  useEffect(() => {
    if (!attachment) return undefined;
    const onKeyDown = (e: KeyboardEvent) => {
      if (e.key === 'Escape') {
        onClose();
      }
    };
    window.addEventListener('keydown', onKeyDown);
    return () => window.removeEventListener('keydown', onKeyDown);
  }, [attachment, onClose]);

  useEffect(() => {
    if (!attachment || isImage) {
      return undefined;
    }

    let cancelled = false;
    const controller = new AbortController();

    const load = async () => {
      setLoadingText(true);
      setLoadError(null);
      setTextContent(null);

      try {
        let raw: string;
        if (attachment.localFile) {
          raw = await attachment.localFile.text();
        } else if (attachment.sessionId && attachment.fileId) {
          raw = await agentsApi.fetchAttachmentText(
            attachment.sessionId,
            attachment.fileId,
            controller.signal,
          );
        } else {
          throw new Error(t('agents.attachmentLegacyUnavailable'));
        }

        if (!cancelled) {
          setTextContent(formatTextForPreview(attachment.fileName, attachment.contentType, raw));
        }
      } catch (err) {
        if (!cancelled && !(err instanceof ApiError && err.kind === 'aborted')) {
          const msg =
            err instanceof ApiError
              ? err.localizedMessage
              : t('agents.attachmentLoadFailed');
          setLoadError(msg);
          message.error(msg);
        }
      } finally {
        if (!cancelled) {
          setLoadingText(false);
        }
      }
    };

    void load();

    return () => {
      cancelled = true;
      controller.abort();
    };
  }, [attachment, isImage, message, t]);

  if (!attachment) return null;

  const handleCopyText = async () => {
    if (!textContent || !navigator.clipboard) return;
    await navigator.clipboard.writeText(textContent);
    setCopied(true);
    window.setTimeout(() => setCopied(false), 2000);
  };

  return (
    <div
      className="aui-preview-backdrop"
      role="dialog"
      aria-modal="true"
      aria-label={attachment.fileName}
      data-testid="agent-attachment-preview-modal"
      onClick={onClose}
    >
      <div
        className={`aui-preview-dialog${isImage ? ' is-image' : ' is-text'}`}
        onClick={(e) => e.stopPropagation()}
      >
        <div className="aui-preview-header">
          <div className="aui-preview-title-group">
            <span className="aui-preview-title" title={attachment.fileName}>
              {attachment.fileName}
            </span>
            <span className="aui-preview-meta">
              {getDocumentBadgeLabel(attachment.fileName)} · {formatAttachmentSize(attachment.sizeBytes)}
            </span>
          </div>

          <div className="aui-preview-actions">
            {isImage && (
              <button
                type="button"
                className="aui-ghost-btn"
                onClick={() => setZoomed((prev) => !prev)}
              >
                {zoomed ? <ZoomOutOutlined /> : <ZoomInOutlined />}
                <span>
                  {zoomed ? t('agents.attachmentZoomOut') : t('agents.attachmentZoomIn')}
                </span>
              </button>
            )}

            {!isImage && textContent !== null && (
              <button
                type="button"
                className="aui-ghost-btn"
                onClick={() => {
                  void handleCopyText();
                }}
              >
                {copied ? <CheckOutlined /> : <CopyOutlined />}
                <span>
                  {copied ? t('agents.actionCopied') : t('agents.attachmentCopyContent')}
                </span>
              </button>
            )}

            {downloadUrl && (
              <a
                className="aui-ghost-btn"
                href={downloadUrl}
                download={attachment.fileName}
                data-testid="agent-attachment-download-link"
              >
                <DownloadOutlined />
                <span>{t('agents.attachmentDownloadAction')}</span>
              </a>
            )}

            <button
              type="button"
              className="aui-icon-btn"
              aria-label={t('agents.attachmentClosePreview')}
              data-testid="agent-attachment-preview-close"
              onClick={onClose}
            >
              <CloseOutlined />
            </button>
          </div>
        </div>

        <div className="aui-preview-body">
          {isImage && imageUrl ? (
            <div className={`aui-preview-image-stage${zoomed ? ' is-zoomed' : ''}`}>
              <img
                src={imageUrl}
                alt={attachment.fileName}
                onClick={() => setZoomed((prev) => !prev)}
              />
            </div>
          ) : loadingText ? (
            <div className="aui-preview-loading">
              <div className="aui-skeleton-bar" style={{ width: '80%' }} />
              <div className="aui-skeleton-bar" style={{ width: '92%' }} />
              <div className="aui-skeleton-bar" style={{ width: '64%' }} />
              <span>{t('agents.attachmentLoading')}</span>
            </div>
          ) : loadError ? (
            <div className="aui-preview-error">{loadError}</div>
          ) : (
            <pre className="aui-preview-code" data-testid="agent-attachment-preview-text">
              <code>{textContent}</code>
            </pre>
          )}
        </div>
      </div>
    </div>
  );
};
