import { page } from '@/app/router/featureRoute';

export const dashboardFeature = {
  routes: [
    page('/', 'DashboardPage', null, () => import('./pages/DashboardPage'), { title: '工作台' }),
  ],
};
