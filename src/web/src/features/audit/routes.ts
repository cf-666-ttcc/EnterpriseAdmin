import { page } from '@/app/router/featureRoute';

export const auditFeature = {
  jobLabels: {
    'audit.export': '审计日志导出',
  },
  routes: [
    page('/audit', 'AuditLogPage', 'audit.read', () => import('./pages/AuditLogPage'), {
      title: '审计日志',
    }),
    page('/audit/login-logs', 'LoginLogsPage', 'audit.read', () => import('./pages/LoginLogsPage'), {
      title: '登录日志',
    }),
  ],
};
