import { page } from '@/app/router/featureRoute';

export const systemFeature = {
  routes: [
    page('/system/dictionaries', 'DictionariesPage', 'dictionaries.manage', () => import('./pages/DictionariesPage'), {
      title: '数据字典',
      titleKey: 'system.dictTitle',
    }),
    page('/system/settings', 'SettingsPage', 'settings.manage', () => import('./pages/SettingsPage'), {
      title: '系统参数',
      titleKey: 'system.settingsTitle',
    }),
    page('/system/sessions', 'SessionsPage', 'sessions.read', () => import('./pages/SessionsPage'), {
      title: '在线会话',
      titleKey: 'system.sessionsTitle',
    }),
  ],
};
