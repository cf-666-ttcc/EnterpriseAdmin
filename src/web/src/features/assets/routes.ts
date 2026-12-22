import { page } from '@/app/router/featureRoute';
import { registerBuiltInMenuLabels, registerFeatureMessages } from '@/shared/i18n';

import zh from './locales/zh-CN';
import en from './locales/en-US';

registerFeatureMessages(zh, en);

registerBuiltInMenuLabels({
  'menu.assets': { zh: '资产台账', en: 'Asset Ledger' },
  'btn.assets.create': { zh: '新建资产', en: 'Create Asset' },
  'btn.assets.edit': { zh: '编辑资产', en: 'Edit Asset' },
  'btn.assets.deactivate': { zh: '停用资产', en: 'Deactivate Asset' },
  'btn.assets.delete': { zh: '删除资产', en: 'Delete Asset' },
}, {
  'assets.read': 'View asset ledger',
  'assets.manage': 'Manage asset ledger',
});

export const assetsFeature = {
  routes: [
    page('/assets', 'AssetListPage', 'assets.read', () => import('./pages/AssetListPage'), {
      title: '资产台账',
      titleKey: 'assets.title',
      moduleKey: 'assets',
    }),
  ],
};
