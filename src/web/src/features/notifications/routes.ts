import { page } from '@/app/featureRoute';

export const notificationsFeature = {
  routes: [
    page('/notifications', 'NotificationsPage', null, () => import('./NotificationsPage')),
  ],
};
