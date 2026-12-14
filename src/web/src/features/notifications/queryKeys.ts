export const notificationsKeys = {
  all: ['notifications'] as const,
  unreadCount: ['notifications', 'unread-count'] as const,
  popover: ['notifications', 'popover'] as const,
  list: (page: number, pageSize: number) => ['notifications', 'list', { page, pageSize }] as const,
};
