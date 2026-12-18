import React, { useRef, useState } from 'react';
import { Alert, Button, Image, Modal, Progress, Space, Tag, Typography } from 'antd';
import { DownloadOutlined, ReloadOutlined, UploadOutlined } from '@ant-design/icons';
import { downloadProtectedFile } from '@/api/client';
import {
  createFileUploadBodySerializer,
  openapiClient,
  unwrapOpenApi,
} from '@/api/openapiClient';
import { formatFileSize } from '@/shared/utils/format';
import { formatApiErrorDescription } from '@/shared/utils/formErrors';
import { useI18n } from '@/shared/i18n';

export interface UploadedFileResult {
  id: string;
  originalFileName: string;
  contentType: string;
  sizeBytes: number;
  createdAtUtc: string;
  purpose: string;
}

export interface UploadPurposeSpec {
  purpose: string;
  label: string;
  maxSizeBytes: number;
  allowedExtensions: string[];
  retentionHours: number;
}

export interface PreviewableFile {
  id: string;
  originalFileName: string;
  contentType: string;
  status: string;
  canPreview: boolean;
}

interface UploadQueueItem {
  uid: string;
  file: File;
  spec: UploadPurposeSpec;
  status: 'uploading' | 'done' | 'error';
  error?: string;
  uploaded?: UploadedFileResult;
}

export interface FileUploadProps {
  purposeSpec: UploadPurposeSpec;
  disabled?: boolean;
  onUploaded?: (file: UploadedFileResult) => void;
}

export const FileUpload: React.FC<FileUploadProps> = ({
  purposeSpec,
  disabled = false,
  onUploaded,
}) => {
  const { t } = useI18n();
  const inputRef = useRef<HTMLInputElement | null>(null);
  const [queue, setQueue] = useState<UploadQueueItem[]>([]);

  const uploadSingle = async (uid: string, file: File, spec: UploadPurposeSpec) => {
    setQueue((prev) =>
      prev.map((item) =>
        item.uid === uid ? { ...item, status: 'uploading', error: undefined } : item,
      ),
    );

    if (file.size <= 0) {
      setQueue((prev) =>
        prev.map((item) =>
          item.uid === uid ? { ...item, status: 'error', error: t('common.fileEmptyError') } : item,
        ),
      );
      return;
    }

    if (file.size > spec.maxSizeBytes) {
      setQueue((prev) =>
        prev.map((item) =>
          item.uid === uid
            ? {
                ...item,
                status: 'error',
                error: t('common.fileTooLargeError', { limit: formatFileSize(spec.maxSizeBytes) }),
              }
            : item,
        ),
      );
      return;
    }

    try {
      const uploaded = await unwrapOpenApi<UploadedFileResult>(
        openapiClient.POST('/api/v1/files', {
          params: { query: { purpose: spec.purpose } },
          body: { file: file as unknown as string },
          bodySerializer: createFileUploadBodySerializer(file),
        }),
        'POST',
      );
      setQueue((prev) =>
        prev.map((item) =>
          item.uid === uid ? { ...item, status: 'done', uploaded, error: undefined } : item,
        ),
      );
      onUploaded?.(uploaded);
    } catch (err) {
      setQueue((prev) =>
        prev.map((item) =>
          item.uid === uid
            ? {
                ...item,
                status: 'error',
                error: formatApiErrorDescription(err, t('common.fileUploadFailed')),
              }
            : item,
        ),
      );
    }
  };

  const handleSelectFiles = (event: React.ChangeEvent<HTMLInputElement>) => {
    const selected = Array.from(event.target.files ?? []);
    event.target.value = '';
    if (selected.length === 0) return;

    const batch: UploadQueueItem[] = selected.map((file, idx) => ({
      uid: `${Date.now()}-${idx}-${file.name}`,
      file,
      spec: purposeSpec,
      status: 'uploading',
    }));
    setQueue((prev) => [...batch, ...prev]);

    for (const item of batch) {
      void uploadSingle(item.uid, item.file, item.spec);
    }
  };

  return (
    <Space orientation="vertical" size={12} style={{ width: '100%' }}>
      <Alert
        type="info"
        showIcon
        title={t('common.filePurposeTitle', {
          label: purposeSpec.label,
          limit: formatFileSize(purposeSpec.maxSizeBytes),
        })}
        description={t('common.filePurposeDesc', {
          extensions: purposeSpec.allowedExtensions.join(', '),
          hours: purposeSpec.retentionHours,
        })}
      />

      <div>
        <input
          ref={inputRef}
          type="file"
          multiple
          aria-label={t('common.fileSelectLabel')}
          accept={purposeSpec.allowedExtensions.join(',')}
          style={{ display: 'none' }}
          onChange={handleSelectFiles}
        />
        <Button
          type="primary"
          icon={<UploadOutlined />}
          disabled={disabled}
          onClick={() => inputRef.current?.click()}
        >
          {t('common.fileSelectButton')}
        </Button>
      </div>

      {queue.length > 0 && (
        <Space orientation="vertical" size={8} style={{ width: '100%' }}>
          {queue.map((item) => (
            <div
              key={item.uid}
              style={{
                border: '1px solid rgba(128, 128, 128, 0.2)',
                borderRadius: 6,
                padding: '8px 12px',
              }}
            >
              <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', gap: 8 }}>
                <Space size={8} wrap>
                  <Typography.Text strong>{item.file.name}</Typography.Text>
                  <Typography.Text type="secondary" style={{ fontSize: 12 }}>
                    {formatFileSize(item.file.size)}
                  </Typography.Text>
                  {item.status === 'done' && <Tag color="success">{t('common.fileStatusDone')}</Tag>}
                  {item.status === 'uploading' && <Tag color="processing">{t('common.fileStatusUploading')}</Tag>}
                  {item.status === 'error' && <Tag color="error">{t('common.fileStatusError')}</Tag>}
                </Space>
                {item.status === 'error' && (
                  <Button
                    size="small"
                    icon={<ReloadOutlined />}
                    onClick={() => void uploadSingle(item.uid, item.file, item.spec)}
                  >
                    {t('common.retry')}
                  </Button>
                )}
              </div>
              {item.status === 'uploading' && <Progress percent={60} status="active" showInfo={false} size="small" />}
              {item.status === 'error' && item.error && (
                <Typography.Text type="danger" style={{ fontSize: 12 }}>
                  {item.error}
                </Typography.Text>
              )}
            </div>
          ))}
        </Space>
      )}
    </Space>
  );
};

export interface FilePreviewProps {
  file: PreviewableFile | null;
  onClose: () => void;
}

export const FilePreview: React.FC<FilePreviewProps> = ({ file, onClose }) => {
  const { t } = useI18n();
  const [downloading, setDownloading] = useState(false);
  if (!file) return null;
  const previewSrc = `/api/v1/files/${encodeURIComponent(file.id)}/preview`;
  const downloadSrc = `/api/v1/files/${encodeURIComponent(file.id)}/download`;
  const isImage = file.contentType.startsWith('image/');
  const isPdf = file.contentType === 'application/pdf';

  const handleDownload = async () => {
    setDownloading(true);
    try {
      await downloadProtectedFile(downloadSrc, file.originalFileName);
    } catch {
      // Global error toast is handled inside downloadProtectedFile
    } finally {
      setDownloading(false);
    }
  };

  return (
    <Modal
      open={Boolean(file)}
      title={t('common.filePreviewTitle', { name: file.originalFileName })}
      width={760}
      onCancel={onClose}
      footer={
        <Space>
          {file.status === 'Active' && (
            <Button
              type="primary"
              icon={<DownloadOutlined />}
              loading={downloading}
              onClick={() => void handleDownload()}
            >
              {t('common.fileDownloadOriginal')}
            </Button>
          )}
          <Button onClick={onClose}>{t('common.close')}</Button>
        </Space>
      }
    >
      {!file.canPreview ? (
        <Alert
          type="info"
          showIcon
          title={t('common.filePreviewUnsupportedTitle')}
          description={t('common.filePreviewUnsupportedDesc')}
        />
      ) : isImage ? (
        <div style={{ textAlign: 'center' }}>
          <Image src={previewSrc} alt={file.originalFileName} style={{ maxHeight: 480 }} />
        </div>
      ) : isPdf ? (
        <iframe
          title={file.originalFileName}
          src={previewSrc}
          style={{ width: '100%', height: 520, border: '1px solid #d9d9d9', borderRadius: 4 }}
        />
      ) : null}
    </Modal>
  );
};
