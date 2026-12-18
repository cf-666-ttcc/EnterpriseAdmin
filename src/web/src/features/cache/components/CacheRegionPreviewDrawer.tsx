import React from 'react';
import { Alert, Button, Drawer, Empty, Skeleton, Space, Table, Tag, Typography, type TableColumnsType } from 'antd';
import { ReloadOutlined } from '@ant-design/icons';
import { useQuery } from '@tanstack/react-query';
import { useDisplayFormat } from '@/app/providers/UserPreferencesContext';
import { useI18n } from '@/shared/i18n';
import { cacheApi } from '../api';
import { cacheKeys } from '../api/queryKeys';
import type { CachePreviewItemDto, CacheRegionDto } from '../types';

export interface CacheRegionPreviewDrawerProps {
  region: CacheRegionDto | null;
  resolveRegionName: (region: CacheRegionDto) => string;
  onClose: () => void;
}

export const CacheRegionPreviewDrawer: React.FC<CacheRegionPreviewDrawerProps> = ({
  region,
  resolveRegionName,
  onClose,
}) => {
  const { t } = useI18n();
  const { formatDateTime } = useDisplayFormat();

  const query = useQuery({
    queryKey: cacheKeys.preview(region?.key ?? null),
    queryFn: ({ signal }) => cacheApi.previewRegion(region!.key, signal),
    enabled: Boolean(region),
    gcTime: 0,
    retry: false,
  });

  const columns: TableColumnsType<CachePreviewItemDto> = [
    {
      title: t('cache.previewColKey'),
      dataIndex: 'key',
      key: 'key',
      width: 180,
      render: (val: string) => <Typography.Text code>{val}</Typography.Text>,
    },
    {
      title: t('cache.previewColLabel'),
      dataIndex: 'label',
      key: 'label',
      width: 160,
    },
    {
      title: t('cache.previewColDetail'),
      dataIndex: 'detail',
      key: 'detail',
      render: (val: string | null) => val ?? '-',
    },
    {
      title: t('cache.previewColStatus'),
      dataIndex: 'status',
      key: 'status',
      width: 110,
      render: (val: string | null) => (val ? <Tag>{val}</Tag> : '-'),
    },
  ];

  const preview = query.data;

  return (
    <Drawer
      open={Boolean(region)}
      size={720}
      onClose={onClose}
      title={region ? t('cache.previewTitle', { name: resolveRegionName(region) }) : ''}
      extra={
        region && (
          <Button
            icon={<ReloadOutlined />}
            size="small"
            loading={query.isFetching}
            onClick={() => void query.refetch()}
          >
            {t('common.refresh')}
          </Button>
        )
      }
    >
      <div data-testid="cache-preview-drawer">
        {query.isLoading || query.isFetching ? (
          <Skeleton active paragraph={{ rows: 6 }} />
        ) : query.isError ? (
          <Empty
            image={Empty.PRESENTED_IMAGE_SIMPLE}
            description={t('cache.previewLoadFailed')}
          >
            <Button size="small" onClick={() => void query.refetch()}>
              {t('common.retry')}
            </Button>
          </Empty>
        ) : preview ? (
          <Space orientation="vertical" size={14} style={{ width: '100%' }}>
            <Alert
              type="info"
              showIcon
              title={preview.summary}
              description={
                <Space size={16} wrap>
                  <Typography.Text type="secondary" style={{ fontSize: 12 }}>
                    {t('cache.previewItemCount', { count: preview.itemCount })}
                  </Typography.Text>
                  <Typography.Text type="secondary" style={{ fontSize: 12 }}>
                    {t('cache.previewGeneratedAt', {
                      time: formatDateTime(preview.generatedAtUtc),
                    })}
                  </Typography.Text>
                </Space>
              }
            />
            <Table<CachePreviewItemDto>
              rowKey="key"
              size="small"
              columns={columns}
              dataSource={preview.items}
              pagination={false}
            />
          </Space>
        ) : null}
      </div>
    </Drawer>
  );
};
