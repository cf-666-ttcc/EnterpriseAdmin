import React, { useMemo, useState } from 'react';
import { Button, Modal, Select, Space, Typography } from 'antd';
import { FileUpload } from '@/shared/components/FileComponents';
import { useI18n } from '@/shared/i18n';
import type { FilePurposeSpecDto } from '../types';

export interface FileUploadModalProps {
  purposes: FilePurposeSpecDto[];
  fileStorageEnabled: boolean;
  onClose: () => void;
  onUploaded: () => Promise<void>;
}

export const FileUploadModal: React.FC<FileUploadModalProps> = ({
  purposes,
  fileStorageEnabled,
  onClose,
  onUploaded,
}) => {
  const { t } = useI18n();
  const [uploadPurpose, setUploadPurpose] = useState('general');

  const activePurposeSpec = useMemo(
    () => purposes.find((p) => p.purpose === uploadPurpose) ?? purposes[0],
    [purposes, uploadPurpose],
  );

  return (
    <Modal
      open
      title={t('files.uploadButton')}
      width={600}
      onCancel={onClose}
      footer={<Button onClick={onClose}>{t('common.done')}</Button>}
    >
      <Space orientation="vertical" size={16} style={{ width: '100%' }}>
        <div>
          <Typography.Text style={{ marginRight: 8 }}>
            {t('files.uploadPurposeLabel')}
          </Typography.Text>
          <Select
            value={uploadPurpose}
            onChange={setUploadPurpose}
            style={{ width: 180 }}
            options={purposes
              .filter((p) => p.purpose === 'general' || p.purpose === 'avatar')
              .map((p) => ({
                value: p.purpose,
                label: p.label,
              }))}
          />
        </div>
        {activePurposeSpec && (
          <FileUpload
            purposeSpec={activePurposeSpec}
            disabled={!fileStorageEnabled}
            onUploaded={onUploaded}
          />
        )}
      </Space>
    </Modal>
  );
};
