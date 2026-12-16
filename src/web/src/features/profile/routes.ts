import { page } from '@/app/featureRoute';

export const profileFeature = {
  routes: [
    page('/profile', 'ProfilePage', null, () => import('./ProfilePage'), {
      title: '个人中心',
      hideInMenu: true,
    }),
  ],
};
