import { useState } from 'react';
import { Button, Empty, Modal, Space, Table } from 'antd';
import { ReloadOutlined } from '@ant-design/icons';
import { useQuery } from '@tanstack/react-query';
import { useDisplayFormat } from '@/app/providers/UserPreferencesContext';
import { useI18n } from '@/shared/i18n';
import { announcementsApi } from '../api';
import { announcementsKeys } from '../api/queryKeys';
import type { ReceiptReport } from '../types';

export interface AnnouncementReceiptsModalProps {
  announcementId: string;
  onClose: () => void;
}

export function AnnouncementReceiptsModal({
  announcementId,
  onClose,
}: AnnouncementReceiptsModalProps) {
  const { t } = useI18n();
  const { formatDateTime } = useDisplayFormat();
  const [page, setPage] = useState(1);
  const [pageSize, setPageSize] = useState(20);

  const receipts = useQuery({
    queryKey: announcementsKeys.receipts(announcementId, page, pageSize),
    queryFn: ({ signal }) => announcementsApi.receipts(announcementId, page, pageSize, signal),
  });

  const report = receipts.data;

  return (
    <Modal
      open
      title={t('notifications.receiptsTitle')}
      width={820}
      onCancel={onClose}
      footer={null}
    >
      <Space orientation="vertical" size={12} style={{ width: '100%' }}>
        <Button icon={<ReloadOutlined />} onClick={() => void receipts.refetch()}>
          {t('notifications.refreshReceipts')}
        </Button>
        {!receipts.isError && report && (
          <p style={{ margin: 0 }} data-testid="announcement-receipts-summary">
            {t('notifications.receiptsSummary', {
              total: report.total,
              delivered: report.delivered,
              read: report.read,
              acknowledged: report.acknowledged,
            })}
          </p>
        )}
        {!receipts.isError && (
          <Table<ReceiptReport['items'][number]>
            rowKey="userId"
            loading={receipts.isFetching}
            size="small"
            dataSource={report?.items}
            scroll={{ x: 650 }}
            locale={{ emptyText: <Empty description={t('notifications.receiptsEmpty')} /> }}
            pagination={{
              current: page,
              pageSize,
              total: report?.total,
              showSizeChanger: true,
              onChange: (p, size) => {
                setPage(p);
                setPageSize(size);
              },
            }}
            columns={[
              { title: t('notifications.receiptsColUser'), dataIndex: 'name' },
              {
                title: t('notifications.receiptsColDelivered'),
                dataIndex: 'deliveredAtUtc',
                render: (date?: string) =>
                  date ? formatDateTime(date) : t('notifications.receiptsIncomplete'),
              },
              {
                title: t('notifications.receiptsColRead'),
                dataIndex: 'readAtUtc',
                render: (date?: string) =>
                  date ? formatDateTime(date) : t('notifications.receiptsIncomplete'),
              },
              {
                title: t('notifications.receiptsColAck'),
                dataIndex: 'acknowledgedAtUtc',
                render: (date?: string) =>
                  date ? formatDateTime(date) : t('notifications.receiptsIncomplete'),
              },
            ]}
          />
        )}
      </Space>
    </Modal>
  );
}
