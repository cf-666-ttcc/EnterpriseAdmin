import React from 'react';
import { ProCard } from '@ant-design/pro-components/card';
import { Alert, Button, Empty, Skeleton, Space, Tag, Typography } from 'antd';
import { BellOutlined, ReloadOutlined } from '@ant-design/icons';
import { useQuery } from '@tanstack/react-query';
import { Link } from 'react-router-dom';
import { useAuth } from '@/app/AuthContext';
import { useDisplayFormat } from '@/app/UserPreferencesContext';
import { formatApiErrorDescription } from '@/shared/formErrors';
import { useI18n } from '@/shared/i18n';
import { isSafeInternalPath } from '@/shared/navigation';
import { notificationsApi } from './api';
import { notificationTitle } from './notificationTitle';
import { notificationsKeys } from './queryKeys';

export const PendingAckCard: React.FC = () => {
  const { t } = useI18n();
  const { isModuleEnabled } = useAuth();
  const { formatDateTime } = useDisplayFormat();
  const enabled = isModuleEnabled('announcements');

  const query = useQuery({
    queryKey: notificationsKeys.pendingCard,
    queryFn: ({ signal }) => notificationsApi.list(1, 5, signal, 'pending'),
    enabled,
    retry: false,
  });

  if (!enabled) return null;

  const items = query.data?.items ?? [];

  return (
    <ProCard
      data-testid="dashboard-card-pending-ack"
      title={
        <Space size={6}>
          <BellOutlined />
          <span>{t('notifications.cardPendingTitle')}</span>
          {!query.isLoading && !query.isError && query.data && query.data.total > 0 && (
            <Tag color="gold">
              {t('notifications.cardPendingBadge', { count: query.data.total })}
            </Tag>
          )}
        </Space>
      }
      extra={
        <Space size={4}>
          <Button
            type="text"
            size="small"
            aria-label={t('common.refresh')}
            icon={<ReloadOutlined />}
            loading={query.isFetching}
            onClick={() => void query.refetch()}
          />
          <Link to="/notifications">{t('common.viewAll')}</Link>
        </Space>
      }
    >
      {query.isLoading ? (
        <Skeleton active paragraph={{ rows: 3 }} />
      ) : query.isError ? (
        <Alert
          type="error"
          showIcon
          data-testid="dashboard-card-pending-ack-error"
          title={t('notifications.cardPendingError')}
          description={formatApiErrorDescription(query.error)}
          action={
            <Button
              size="small"
              data-testid="dashboard-card-pending-ack-retry"
              onClick={() => void query.refetch()}
            >
              {t('common.retry')}
            </Button>
          }
        />
      ) : items.length === 0 ? (
        <Empty
          image={Empty.PRESENTED_IMAGE_SIMPLE}
          description={t('notifications.cardPendingEmpty')}
        />
      ) : (
        <Space orientation="vertical" size={8} style={{ width: '100%' }}>
          {items.map((item) => {
            const target = isSafeInternalPath(item.linkUrl) ? item.linkUrl : '/notifications';
            return (
              <div
                key={item.id}
                style={{
                  display: 'flex',
                  justifyContent: 'space-between',
                  alignItems: 'center',
                  gap: 8,
                }}
              >
                <Link
                  to={target}
                  style={{ overflow: 'hidden', textOverflow: 'ellipsis', whiteSpace: 'nowrap' }}
                >
                  {notificationTitle(item)}
                </Link>
                <Typography.Text type="secondary" style={{ fontSize: 12, flexShrink: 0 }}>
                  {formatDateTime(item.createdAtUtc)}
                </Typography.Text>
              </div>
            );
          })}
        </Space>
      )}
    </ProCard>
  );
};

export default PendingAckCard;
