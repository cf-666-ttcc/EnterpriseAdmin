import { page } from '@/app/featureRoute';

export const systemFeature = {
  routes: [
    page('/system/dictionaries', 'DictionariesPage', 'dictionaries.manage', () => import('./DictionariesPage'), {
      title: '数据字典',
      titleKey: 'system.dictTitle',
    }),
    page('/system/settings', 'SettingsPage', 'settings.manage', () => import('./SettingsPage'), {
      title: '系统参数',
      titleKey: 'system.settingsTitle',
    }),
  ],
};
