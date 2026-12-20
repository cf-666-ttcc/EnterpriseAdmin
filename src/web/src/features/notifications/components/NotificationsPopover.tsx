import { ProList } from '@ant-design/pro-components/list';
import React, { useCallback, useMemo, useState } from 'react';
import { Badge, Button, Empty, Popover, Typography } from 'antd';
import { BellOutlined, CheckOutlined } from '@ant-design/icons';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useNavigate } from 'react-router-dom';
import { useDisplayFormat, useUserPreferences } from '@/app/providers/UserPreferencesContext';
import { useI18n } from '@/shared/i18n';
import { useRealtimeStatus } from '@/shared/realtime';
import { isSafeInternalPath } from '@/shared/utils/navigation';
import { notificationsApi } from '../api';
import { notificationTitle } from '../utils/notificationTitle';
import { notificationsKeys } from '../api/queryKeys';
import { useNotificationsRealtime } from '../hooks/useNotificationsRealtime';
import type { NotificationDto } from '../types';

const NotificationsPopoverPanel: React.FC<{ onClose: () => void }> = ({ onClose }) => {
  const { t } = useI18n();
  const navigate = useNavigate();
  const qc = useQueryClient();
  const { formatDateTime } = useDisplayFormat();

  const listQuery = useQuery({
    queryKey: notificationsKeys.popover,
    queryFn: ({ signal }) => notificationsApi.list(1, 5, signal),
    // Always fetch fresh items when user opens the popover
    staleTime: 0,
  });

  const markReadMutation = useMutation({
    mutationFn: (id: string) => notificationsApi.markRead(id),
    onSuccess: async () => {
      await qc.invalidateQueries({ queryKey: notificationsKeys.all });
    },
  });

  const markReadMutate = markReadMutation.mutate;
  const markReadPendingId = markReadMutation.isPending ? markReadMutation.variables : undefined;

  const handleItemClick = useCallback(
    (item: NotificationDto) => {
      if (!item.isRead) {
        markReadMutate(item.id);
      }
      onClose();
      if (isSafeInternalPath(item.linkUrl)) {
        navigate(item.linkUrl);
      }
    },
    [markReadMutate, navigate, onClose],
  );

  const listColumns = useMemo(
    () => [
      {
        listSlot: 'title' as const,
        dataIndex: 'title',
        render: (_: unknown, item: NotificationDto) => (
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
        listSlot: 'description' as const,
        dataIndex: 'createdAtUtc',
        render: (_: unknown, item: NotificationDto) => formatDateTime(item.createdAtUtc),
      },
      {
        listSlot: 'actions' as const,
        key: 'read',
        render: (_: unknown, item: NotificationDto) =>
          item.isRead ? null : (
            <Button
              aria-label={t('notifications.markReadAria')}
              type="text"
              size="small"
              icon={<CheckOutlined />}
              loading={markReadPendingId === item.id}
              onClick={(event) => {
                event.stopPropagation();
                markReadMutate(item.id);
              }}
            />
          ),
      },
    ],
    [formatDateTime, markReadMutate, markReadPendingId, t],
  );

  return (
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
            onClose();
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
        columns={listColumns}
      />
    </div>
  );
};

export const NotificationsPopover: React.FC = React.memo(() => {
  const { t } = useI18n();
  const [open, setOpen] = useState(false);
  const { preferences, isLoading } = useUserPreferences();
  const { isConnected } = useRealtimeStatus();
  const remindersEnabled = !isLoading && preferences?.notifications.effective.inAppEnabled !== false;

  useNotificationsRealtime({
    enabled: remindersEnabled,
    inAppAlertsEnabled: remindersEnabled,
  });

  const unreadQuery = useQuery({
    queryKey: notificationsKeys.unreadCount,
    queryFn: ({ signal }) => notificationsApi.getUnreadCount(signal),
    enabled: remindersEnabled,
    // SignalR pushes updates immediately; keep 30s polling only as disconnected fallback.
    refetchInterval: remindersEnabled && !isConnected ? 30_000 : false,
    refetchIntervalInBackground: false,
  });

  const handleClose = useCallback(() => setOpen(false), []);

  return (
    <Popover
      content={<NotificationsPopoverPanel onClose={handleClose} />}
      destroyOnHidden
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
});
