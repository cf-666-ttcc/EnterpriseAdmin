export const assetsKeys = {
  all: ['assets'] as const,
  list: (keyword: string, page: number, pageSize: number) => ['assets', keyword, page, pageSize] as const,
  detail: (id: string | null) => ['asset-detail', id] as const,
};
