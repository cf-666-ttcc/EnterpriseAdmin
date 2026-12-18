import { page } from '@/app/router/featureRoute';

export const monitoringFeature = {
  routes: [
    page(
      '/operations/monitoring',
      'MonitoringOverviewPage',
      'monitoring.read',
      () => import('./pages/MonitoringOverviewPage'),
      {
        title: '运行概况',
        titleKey: 'monitoring.overviewTitle',
        moduleKey: 'monitoring',
      },
    ),
    page(
      '/operations/alerts',
      'AlertsPage',
      'monitoring.read',
      () => import('./pages/AlertsPage'),
      {
        title: '告警中心',
        titleKey: 'monitoring.alertsTitle',
        moduleKey: 'monitoring',
      },
    ),
  ],
};
