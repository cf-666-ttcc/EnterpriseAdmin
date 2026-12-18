import type { components } from '@openapi-schema';

type Schemas = components['schemas'];

export type NotificationDto = Schemas['NotificationDto'];
export type UnreadCountResponse = Schemas['UnreadCountDto'];
export type Announcement = Schemas['AnnouncementDto'];
export type AnnouncementSummary = Schemas['AnnouncementSummary'];
export type AnnouncementDraft = Schemas['Draft'];
export type AudiencePreview = Schemas['AudiencePreview'];
export type PublishInput = Schemas['PublishInput'];
export type ReceiptReport = Schemas['ReceiptReport'];
export type PersonalAnnouncement = Schemas['PersonalAnnouncement'];
export type AnnouncementForm = Pick<AnnouncementDraft, 'title' | 'body' | 'summary' | 'requireAcknowledgement'>
  & Partial<Schemas['Audience']>;

export type AnnouncementLifecycleStatus =
  | 'Draft'
  | 'Scheduled'
  | 'Published'
  | 'Withdrawn'
  | 'PublishFailed'
  | 'Expired';

export interface AnnouncementScheduleFields {
  status?: AnnouncementLifecycleStatus | null;
  scheduledAtUtc?: string | null;
  scheduleTimezone?: string | null;
  scheduledJobId?: string | null;
  jobId?: string | null;
  scheduledById?: string | null;
  scheduledCancelledAtUtc?: string | null;
  publishExpiresAtUtc?: string | null;
  publishFailedReason?: string | null;
  publishFailedAtUtc?: string | null;
}

export type AnnouncementSummaryView = AnnouncementSummary & Partial<AnnouncementScheduleFields>;
export type AnnouncementView = Announcement & Partial<AnnouncementScheduleFields>;
export type AudiencePreviewView = AudiencePreview & {
  ruleSummary?: string | null;
  emptyFilterWarning?: boolean;
};

export type ScheduleAnnouncementInput = Schemas['ScheduleAnnouncementInput'];
export type RecentAnnouncementDto = Schemas['RecentAnnouncementDto'];

export interface RealtimeNotificationPayload {
  notificationId?: string | null;
  title: string;
  messageKey?: string | null;
  messageParams?: Record<string, string>;
  linkUrl?: string | null;
  createdAtUtc: string;
}
