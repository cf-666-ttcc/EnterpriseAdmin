import { page } from '@/app/router/featureRoute';

export const modulesFeature = {
  routes: [
    page('/system/modules', 'ModulesPage', 'modules.read', () => import('./pages/ModulesPage'), {
      title: '模块管理',
      titleKey: 'modules.title',
    }),
  ],
};
