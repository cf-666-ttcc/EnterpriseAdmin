import type { ExpenseListParams } from '../types';

export const expensesKeys = {
  all: ['expenses'] as const,
  list: (params: ExpenseListParams) => ['expenses', 'list', params] as const,
  pending: (params: ExpenseListParams) => ['expenses', 'pending', params] as const,
  detail: (id: string) => ['expenses', 'detail', id] as const,
  timeline: (id: string) => ['expenses', 'detail', id, 'timeline'] as const,
};
