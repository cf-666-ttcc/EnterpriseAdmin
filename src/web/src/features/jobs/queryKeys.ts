export const jobsKeys = {
  all: ['jobs'] as const,
  list: (page: number, pageSize: number) => ['jobs', { page, pageSize }] as const,
};
