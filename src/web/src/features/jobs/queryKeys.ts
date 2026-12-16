export const jobsKeys = {
  all: ['jobs'] as const,
  detail: (id?: string) => ['jobs', 'detail', id] as const,
  list: (page: number, pageSize: number) => ['jobs', { page, pageSize }] as const,
};
