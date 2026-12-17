import { page } from '@/app/featureRoute';
import { registerBuiltInMenuLabels } from '@/shared/i18n';

registerBuiltInMenuLabels({
  'menu.assets': { zh: '资产台账', en: 'Asset Ledger' },
});

export const assetsFeature = {
  routes: [
    page('/assets', 'AssetListPage', 'assets.read', () => import('./AssetListPage'), {
      title: '资产台账',
    }),
  ],
};
