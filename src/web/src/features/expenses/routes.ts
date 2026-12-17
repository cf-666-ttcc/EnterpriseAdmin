import { page } from '@/app/featureRoute';
import { registerBuiltInMenuLabels } from '@/shared/i18n';

registerBuiltInMenuLabels({
  'dir.expenses': { zh: '费用管理', en: 'Expenses' },
  'menu.expenses': { zh: '费用申请', en: 'Expense Requests' },
  'menu.expenses.pending': { zh: '待我审批', en: 'Pending Approval' },
  'menu.expenses.detail': { zh: '费用申请详情', en: 'Expense Detail' },
});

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
