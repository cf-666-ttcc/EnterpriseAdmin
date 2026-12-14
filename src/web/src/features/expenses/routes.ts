import { page } from '@/app/featureRoute';

export const expensesFeature = {
  routes: [
    page('/expenses', 'ExpenseListPage', 'expenses.read', () => import('./ExpenseListPage')),
    page('/expenses/pending', 'PendingApprovalPage', 'expenses.approve', () => import('./PendingApprovalPage')),
    page('/expenses/:id', 'ExpenseDetailPage', 'expenses.read', () => import('./ExpenseDetailPage')),
  ],
  jobLabels: {
    ExpenseExport: '费用申请导出 (CSV)',
    ExpenseImport: '费用草稿批量导入',
  },
};
