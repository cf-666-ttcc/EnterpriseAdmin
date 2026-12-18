import { page } from '@/app/router/featureRoute';

export const filesFeature = {
  routes: [
    page('/files', 'FilesPage', null, () => import('./pages/FilesPage'), {
      title: '我的文件',
      titleKey: 'files.title',
      moduleKey: 'files',
    }),
  ],
};
