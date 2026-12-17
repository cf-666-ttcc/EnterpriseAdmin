import { page } from '@/app/featureRoute';

export const schedulesFeature = {
  routes: [
    page('/operations/schedules', 'SchedulesPage', 'schedules.read', () => import('./SchedulesPage'), {
      title: '计划管理',
      titleKey: 'schedules.title',
      moduleKey: 'schedules',
    }),
  ],
};
