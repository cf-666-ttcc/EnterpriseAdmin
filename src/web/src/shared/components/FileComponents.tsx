import React, { useRef, useState } from 'react';
import { Alert, Button, Image, Modal, Progress, Space, Tag, Typography } from 'antd';
import { DownloadOutlined, ReloadOutlined, UploadOutlined } from '@ant-design/icons';
import { apiRequest, downloadProtectedFile } from '@/api/client';
import { formatFileSize } from '@/shared/format';
import { formatApiErrorDescription } from '@/shared/formErrors';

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
          item.uid === uid ? { ...item, status: 'error', error: '上传文件不能为空' } : item,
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
                error: `文件超过 ${formatFileSize(spec.maxSizeBytes)} 上限`,
              }
            : item,
        ),
      );
      return;
    }

    try {
      const formData = new FormData();
      formData.append('file', file);
      const uploaded = await apiRequest<UploadedFileResult>('/api/v1/files', {
        method: 'POST',
        query: { purpose: spec.purpose },
        body: formData,
        suppressGlobalError: true,
      });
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
                error: formatApiErrorDescription(err, '上传失败'),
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
        title={`用途：${purposeSpec.label}（单文件上限 ${formatFileSize(purposeSpec.maxSizeBytes)}）`}
        description={`支持格式：${purposeSpec.allowedExtensions.join(', ')} · 默认暂存期 ${purposeSpec.retentionHours} 小时`}
      />

      <div>
        <input
          ref={inputRef}
          type="file"
          multiple
          aria-label="选择要上传的文件"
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
          选择文件上传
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
                  {item.status === 'done' && <Tag color="success">已上传</Tag>}
                  {item.status === 'uploading' && <Tag color="processing">上传中</Tag>}
                  {item.status === 'error' && <Tag color="error">失败</Tag>}
                </Space>
                {item.status === 'error' && (
                  <Button
                    size="small"
                    icon={<ReloadOutlined />}
                    onClick={() => void uploadSingle(item.uid, item.file, item.spec)}
                  >
                    重试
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
      title={`预览：${file.originalFileName}`}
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
              下载原文件
            </Button>
          )}
          <Button onClick={onClose}>关闭</Button>
        </Space>
      }
    >
      {!file.canPreview ? (
        <Alert
          type="info"
          showIcon
          title="当前文件格式或状态不支持在线预览"
          description="请点击下方按钮下载原文件查看（仅有效状态下的 PNG/JPEG 图片与 PDF 支持在线预览）。"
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
