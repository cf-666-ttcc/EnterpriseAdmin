import { apiRequest } from '@/api/client';
import type {
  CreateExpenseInput,
  ExpenseActionDto,
  ExpenseActionInput,
  ExpenseExportInput,
  ExpenseImportInput,
  ExpenseListParams,
  ExpenseRequestDto,
  UpdateExpenseInput,
} from './types';
import type { JobEnqueuedResponse } from '@/features/jobs/types';
import type { PagedResult } from '@/api/types';

export const expenseApi = {
  list: (params: ExpenseListParams, signal?: AbortSignal) =>
    apiRequest<PagedResult<ExpenseRequestDto>>('/api/v1/expenses', {
      query: {
        page: params.page ?? 1,
        pageSize: params.pageSize ?? 20,
        status: params.status,
        mineOnly: params.mineOnly,
        pendingApproval: params.pendingApproval,
        keyword: params.keyword,
        sortBy: params.sortBy,
        sortDir: params.sortDir,
      },
      signal,
    }),

  getById: (id: string, signal?: AbortSignal) =>
    apiRequest<ExpenseRequestDto>(`/api/v1/expenses/${encodeURIComponent(id)}`, { signal }),

  getTimeline: (id: string, signal?: AbortSignal) =>
    apiRequest<ExpenseActionDto[]>(`/api/v1/expenses/${encodeURIComponent(id)}/timeline`, {
      signal,
    }),

  create: (input: CreateExpenseInput) =>
    apiRequest<ExpenseRequestDto>('/api/v1/expenses', {
      method: 'POST',
      body: input,
      suppressValidationError: true,
    }),

  update: (id: string, input: UpdateExpenseInput) =>
    apiRequest<ExpenseRequestDto>(`/api/v1/expenses/${encodeURIComponent(id)}`, {
      method: 'PATCH',
      body: input,
      suppressValidationError: true,
    }),

  submit: (id: string, input: ExpenseActionInput) =>
    apiRequest<ExpenseRequestDto>(`/api/v1/expenses/${encodeURIComponent(id)}/submit`, {
      method: 'POST',
      body: input,
    }),

  withdraw: (id: string, input: ExpenseActionInput) =>
    apiRequest<ExpenseRequestDto>(`/api/v1/expenses/${encodeURIComponent(id)}/withdraw`, {
      method: 'POST',
      body: input,
    }),

  delete: (id: string, rowVersion: string) =>
    apiRequest<void>(`/api/v1/expenses/${encodeURIComponent(id)}`, {
      method: 'DELETE',
      query: { rowVersion },
    }),

  approve: (id: string, input: ExpenseActionInput) =>
    apiRequest<ExpenseRequestDto>(`/api/v1/expenses/${encodeURIComponent(id)}/approve`, {
      method: 'POST',
      body: input,
    }),

  reject: (id: string, input: ExpenseActionInput & { reason: string }) =>
    apiRequest<ExpenseRequestDto>(`/api/v1/expenses/${encodeURIComponent(id)}/reject`, {
      method: 'POST',
      body: input,
    }),

  exportCsv: (input: ExpenseExportInput) =>
    apiRequest<JobEnqueuedResponse>('/api/v1/expenses/exports', {
      method: 'POST',
      body: input,
    }),

  importDrafts: (input: ExpenseImportInput) =>
    apiRequest<JobEnqueuedResponse>('/api/v1/expenses/imports', {
      method: 'POST',
      body: input,
      suppressValidationError: true,
    }),
};
