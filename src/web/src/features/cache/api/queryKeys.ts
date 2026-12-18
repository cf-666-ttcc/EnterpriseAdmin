export const cacheKeys = {
  all: ['cache'] as const,
  overview: ['cache', 'overview'] as const,
  preview: (regionKey: string | null) => ['cache', 'preview', regionKey] as const,
};
