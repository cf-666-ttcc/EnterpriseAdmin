import type { CurrencyCode } from '@/api/types';

export type ExpenseStatus =
  | 'Draft'
  | 'PendingApproval'
  | 'Approved'
  | 'Rejected'
  | 'Withdrawn';

export interface ExpenseRequestDto {
  id: string;
  applicantId: string;
  applicantName: string;
  departmentIdSnapshot: string;
  departmentNameSnapshot: string;
  /** Decimal amount serialized as string to avoid floating-point precision loss. */
  amount: string;
  currency: CurrencyCode;
  reason: string;
  status: ExpenseStatus;
  rowVersion: string;
  createdAtUtc: string;
  updatedAtUtc: string;
  submittedAtUtc?: string | null;
}

export interface ExpenseActionDto {
  id: string;
  expenseRequestId: string;
  action: string;
  actorId: string;
  actorName: string;
  reason?: string | null;
  createdAtUtc: string;
}

export interface CreateExpenseInput {
  amount: string;
  currency: CurrencyCode;
  reason: string;
}

export interface UpdateExpenseInput {
  amount: string;
  currency: CurrencyCode;
  reason: string;
  rowVersion: string;
}

export interface ExpenseActionInput {
  rowVersion: string;
  reason?: string;
}

export interface ExpenseListParams {
  page?: number;
  pageSize?: number;
  status?: ExpenseStatus;
  mineOnly?: boolean;
  pendingApproval?: boolean;
  keyword?: string;
  sortBy?: 'createdAt' | 'updatedAt' | 'amount' | 'status';
  sortDir?: 'asc' | 'desc';
}

export interface ExpenseExportInput {
  status?: ExpenseStatus;
  mineOnly?: boolean;
  keyword?: string;
}

export interface ExpenseImportRowInput {
  rowNumber: number;
  amount: string;
  currency: CurrencyCode;
  reason: string;
}

export interface ExpenseImportInput {
  batchKey?: string;
  rows: ExpenseImportRowInput[];
}
