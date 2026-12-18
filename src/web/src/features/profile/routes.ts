import { page } from '@/app/router/featureRoute';

export const profileFeature = {
  routes: [
    page('/profile', 'ProfilePage', null, () => import('./pages/ProfilePage'), {
      title: '个人中心',
      hideInMenu: true,
    }),
  ],
};
