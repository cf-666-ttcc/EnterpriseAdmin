import { page } from '@/app/featureRoute';

export const filesFeature = {
  routes: [
    page('/files', 'FilesPage', null, () => import('./FilesPage'), {
      title: '我的文件',
      titleKey: 'files.title',
      moduleKey: 'files',
    }),
  ],
};
