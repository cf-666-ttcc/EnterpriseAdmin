import type { components } from '@openapi-schema';

export interface NotificationDto {
  id: string;
  title: string;
  linkUrl?: string | null;
  isRead: boolean;
  pendingAcknowledgement: boolean;
  createdAtUtc: string;
  readAtUtc?: string | null;
}

export interface UnreadCountResponse {
  count: number;
  pendingAcknowledgement: number;
}

type Schemas = components['schemas'];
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
  scheduleId?: string | null;
  scheduleRunId?: string | null;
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

export interface ScheduleAnnouncementInput {
  version: string;
  scheduledAtUtc: string;
  timezone: string;
  expiresAtUtc?: string | null;
}

export interface RecentAnnouncementDto {
  id: string;
  title: string;
  summary?: string | null;
  publishedAtUtc: string;
  requireAcknowledgement: boolean;
  acknowledgedAtUtc?: string | null;
  isRead?: boolean;
}
