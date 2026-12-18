import type { components } from '@openapi-schema';

type Schemas = components['schemas'];

export type ExpenseRequestDto = Schemas['ExpenseRequestDto'];
export type ExpenseStatus = ExpenseRequestDto['status'];

export type ExpenseActionDto = Schemas['ExpenseActionDto'];

export type CreateExpenseInput = Schemas['CreateExpenseRequest'];
export type UpdateExpenseInput = Schemas['UpdateExpenseRequest'];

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

export type ExpenseImportRowInput = Schemas['ExpenseImportRowPayload'];

export interface ExpenseImportInput {
  batchKey?: string;
  rows: ExpenseImportRowInput[];
}
