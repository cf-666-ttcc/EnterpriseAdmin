import { page } from '@/app/router/featureRoute';

export const jobsFeature = {
  jobLabels: {},
  routes: [
    page('/jobs', 'JobsPage', null, () => import('./pages/JobsPage'), {
      title: '任务中心',
      titleKey: 'jobs.title',
    }),
    page('/jobs/recurring', 'RecurringJobsPage', 'jobs.recurring.manage', () => import('./pages/RecurringJobsPage'), {
      title: '定时任务',
      titleKey: 'jobs.recurringTitle',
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
