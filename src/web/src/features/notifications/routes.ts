import { page } from '@/app/router/featureRoute';

export const notificationsFeature = {
  jobLabels: {
    'announcements.deliver': '公告投递',
    'announcements.scheduled_publish': '公告预约发布',
  },
  routes: [
    page('/system/announcements', 'AnnouncementsPage', null, () => import('./pages/AnnouncementsPage'), {
      title: '公告管理',
      titleKey: 'notifications.announcementsTitle',
      moduleKey: 'announcements',
    }),
    page('/notifications', 'NotificationsPage', null, () => import('./pages/NotificationsPage'), {
      title: '站内通知',
      titleKey: 'notifications.pageTitle',
    }),
  ],
  dashboardCards: [
    {
      key: 'recent-announcements',
      titleKey: 'dashboard.cardRecentAnnouncementsTitle',
      moduleKey: 'announcements',
      targetPath: '/notifications',
      defaultOrder: 20,
      load: async () => ({ default: (await import('./components/RecentAnnouncementsCard')).RecentAnnouncementsCard }),
    },
    {
      key: 'pending-ack',
      titleKey: 'dashboard.cardPendingAckTitle',
      moduleKey: 'announcements',
      targetPath: '/notifications',
      defaultOrder: 30,
      load: async () => ({ default: (await import('./components/PendingAckCard')).PendingAckCard }),
    },
  ],
};
