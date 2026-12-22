/**
 * Shared cache identities used by both feature pages and shared selector controls.
 * Keeping these keys in the API layer prevents the shared UI from duplicating
 * string literals while avoiding a dependency from shared components into a feature.
 */
export const departmentsKeys = {
  all: ['departments'] as const,
  tree: ['departments', 'tree'] as const,
};

export const positionsKeys = {
  all: ['positions'] as const,
  batch: (id?: string) => ['positions', 'batch', id] as const,
  list: <T>(params: T) => ['positions', 'list', params] as const,
  detail: (id: string) => ['positions', 'detail', id] as const,
};

export const usersKeys = {
  all: ['users'] as const,
  list: <T>(params: T) => ['users', 'list', params] as const,
  detail: (id: string) => ['users', 'detail', id] as const,
  history: (id: string, page = 1) => ['users', 'history', id, page] as const,
};

export const rolesKeys = {
  all: ['roles'] as const,
  catalog: ['permissions', 'catalog'] as const,
  members: (roleId: string, params?: Record<string, unknown>) =>
    ['roles', roleId, 'members', params ?? {}] as const,
  effective: (userId: string) => ['permissions', 'effective', userId] as const,
};

export const dictionariesKeys = {
  all: ['dictionaries'] as const,
  references: (code: string | null, itemId: string | null) =>
    ['dictionaries', 'references', code, itemId] as const,
};

export const profileKeys = {
  all: ['profile'] as const,
  detail: ['profile', 'detail'] as const,
  preferences: ['profile', 'preferences'] as const,
  sessions: ['profile', 'sessions'] as const,
  authHistory: (page: number, pageSize: number) =>
    ['profile', 'auth-history', page, pageSize] as const,
};
