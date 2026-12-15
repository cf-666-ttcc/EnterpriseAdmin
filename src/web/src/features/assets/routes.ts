import { page } from '@/app/featureRoute';

export const assetsFeature = {
  routes: [
    page('/assets', 'AssetListPage', 'assets.read', () => import('./AssetListPage'), {
      title: '资产台账',
    }),
  ],
};
