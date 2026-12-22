import { page } from '@/app/router/featureRoute';
import { registerBuiltInMenuLabels, registerFeatureMessages } from '@/shared/i18n';
import zh from './locales/zh-CN';
import en from './locales/en-US';

registerFeatureMessages(zh, en);

registerBuiltInMenuLabels({
  'dir.expenses': { zh: '费用管理', en: 'Expenses' },
  'menu.expenses': { zh: '费用申请', en: 'Expense Requests' },
  'menu.expenses.pending': { zh: '待我审批', en: 'Pending Approval' },
  'menu.expenses.detail': { zh: '申请详情', en: 'Expense Detail' },
  'btn.expenses.create': { zh: '新建费用', en: 'Create Expense' },
  'btn.expenses.edit': { zh: '编辑草稿', en: 'Edit Draft' },
  'btn.expenses.submit': { zh: '提交审批', en: 'Submit for Approval' },
  'btn.expenses.withdraw': { zh: '撤回申请', en: 'Withdraw Request' },
  'btn.expenses.delete': { zh: '删除草稿', en: 'Delete Draft' },
  'btn.expenses.copy': { zh: '复制为草稿', en: 'Copy as Draft' },
  'btn.expenses.export': { zh: '导出 CSV', en: 'Export CSV' },
  'btn.expenses.approve': { zh: '审批通过', en: 'Approve' },
  'btn.expenses.reject': { zh: '审批驳回', en: 'Reject' },
}, {
  'expenses.read': 'View expense requests',
  'expenses.create': 'Create and submit expense requests',
  'expenses.approve': 'Approve expense requests',
  'expenses.export': 'Export expense requests',
});

export const expensesFeature = {
  routes: [
    page('/expenses', 'ExpenseListPage', 'expenses.read', () => import('./pages/ExpenseListPage'), {
      title: '费用申请',
      titleKey: 'expenses.requests',
      moduleKey: 'expenses',
    }),
    page('/expenses/pending', 'PendingApprovalPage', 'expenses.approve', () => import('./pages/PendingApprovalPage'), {
      title: '待我审批',
      titleKey: 'expenses.pending.title',
      moduleKey: 'expenses',
    }),
    page('/expenses/:id', 'ExpenseDetailPage', 'expenses.read', () => import('./pages/ExpenseDetailPage'), {
      title: '申请详情',
      titleKey: 'expenses.detail.route',
      activeMenuPath: '/expenses',
      hideInMenu: true,
      moduleKey: 'expenses',
    }),
  ],
  jobLabels: {
    ExpenseExport: zh['jobs.label.ExpenseExport'],
    ExpenseImport: zh['jobs.label.ExpenseImport'],
  },
  dashboardWidget: () =>
    import('./components/ExpenseDashboardWidget').then((m) => ({ default: m.ExpenseDashboardWidget })),
  dashboardShortcuts: [
    { path: '/expenses/pending', name: '待我审批', nameKey: 'expenses.pending.title', iconKey: 'AuditOutlined', permissionCode: 'expenses.approve' },
    { path: '/expenses', name: '费用申请', nameKey: 'expenses.requests', iconKey: 'FileTextOutlined', permissionCode: 'expenses.read' },
  ],
};
