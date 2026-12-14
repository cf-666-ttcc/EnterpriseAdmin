import { page } from '@/app/featureRoute';

export const dashboardFeature = {
  routes: [
    page('/', 'DashboardPage', null, () => import('./DashboardPage')),
  ],
};
