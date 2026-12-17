import React from 'react';
import { ProCard } from '@ant-design/pro-components/card';
import { Alert, Button, Empty, Skeleton, Space, Tag, Typography } from 'antd';
import { NotificationOutlined, ReloadOutlined } from '@ant-design/icons';
import { useQuery } from '@tanstack/react-query';
import { Link } from 'react-router-dom';
import { useAuth } from '@/app/AuthContext';
import { useDisplayFormat } from '@/app/UserPreferencesContext';
import { formatApiErrorDescription } from '@/shared/formErrors';
import { useI18n } from '@/shared/i18n';
import { notificationsApi } from './api';
import { notificationsKeys } from './queryKeys';

export const RecentAnnouncementsCard: React.FC = () => {
  const { t } = useI18n();
  const { isModuleEnabled } = useAuth();
  const { formatDateTime } = useDisplayFormat();
  const enabled = isModuleEnabled('announcements');

  const query = useQuery({
    queryKey: notificationsKeys.recentAnnouncements,
    queryFn: ({ signal }) => notificationsApi.recentAnnouncements(5, signal),
    enabled,
    retry: false,
  });

  if (!enabled) return null;

  return (
    <ProCard
      data-testid="dashboard-card-recent-announcements"
      title={
        <Space size={6}>
          <NotificationOutlined />
          <span>{t('notifications.cardRecentTitle')}</span>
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
          data-testid="dashboard-card-recent-announcements-error"
          title={t('notifications.cardRecentError')}
          description={formatApiErrorDescription(query.error)}
          action={
            <Button
              size="small"
              data-testid="dashboard-card-recent-announcements-retry"
              onClick={() => void query.refetch()}
            >
              {t('common.retry')}
            </Button>
          }
        />
      ) : !query.data || query.data.length === 0 ? (
        <Empty
          image={Empty.PRESENTED_IMAGE_SIMPLE}
          description={t('notifications.cardRecentEmpty')}
        />
      ) : (
        <Space orientation="vertical" size={8} style={{ width: '100%' }}>
          {query.data.map((item) => (
            <div
              key={item.id}
              style={{
                display: 'flex',
                justifyContent: 'space-between',
                alignItems: 'center',
                gap: 8,
              }}
            >
              <Space size={6} style={{ minWidth: 0 }}>
                {item.requireAcknowledgement && !item.acknowledgedAtUtc && (
                  <Tag color="gold">{t('notifications.pendingTag')}</Tag>
                )}
                <Link
                  to={`/notifications?announcement=${encodeURIComponent(item.id)}`}
                  style={{ overflow: 'hidden', textOverflow: 'ellipsis', whiteSpace: 'nowrap' }}
                >
                  {item.title}
                </Link>
              </Space>
              <Typography.Text type="secondary" style={{ fontSize: 12, flexShrink: 0 }}>
                {formatDateTime(item.publishedAtUtc)}
              </Typography.Text>
            </div>
          ))}
        </Space>
      )}
    </ProCard>
  );
};

export default RecentAnnouncementsCard;
