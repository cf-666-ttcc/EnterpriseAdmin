import React from 'react';
import { Button, Empty, Modal, Space, Tag } from 'antd';
import { DownloadOutlined } from '@ant-design/icons';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { downloadProtectedFile } from '@/api/client';
import { useDisplayFormat } from '@/app/providers/UserPreferencesContext';
import { useI18n } from '@/shared/i18n';
import { notificationsApi } from '../api';
import { announcementsKeys, notificationsKeys } from '../api/queryKeys';

export interface AnnouncementDetailModalProps {
  id: string;
  onClose: () => void;
}

export const AnnouncementDetailModal: React.FC<AnnouncementDetailModalProps> = ({
  id,
  onClose,
}) => {
  const { t } = useI18n();
  const { formatDateTime } = useDisplayFormat();
  const qc = useQueryClient();

  const detail = useQuery({
    queryKey: notificationsKeys.personal(id),
    retry: false,
    gcTime: 0,
    queryFn: ({ signal }) => notificationsApi.personal(id, signal),
  });

  const ack = useMutation({
    mutationFn: (version: string) => notificationsApi.acknowledge(id, version),
    onSuccess: () =>
      Promise.all([
        qc.invalidateQueries({ queryKey: notificationsKeys.all }),
        qc.invalidateQueries({ queryKey: announcementsKeys.all }),
      ]),
  });

  return (
    <Modal
      title={detail.data?.title ?? t('notifications.announcementDetailTitle')}
      open
      onCancel={onClose}
      loading={detail.isLoading}
      footer={null}
    >
      {detail.isError ? (
        <Empty
          image={Empty.PRESENTED_IMAGE_SIMPLE}
          description={t('notifications.loadError')}
        />
      ) : (
        detail.data && (
          <>
            <p style={{ whiteSpace: 'pre-wrap', overflowWrap: 'anywhere' }}>{detail.data.body}</p>
            <Space orientation="vertical">
              {detail.data.files.map((file) => (
                <Button
                  key={file.id}
                  icon={<DownloadOutlined />}
                  onClick={() =>
                    void downloadProtectedFile(
                      notificationsApi.attachmentUrl(id, file.id),
                      file.name,
                    )
                  }
                >
                  {file.name}
                </Button>
              ))}
              {detail.data.requireAcknowledgement &&
                (detail.data.acknowledgedAtUtc ? (
                  <Tag color="success">
                    {t('notifications.acknowledgedAt', {
                      time: formatDateTime(detail.data.acknowledgedAtUtc),
                    })}
                  </Tag>
                ) : (
                  <Button
                    type="primary"
                    loading={ack.isPending}
                    onClick={() => ack.mutate(detail.data.version)}
                  >
                    {t('notifications.acknowledgeBtn')}
                  </Button>
                ))}
            </Space>
          </>
        )
      )}
    </Modal>
  );
};
