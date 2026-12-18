import { App as AntdApp, Button } from 'antd';
import { useNavigate } from 'react-router-dom';
import { useI18n } from '@/shared/i18n';
import { useRealtimeEvent, useRealtimeQueryInvalidation } from '@/shared/realtime';
import { isSafeInternalPath } from '@/shared/utils/navigation';
import { announcementsKeys, notificationsKeys } from '../api/queryKeys';
import type { RealtimeNotificationPayload } from '../types';
import { notificationTitle } from '../utils/notificationTitle';

const NOTIFICATION_SYNC_KEYS = [notificationsKeys.all] as const;
const ANNOUNCEMENT_SYNC_KEYS = [announcementsKeys.all] as const;
const WITHDRAW_OR_ACK_EVENTS = ['withdrawn', 'acknowledged'] as const;

export interface UseNotificationsRealtimeOptions {
  enabled?: boolean;
  inAppAlertsEnabled?: boolean;
  announcementsEnabled?: boolean;
}

export function useNotificationsRealtime({
  enabled = true,
  inAppAlertsEnabled = true,
  announcementsEnabled = true,
}: UseNotificationsRealtimeOptions = {}): void {
  const { notification } = AntdApp.useApp();
  const { t } = useI18n();
  const navigate = useNavigate();

  useRealtimeQueryInvalidation('notifications', '*', NOTIFICATION_SYNC_KEYS, {
    enabled,
  });

  useRealtimeQueryInvalidation(
    'notifications',
    WITHDRAW_OR_ACK_EVENTS,
    ANNOUNCEMENT_SYNC_KEYS,
    { enabled: enabled && announcementsEnabled, invalidateOnReconnect: false },
  );

  useRealtimeQueryInvalidation('announcements', '*', ANNOUNCEMENT_SYNC_KEYS, {
    enabled: enabled && announcementsEnabled,
  });

  useRealtimeEvent<RealtimeNotificationPayload>(
    'notifications',
    'received',
    ({ payload }) => {
      if (!inAppAlertsEnabled || !payload) return;
      const summary = notificationTitle({
        title: payload.title,
        messageKey: payload.messageKey ?? null,
        messageParams: payload.messageParams ?? {},
      });
      if (!summary) return;

      const targetPath = isSafeInternalPath(payload.linkUrl)
        ? payload.linkUrl
        : '/notifications';
      const alertKey = payload.notificationId
        ? `rt-notif-${payload.notificationId}`
        : `rt-notif-${payload.createdAtUtc}-${summary}`;

      notification.info({
        key: alertKey,
        title: t('notifications.realtimeAlertTitle'),
        description: summary,
        placement: 'topRight',
        duration: 5,
        actions: (
          <Button
            type="link"
            size="small"
            onClick={() => {
              notification.destroy(alertKey);
              navigate(targetPath);
            }}
          >
            {t('notifications.viewDetail')}
          </Button>
        ),
      });
    },
    enabled && inAppAlertsEnabled,
  );
}
