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
