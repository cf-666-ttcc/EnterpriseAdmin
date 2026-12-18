import { page } from '@/app/router/featureRoute';

export const jobsFeature = {
  jobLabels: {
    'jobs.file_cleanup': '过期文件清理',
  },
  routes: [
    page('/jobs', 'JobsPage', null, () => import('./pages/JobsPage'), {
      title: '任务中心',
      titleKey: 'jobs.title',
    }),
  ],
  dashboardCards: [
    {
      key: 'recent-jobs',
      titleKey: 'dashboard.cardRecentJobsTitle',
      moduleKey: 'jobs',
      targetPath: '/jobs',
      defaultOrder: 40,
      load: async () => ({ default: (await import('./components/RecentJobsCard')).RecentJobsCard }),
    },
  ],
};
