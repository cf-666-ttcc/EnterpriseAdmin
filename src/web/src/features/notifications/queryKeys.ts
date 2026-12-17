export const notificationsKeys = {
  all: ['notifications'] as const,
  unreadCount: ['notifications', 'unread-count'] as const,
  popover: ['notifications', 'popover'] as const,
  recentAnnouncements: ['notifications', 'recent-announcements'] as const,
  pendingCard: ['notifications', 'pending-card'] as const,
  personal: (id: string | null) => ['notifications', 'announcement', id] as const,
  list: (page: number, pageSize: number, filter: string) => ['notifications', 'list', { page, pageSize, filter }] as const,
};

export const announcementsKeys = {
  all: ['announcements'] as const,
  list: (page: number, pageSize: number) => ['announcements', 'list', { page, pageSize }] as const,
  detail: (id: string) => ['announcements', 'detail', id] as const,
  receipts: (id: string | undefined, page: number, pageSize: number) =>
    ['announcements', 'receipts', id, { page, pageSize }] as const,
};
