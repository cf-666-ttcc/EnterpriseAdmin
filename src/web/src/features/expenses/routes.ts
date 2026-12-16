import { page } from '@/app/featureRoute';

export const expensesFeature = {
  routes: [
    page('/expenses', 'ExpenseListPage', 'expenses.read', () => import('./ExpenseListPage'), {
      title: '费用申请',
    }),
    page('/expenses/pending', 'PendingApprovalPage', 'expenses.approve', () => import('./PendingApprovalPage'), {
      title: '待我审批',
    }),
    page('/expenses/:id', 'ExpenseDetailPage', 'expenses.read', () => import('./ExpenseDetailPage'), {
      title: '费用申请详情',
      activeMenuPath: '/expenses',
      hideInMenu: true,
    }),
  ],
  jobLabels: {
    ExpenseExport: '费用申请导出 (CSV)',
    ExpenseImport: '费用草稿批量导入',
  },
  dashboardWidget: () =>
    import('./ExpenseDashboardWidget').then((m) => ({ default: m.ExpenseDashboardWidget })),
  dashboardShortcuts: [
    { path: '/expenses/pending', name: '待我审批', iconKey: 'AuditOutlined', permissionCode: 'expenses.approve' },
    { path: '/expenses', name: '费用申请', iconKey: 'FileTextOutlined', permissionCode: 'expenses.read' },
  ],
};
