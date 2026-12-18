export const dictionariesKeys = {
  all: ['dictionaries'] as const,
  references: (code: string | null, itemId: string | null) =>
    ['dictionaries', 'references', code, itemId] as const,
};

export const settingsKeys = {
  all: ['system-settings'] as const,
  groups: ['system-settings', 'groups'] as const,
  publicBrand: ['system-settings', 'public-brand'] as const,
  history: (group: string | undefined, page: number, pageSize: number) =>
    ['system-settings', 'history', { group, page, pageSize }] as const,
};
