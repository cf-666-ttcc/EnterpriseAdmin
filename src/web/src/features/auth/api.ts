import { apiRequest, clearCsrfToken } from '@/api/client';
import type { ChangePasswordInput, LoginInput } from './types';
import type { CurrentUser } from '@/api/types';

export const authApi = {
  me: (signal?: AbortSignal) =>
    apiRequest<CurrentUser>('/api/v1/auth/me', {
      signal,
      suppressUnauthorizedHandler: true,
      suppressGlobalError: true,
    }),

  login: async (input: LoginInput) => {
    const result = await apiRequest<CurrentUser>('/api/v1/auth/login', {
      method: 'POST',
      body: input,
      suppressGlobalError: true,
      suppressUnauthorizedHandler: true,
    });
    clearCsrfToken();
    return result;
  },

  logout: async () => {
    try {
      await apiRequest<void>('/api/v1/auth/logout', {
        method: 'POST',
        suppressGlobalError: true,
      });
    } finally {
      clearCsrfToken();
    }
  },

  changePassword: async (input: ChangePasswordInput) => {
    await apiRequest<void>('/api/v1/auth/change-password', {
      method: 'POST',
      body: input,
      suppressGlobalError: true,
    });
    clearCsrfToken();
  },
};
