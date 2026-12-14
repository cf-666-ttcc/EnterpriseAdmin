import { page } from '@/app/featureRoute';

export const systemFeature = {
  routes: [
    page('/system/dictionaries', 'DictionariesPage', 'dictionaries.manage', () => import('./DictionariesPage')),
    page('/system/settings', 'SettingsPage', 'settings.manage', () => import('./SettingsPage')),
  ],
};
