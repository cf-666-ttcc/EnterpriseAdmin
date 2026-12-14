export interface NotificationDto {
  id: string;
  title: string;
  linkUrl?: string | null;
  isRead: boolean;
  createdAtUtc: string;
  readAtUtc?: string | null;
}

export interface UnreadCountResponse {
  count: number;
}
