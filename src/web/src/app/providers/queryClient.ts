import { QueryClient } from '@tanstack/react-query';
import { ApiError } from '@/api/client';

/**
 * Global TanStack Query client.
 * - Mutations never auto-retry (prevents duplicate non-idempotent writes).
 * - Queries never retry aborted requests or 4xx client/auth/validation/conflict/rate-limit errors.
 */
export const queryClient = new QueryClient({
  defaultOptions: {
    queries: {
      staleTime: 30_000,
      refetchOnWindowFocus: false,
      retry: (failureCount, error) => {
        if (error instanceof ApiError) {
          if (
            error.category === 'aborted' ||
            error.category === 'unauthorized' ||
            error.category === 'forbidden' ||
            error.category === 'not_found' ||
            error.category === 'validation' ||
            error.category === 'conflict' ||
            error.category === 'rate_limited'
          ) {
            return false;
          }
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
