import { apiRequest } from '@/api/client';
import type { EnqueuedJobResponse } from '@/features/jobs/types';
import type {
  Announcement,
  AnnouncementDraft,
  AnnouncementSummary,
  AnnouncementSummaryView,
  AnnouncementView,
  AudiencePreviewView,
  NotificationDto,
  PersonalAnnouncement,
  PublishInput,
  ReceiptReport,
  RecentAnnouncementDto,
  ScheduleAnnouncementInput,
  UnreadCountResponse,
} from './types';
import type { PagedResult } from '@/api/types';

const personalUrl = (id: string) => `/api/v1/me/announcements/${encodeURIComponent(id)}`;
const announcementUrl = (id: string) => `/api/v1/announcements/${encodeURIComponent(id)}`;

export const notificationsApi = {
  list: (page = 1, pageSize = 20, signal?: AbortSignal, filter?: string) =>
    apiRequest<PagedResult<NotificationDto>>('/api/v1/notifications', {
      query: { page, pageSize, filter },
      signal,
    }),

  getUnreadCount: (signal?: AbortSignal) =>
    apiRequest<UnreadCountResponse>('/api/v1/notifications/unread-count', {
      signal,
      suppressGlobalError: true,
    }),

  recentAnnouncements: (limit = 5, signal?: AbortSignal) =>
    apiRequest<RecentAnnouncementDto[]>('/api/v1/me/announcements/recent', {
      query: { limit },
      signal,
      suppressGlobalError: true,
    }),

  markAllRead: (before: string) =>
    apiRequest<void>('/api/v1/notifications/read-all', { method: 'POST', query: { before } }),

  personal: (id: string, signal?: AbortSignal) =>
    apiRequest<PersonalAnnouncement>(personalUrl(id), { signal }),

  acknowledge: (id: string, versionId: string) =>
    apiRequest<string>(personalUrl(id) + '/acknowledge', { method: 'POST', query: { versionId } }),

  attachmentUrl: (id: string, fileId: string) =>
    `${personalUrl(id)}/files/${encodeURIComponent(fileId)}`,

  markRead: (id: string) =>
    apiRequest<void>(`/api/v1/notifications/${encodeURIComponent(id)}/read`, {
      method: 'POST',
    }),
};

export const announcementsApi = {
  list: (page: number, pageSize: number, signal?: AbortSignal) =>
    apiRequest<PagedResult<AnnouncementSummaryView>>('/api/v1/announcements', { query: { page, pageSize }, signal }),

  get: (id: string, signal?: AbortSignal) => apiRequest<AnnouncementView>(announcementUrl(id), { signal }),

  save: (id: string | undefined, body: AnnouncementDraft) =>
    apiRequest<Announcement>(id ? announcementUrl(id) : '/api/v1/announcements', {
      method: id ? 'PATCH' : 'POST', body, suppressValidationError: true,
    }),

  preview: (id: string) => apiRequest<AudiencePreviewView>(announcementUrl(id) + '/preview', { method: 'POST' }),

  publish: (id: string, { version, digest }: PublishInput) =>
    apiRequest<EnqueuedJobResponse>(announcementUrl(id) + '/publish', { method: 'POST', body: { version, digest } }),

  schedule: (id: string, body: ScheduleAnnouncementInput) =>
    apiRequest<AnnouncementSummary>(announcementUrl(id) + '/schedule', {
      method: 'POST',
      body,
      suppressValidationError: true,
    }),

  cancelSchedule: (id: string, versionId: string) =>
    apiRequest<AnnouncementSummary>(announcementUrl(id) + '/cancel-schedule', {
      method: 'POST',
      query: { versionId },
    }),

  withdraw: (id: string, versionId: string) =>
    apiRequest<void>(announcementUrl(id) + '/withdraw', { method: 'POST', query: { versionId } }),

  receipts: (id: string, page: number, pageSize: number, signal?: AbortSignal) =>
    apiRequest<ReceiptReport>(announcementUrl(id) + '/receipts', { query: { page, pageSize }, signal }),
};
