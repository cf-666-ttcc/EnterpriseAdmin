import { openapiClient, unwrapOpenApi } from '@/api/openapiClient';
import type {
  CreateExpenseInput,
  ExpenseActionDto,
  ExpenseActionInput,
  ExpenseExportInput,
  ExpenseImportInput,
  ExpenseListParams,
  ExpenseRequestDto,
  UpdateExpenseInput,
} from '../types';
import type { EnqueuedJobResponse as JobEnqueuedResponse } from '@/api/types';
import type { PagedResult } from '@/api/types';

export const expenseApi = {
  list: (params: ExpenseListParams, signal?: AbortSignal) =>
    unwrapOpenApi<PagedResult<ExpenseRequestDto>>(
      openapiClient.GET('/api/v1/expenses', {
        params: {
          query: {
            Page: params.page ?? 1,
            PageSize: params.pageSize ?? 20,
            Status: params.status,
            MineOnly: params.mineOnly,
            PendingApproval: params.pendingApproval,
            Keyword: params.keyword,
            SortBy: params.sortBy,
            SortDir: params.sortDir,
          },
        },
        signal,
      }),
      'GET',
    ),

  getById: (id: string, signal?: AbortSignal) =>
    unwrapOpenApi<ExpenseRequestDto>(
      openapiClient.GET('/api/v1/expenses/{id}', {
        params: { path: { id } },
        signal,
      }),
      'GET',
    ),

  getTimeline: (id: string, signal?: AbortSignal) =>
    unwrapOpenApi<ExpenseActionDto[]>(
      openapiClient.GET('/api/v1/expenses/{id}/timeline', {
        params: { path: { id } },
        signal,
      }),
      'GET',
    ),

  create: (input: CreateExpenseInput) =>
    unwrapOpenApi<ExpenseRequestDto>(
      openapiClient.POST('/api/v1/expenses', {
        body: {
          amount: input.amount,
          currency: input.currency,
          reason: input.reason,
        },
      }),
      'POST',
    ),

  update: (id: string, input: UpdateExpenseInput) =>
    unwrapOpenApi<ExpenseRequestDto>(
      openapiClient.PATCH('/api/v1/expenses/{id}', {
        params: { path: { id } },
        body: {
          amount: input.amount,
          currency: input.currency,
          reason: input.reason,
          rowVersion: input.rowVersion,
        },
      }),
      'PATCH',
    ),

  submit: (id: string, input: ExpenseActionInput) =>
    unwrapOpenApi<ExpenseRequestDto>(
      openapiClient.POST('/api/v1/expenses/{id}/submit', {
        params: { path: { id } },
        body: {
          rowVersion: input.rowVersion,
          reason: input.reason ?? null,
        },
      }),
      'POST',
    ),

  withdraw: (id: string, input: ExpenseActionInput) =>
    unwrapOpenApi<ExpenseRequestDto>(
      openapiClient.POST('/api/v1/expenses/{id}/withdraw', {
        params: { path: { id } },
        body: {
          rowVersion: input.rowVersion,
          reason: input.reason ?? null,
        },
      }),
      'POST',
    ),

  delete: (id: string, rowVersion: string) =>
    unwrapOpenApi<void>(
      openapiClient.DELETE('/api/v1/expenses/{id}', {
        params: { path: { id }, query: { rowVersion } },
      }),
      'DELETE',
    ),

  approve: (id: string, input: ExpenseActionInput) =>
    unwrapOpenApi<ExpenseRequestDto>(
      openapiClient.POST('/api/v1/expenses/{id}/approve', {
        params: { path: { id } },
        body: {
          rowVersion: input.rowVersion,
          reason: input.reason ?? null,
        },
      }),
      'POST',
    ),

  reject: (id: string, input: ExpenseActionInput & { reason: string }) =>
    unwrapOpenApi<ExpenseRequestDto>(
      openapiClient.POST('/api/v1/expenses/{id}/reject', {
        params: { path: { id } },
        body: {
          rowVersion: input.rowVersion,
          reason: input.reason,
        },
      }),
      'POST',
    ),

  exportCsv: (input: ExpenseExportInput) =>
    unwrapOpenApi<JobEnqueuedResponse>(
      openapiClient.POST('/api/v1/expenses/exports', {
        body: {
          status: input.status ?? null,
          mineOnly: input.mineOnly ?? null,
          keyword: input.keyword ?? null,
        },
      }),
      'POST',
    ),

  importDrafts: (input: ExpenseImportInput) =>
    unwrapOpenApi<JobEnqueuedResponse>(
      openapiClient.POST('/api/v1/expenses/imports', {
        body: {
          batchKey: input.batchKey ?? null,
          rows: input.rows,
        },
      }),
      'POST',
    ),
};
