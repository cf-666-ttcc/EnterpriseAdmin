import type { ExpenseStatus } from '../types';

export const EXPENSE_STATUS_KEYS: Record<ExpenseStatus, string> = {
  Draft: 'expenses.status.draft',
  PendingApproval: 'expenses.status.pending',
  Approved: 'expenses.status.approved',
  Rejected: 'expenses.status.rejected',
  Withdrawn: 'expenses.status.withdrawn',
};
