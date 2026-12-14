import type { ExpenseStatus } from './types';

export const EXPENSE_STATUS_OPTIONS: { label: string; value: ExpenseStatus }[] = [
  { label: '草稿', value: 'Draft' },
  { label: '待审批', value: 'PendingApproval' },
  { label: '已通过', value: 'Approved' },
  { label: '已驳回', value: 'Rejected' },
  { label: '已撤回', value: 'Withdrawn' },
];
