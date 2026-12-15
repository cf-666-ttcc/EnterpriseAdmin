import { page } from '@/app/featureRoute';

export const jobsFeature = {
  routes: [
    page('/jobs', 'JobsPage', null, () => import('./JobsPage'), { title: '任务中心' }),
  ],
};
