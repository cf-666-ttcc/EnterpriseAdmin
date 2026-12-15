import { page } from '@/app/featureRoute';

export const auditFeature = {
  routes: [
    page('/audit', 'AuditLogPage', 'audit.read', () => import('./AuditLogPage'), {
      title: '审计日志',
    }),
  ],
};
