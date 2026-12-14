import type { UserListParams } from './types';

export const departmentsKeys = {
  all: ['departments'] as const,
  tree: ['departments', 'tree'] as const,
};

export const usersKeys = {
  all: ['users'] as const,
  list: (params: UserListParams) => ['users', 'list', params] as const,
};
