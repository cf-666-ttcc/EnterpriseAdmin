import type { PositionListParams, UserListParams } from '../types';

export const departmentsKeys = {
  all: ['departments'] as const,
  tree: ['departments', 'tree'] as const,
};

export const positionsKeys = {
  all: ['positions'] as const,
  batch: (id?: string) => ['positions', 'batch', id] as const,
  list: (params: PositionListParams) => ['positions', 'list', params] as const,
  detail: (id: string) => ['positions', 'detail', id] as const,
};

export const usersKeys = {
  all: ['users'] as const,
  list: (params: UserListParams) => ['users', 'list', params] as const,
  detail: (id: string) => ['users', 'detail', id] as const,
  history: (id: string, page = 1) => ['users', 'history', id, page] as const,
};
