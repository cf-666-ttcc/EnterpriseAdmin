import { page } from '@/app/router/featureRoute';

export const cacheFeature = {
  routes: [
    page('/system/cache', 'CacheManagementPage', 'cache.read', () => import('./pages/CacheManagementPage'), {
      title: '缓存管理',
      titleKey: 'cache.title',
    }),
  ],
};
