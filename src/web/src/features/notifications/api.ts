import { apiRequest } from '@/api/client';
import type { NotificationDto, UnreadCountResponse } from './types';
import type { PagedResult } from '@/api/types';

export const notificationsApi = {
  list: (page = 1, pageSize = 20, signal?: AbortSignal) =>
    apiRequest<PagedResult<NotificationDto>>('/api/v1/notifications', {
      query: { page, pageSize },
      signal,
    }),

  getUnreadCount: (signal?: AbortSignal) =>
    apiRequest<UnreadCountResponse>('/api/v1/notifications/unread-count', {
      signal,
      suppressGlobalError: true,
    }),

  markRead: (id: string) =>
    apiRequest<void>(`/api/v1/notifications/${encodeURIComponent(id)}/read`, {
      method: 'POST',
    }),
};
