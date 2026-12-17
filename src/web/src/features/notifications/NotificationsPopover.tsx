import { ProList } from '@ant-design/pro-components/list';
import React, { useState } from 'react';
import { Badge, Button, Empty, Popover, Typography } from 'antd';
import { BellOutlined, CheckOutlined } from '@ant-design/icons';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useNavigate } from 'react-router-dom';
import { useDisplayFormat, useUserPreferences } from '@/app/UserPreferencesContext';
import { useI18n } from '@/shared/i18n';
import { isSafeInternalPath } from '@/shared/navigation';
import { notificationsApi } from './api';
import { notificationTitle } from './notificationTitle';
import { notificationsKeys } from './queryKeys';
import type { NotificationDto } from './types';

export const NotificationsPopover: React.FC = () => {
  const { t } = useI18n();
  const [open, setOpen] = useState(false);
  const navigate = useNavigate();
  const qc = useQueryClient();
  const { preferences, isLoading } = useUserPreferences();
  const { formatDateTime } = useDisplayFormat();
  const remindersEnabled = !isLoading && preferences?.notifications.effective.inAppEnabled !== false;

  const unreadQuery = useQuery({
    queryKey: notificationsKeys.unreadCount,
    queryFn: ({ signal }) => notificationsApi.getUnreadCount(signal),
    enabled: remindersEnabled,
    refetchInterval: remindersEnabled ? 30_000 : false,
    refetchIntervalInBackground: false,
  });

  const listQuery = useQuery({
    queryKey: notificationsKeys.popover,
    queryFn: ({ signal }) => notificationsApi.list(1, 5, signal),
    enabled: open,
    // Always fetch fresh items when user opens the popover
    staleTime: 0,
  });

  const markReadMutation = useMutation({
    mutationFn: (id: string) => notificationsApi.markRead(id),
    onSuccess: async () => {
      await qc.invalidateQueries({ queryKey: notificationsKeys.all });
    },
  });

  const handleItemClick = (item: NotificationDto) => {
    if (!item.isRead) {
      markReadMutation.mutate(item.id);
    }
    setOpen(false);
    if (isSafeInternalPath(item.linkUrl)) {
      navigate(item.linkUrl);
    }
  };

  const content = (
    <div style={{ width: 'min(340px, calc(100vw - 56px))' }}>
      <div
        style={{
          display: 'flex',
          justifyContent: 'space-between',
          alignItems: 'center',
          marginBottom: 8,
        }}
      >
        <Typography.Text strong>{t('notifications.popoverTitle')}</Typography.Text>
        <Button
          type="link"
          size="small"
          onClick={() => {
            setOpen(false);
            navigate('/notifications');
          }}
        >
          {t('common.viewAll')}
        </Button>
      </div>

      <ProList<NotificationDto>
        className="compact-list"
        rowKey="id"
        size="small"
        cardProps={false}
        toolBarRender={false}
        split
        loading={listQuery.isLoading}
        dataSource={listQuery.data?.items ?? []}
        locale={{
          emptyText: (
            <Empty image={Empty.PRESENTED_IMAGE_SIMPLE} description={t('notifications.popoverEmpty')} />
          ),
        }}
        onItem={(item) => ({
          className: item.isRead ? undefined : 'notification-unread-item',
          onClick: () => handleItemClick(item),
        })}
        columns={[
          {
            listSlot: 'title',
            dataIndex: 'title',
            render: (_, item) => (
              <button
                type="button"
                className="list-title-button"
                style={{ fontWeight: item.isRead ? 400 : 600 }}
              >
                {notificationTitle(item)}
              </button>
            ),
          },
          {
            listSlot: 'description',
            dataIndex: 'createdAtUtc',
            render: (_, item) => formatDateTime(item.createdAtUtc),
          },
          {
            listSlot: 'actions',
            key: 'read',
            render: (_, item) =>
              item.isRead ? null : (
                <Button
                  aria-label={t('notifications.markReadAria')}
                  type="text"
                  size="small"
                  icon={<CheckOutlined />}
                  loading={markReadMutation.isPending && markReadMutation.variables === item.id}
                  onClick={(event) => {
                    event.stopPropagation();
                    markReadMutation.mutate(item.id);
                  }}
                />
              ),
          },
        ]}
      />
    </div>
  );

  return (
    <Popover
      content={content}
      trigger="click"
      placement="bottomRight"
      open={open}
      onOpenChange={setOpen}
    >
      <Button type="text" aria-label={t('notifications.popoverTitle')} style={{ height: 40 }}>
        <Badge count={remindersEnabled ? unreadQuery.data?.count : 0} size="small">
          <BellOutlined style={{ fontSize: 18 }} />
        </Badge>
      </Button>
    </Popover>
  );
};
