import { page } from '@/app/featureRoute';

export const modulesFeature = {
  routes: [
    page('/system/modules', 'ModulesPage', 'modules.read', () => import('./ModulesPage'), {
      title: '模块管理',
      titleKey: 'modules.title',
    }),
  ],
};
