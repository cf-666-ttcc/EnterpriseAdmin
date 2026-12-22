import { page, type Feature } from '@/app/router/featureRoute';

export const loggingFeature: Feature = {
  jobLabels: {
    'logging.operations.export': '操作日志导出',
  },
  routes: [
    page('/logging/correlation', 'LogCorrelationPage', 'logging.read', () => import('./pages/LogCorrelationPage'), { moduleKey: 'logging' }),
    page('/logging/access', 'AccessLogsPage', 'logging.read', () => import('./pages/AccessLogsPage'), { moduleKey: 'logging' }),
    page('/logging/operations', 'OperationLogsPage', 'logging.read', () => import('./pages/OperationLogsPage'), { moduleKey: 'logging' }),
    page('/logging/auth', 'AuthLogsPage', 'logging.read', () => import('./pages/AuthLogsPage'), { moduleKey: 'logging' }),
    page('/logging/exceptions', 'ExceptionLogsPage', 'logging.read', () => import('./pages/ExceptionLogsPage'), { moduleKey: 'logging' }),
    page('/logging/data-changes', 'DataChangeLogsPage', 'logging.read', () => import('./pages/DataChangeLogsPage'), { moduleKey: 'logging' }),
    page('/logging/field-changes', 'FieldChangeLogsPage', 'logging.read', () => import('./pages/FieldChangeLogsPage'), { moduleKey: 'logging' }),
    page(
      '/logging/permission-changes',
      'PermissionChangeLogsPage',
      'logging.read',
      () => import('./pages/PermissionChangeLogsPage'),
      { moduleKey: 'logging' },
    ),
    page('/logging/policy-hits', 'PolicyHitLogsPage', 'logging.read', () => import('./pages/PolicyHitLogsPage'), { moduleKey: 'logging' }),
    page('/logging/outbound-http', 'OutboundHttpLogsPage', 'logging.read', () => import('./pages/OutboundHttpLogsPage'), { moduleKey: 'logging' }),
    page('/logging/system-events', 'SystemEventLogsPage', 'logging.read', () => import('./pages/SystemEventLogsPage'), { moduleKey: 'logging' }),
  ],
};
