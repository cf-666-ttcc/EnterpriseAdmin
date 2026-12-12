import { QueryClient } from '@tanstack/react-query';
import { ApiError } from '@/api/client';

/**
 * Global TanStack Query client.
 * - Mutations never auto-retry (prevents duplicate non-idempotent writes).
 * - Queries do not retry on 4xx client/auth/conflict errors or aborted requests.
 */
export const queryClient = new QueryClient({
  defaultOptions: {
    queries: {
      staleTime: 30_000,
      refetchOnWindowFocus: false,
      retry: (failureCount, error) => {
        if (error instanceof ApiError) {
          if (error.kind === 'aborted') return false;
          if (error.status >= 400 && error.status < 500) return false;
        }
        return failureCount < 1;
      },
    },
    mutations: {
      retry: false,
    },
  },
});
