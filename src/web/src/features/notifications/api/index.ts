import { openapiClient, unwrapOpenApi } from '@/api/openapiClient';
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
} from '../types';
import type { PagedResult } from '@/api/types';

export const notificationsApi = {
  list: (page = 1, pageSize = 20, signal?: AbortSignal, filter?: string) =>
    unwrapOpenApi<PagedResult<NotificationDto>>(
      openapiClient.GET('/api/v1/notifications', {
        params: { query: { page, pageSize, filter } },
        signal,
      }),
      'GET',
    ),

  getUnreadCount: (signal?: AbortSignal) =>
    unwrapOpenApi<UnreadCountResponse>(
      openapiClient.GET('/api/v1/notifications/unread-count', { signal }),
      'GET',
      { suppressGlobalError: true },
    ),

  recentAnnouncements: (limit = 5, signal?: AbortSignal) =>
    unwrapOpenApi<RecentAnnouncementDto[]>(
      openapiClient.GET('/api/v1/me/announcements/recent', {
        params: { query: { limit } },
        signal,
      }),
      'GET',
      { suppressGlobalError: true },
    ),

  markAllRead: (before: string) =>
    unwrapOpenApi<void>(
      openapiClient.POST('/api/v1/notifications/read-all', {
        params: { query: { before } },
      }),
      'POST',
    ),

  personal: (id: string, signal?: AbortSignal) =>
    unwrapOpenApi<PersonalAnnouncement>(
      openapiClient.GET('/api/v1/me/announcements/{id}', {
        params: { path: { id } },
        signal,
      }),
      'GET',
    ),

  acknowledge: (id: string, versionId: string) =>
    unwrapOpenApi<string>(
      openapiClient.POST('/api/v1/me/announcements/{id}/acknowledge', {
        params: { path: { id }, query: { versionId } },
      }),
      'POST',
    ),

  attachmentUrl: (id: string, fileId: string) =>
    `/api/v1/me/announcements/${encodeURIComponent(id)}/files/${encodeURIComponent(fileId)}`,

  markRead: (id: string) =>
    unwrapOpenApi<void>(
      openapiClient.POST('/api/v1/notifications/{id}/read', {
        params: { path: { id } },
      }),
      'POST',
    ),
};

export const announcementsApi = {
  list: (page: number, pageSize: number, signal?: AbortSignal) =>
    unwrapOpenApi<PagedResult<AnnouncementSummaryView>>(
      openapiClient.GET('/api/v1/announcements', {
        params: { query: { page, pageSize } },
        signal,
      }),
      'GET',
    ),

  get: (id: string, signal?: AbortSignal) =>
    unwrapOpenApi<AnnouncementView>(
      openapiClient.GET('/api/v1/announcements/{id}', {
        params: { path: { id } },
        signal,
      }),
      'GET',
    ),

  save: (id: string | undefined, body: AnnouncementDraft) =>
    id
      ? unwrapOpenApi<Announcement>(
          openapiClient.PATCH('/api/v1/announcements/{id}', {
            params: { path: { id } },
            body,
          }),
          'PATCH',
        )
      : unwrapOpenApi<Announcement>(
          openapiClient.POST('/api/v1/announcements', {
            body,
          }),
          'POST',
        ),

  preview: (id: string) =>
    unwrapOpenApi<AudiencePreviewView>(
      openapiClient.POST('/api/v1/announcements/{id}/preview', {
        params: { path: { id } },
      }),
      'POST',
    ),

  publish: (id: string, { version, digest }: PublishInput) =>
    unwrapOpenApi<EnqueuedJobResponse>(
      openapiClient.POST('/api/v1/announcements/{id}/publish', {
        params: { path: { id } },
        body: { version, digest },
      }),
      'POST',
    ),

  schedule: (id: string, body: ScheduleAnnouncementInput) =>
    unwrapOpenApi<AnnouncementSummary>(
      openapiClient.POST('/api/v1/announcements/{id}/schedule', {
        params: { path: { id } },
        body,
      }),
      'POST',
    ),

  cancelSchedule: (id: string, versionId: string) =>
    unwrapOpenApi<AnnouncementSummary>(
      openapiClient.POST('/api/v1/announcements/{id}/cancel-schedule', {
        params: { path: { id }, query: { versionId } },
      }),
      'POST',
    ),

  withdraw: (id: string, versionId: string) =>
    unwrapOpenApi<void>(
      openapiClient.POST('/api/v1/announcements/{id}/withdraw', {
        params: { path: { id }, query: { versionId } },
      }),
      'POST',
    ),

  receipts: (id: string, page: number, pageSize: number, signal?: AbortSignal) =>
    unwrapOpenApi<ReceiptReport>(
      openapiClient.GET('/api/v1/announcements/{id}/receipts', {
        params: { path: { id }, query: { page, pageSize } },
        signal,
      }),
      'GET',
    ),
};
