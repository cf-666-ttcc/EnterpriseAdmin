import { page } from '@/app/router/featureRoute';

export const schedulesFeature = {
  routes: [
    page('/operations/schedules', 'SchedulesPage', 'schedules.read', () => import('./pages/SchedulesPage'), {
      title: '计划管理',
      titleKey: 'schedules.title',
      moduleKey: 'schedules',
    }),
  ],
};
