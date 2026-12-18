export const rolesKeys = {
  all: ['roles'] as const,
  catalog: ['permissions', 'catalog'] as const,
  members: (roleId: string, params?: Record<string, unknown>) =>
    ['roles', roleId, 'members', params ?? {}] as const,
  effective: (userId: string) => ['permissions', 'effective', userId] as const,
};

export const menusKeys = {
  all: ['menus'] as const,
  tree: ['menus', 'tree'] as const,
};
