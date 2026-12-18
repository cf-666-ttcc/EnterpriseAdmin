import { hasTranslation, translate } from '@/shared/i18n';
import type { NotificationDto } from '../types';

export function notificationTitle({
  title,
  messageKey,
  messageParams,
}: Pick<NotificationDto, 'title' | 'messageKey' | 'messageParams'>): string {
  if (!messageKey) return title;
  const key = `notifications.${messageKey}`;
  if (!hasTranslation(key)) return title || messageKey;
  const reason = `notifications.reason.${messageParams.reasonCode}`;
  if (messageKey === 'announcement.publishFailed' && hasTranslation(reason)) {
    return translate(key, { ...messageParams, reasonCode: translate(reason) });
  }
  return translate(key, messageParams);
}
