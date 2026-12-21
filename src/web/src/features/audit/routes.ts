import { page } from '@/app/router/featureRoute';

export const auditFeature = {
  jobLabels: {
    'audit.export': '审计日志导出',
  },
  routes: [
    page('/audit', 'AuditLogPage', 'audit.read', () => import('./pages/AuditLogPage'), {
      title: '操作日志',
    }),
    page('/audit/login-logs', 'LoginLogsPage', 'audit.read', () => import('./pages/LoginLogsPage'), {
      title: '登录日志',
    }),
    page('/logs/exceptions', 'ExceptionLogsPage', 'audit.read', () => import('./pages/ExceptionLogsPage'), {
      title: '异常日志',
    }),
    page('/logs/diffs', 'DiffLogsPage', 'audit.read', () => import('./pages/DiffLogsPage'), {
      title: '差异日志',
    }),
    page('/logs/messages', 'MessageLogsPage', 'audit.read', () => import('./pages/MessageLogsPage'), {
      title: '消息日志',
    }),
    page('/logs/requests', 'RequestLogsPage', 'audit.read', () => import('./pages/RequestLogsPage'), {
      title: '请求日志',
    }),
    page('/logs/events', 'EventLogsPage', 'audit.read', () => import('./pages/EventLogsPage'), {
      title: '事件日志',
    }),
    page('/logs/files', 'FileLogsPage', 'audit.read', () => import('./pages/FileLogsPage'), {
      title: '文件日志',
    }),
  ],
};
