import { page } from '@/app/router/featureRoute';

export const auditFeature = {
  routes: [
    page('/audit', 'AuditLogPage', 'audit.read', () => import('./pages/AuditLogPage'), {
      title: '审计日志',
    }),
  ],
};
