import { page } from '@/app/featureRoute';

export const notificationsFeature = {
  jobLabels: { 'announcements.deliver': '公告投递' },
  routes: [
    page('/system/announcements', 'AnnouncementsPage', null, () => import('./AnnouncementsPage'), {
      title: '公告管理',
    }),
    page('/notifications', 'NotificationsPage', null, () => import('./NotificationsPage'), {
      title: '站内通知',
    }),
  ],
};
