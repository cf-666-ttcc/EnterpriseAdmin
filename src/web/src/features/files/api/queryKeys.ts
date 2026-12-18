import type { FileListParams } from '../types';

export const filesKeys = {
  all: ['files'] as const,
  purposes: ['files', 'purposes'] as const,
  stats: ['files', 'stats'] as const,
  list: (params: FileListParams) => ['files', 'list', params] as const,
};
