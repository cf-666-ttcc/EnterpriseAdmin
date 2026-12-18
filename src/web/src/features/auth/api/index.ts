import { clearCsrfToken } from '@/api/client';
import { openapiClient, unwrapOpenApi } from '@/api/openapiClient';
import type { ChangePasswordInput, LoginInput } from '../types';
import type { CurrentUser } from '@/api/types';

export const authApi = {
  me: (signal?: AbortSignal) =>
    unwrapOpenApi<CurrentUser>(
      openapiClient.GET('/api/v1/auth/me', { signal }),
      'GET',
      {
        suppressUnauthorizedHandler: true,
        suppressGlobalError: true,
      },
    ),

  login: async (input: LoginInput) => {
    const result = await unwrapOpenApi<CurrentUser>(
      openapiClient.POST('/api/v1/auth/login', {
        body: input,
      }),
      'POST',
      {
        suppressUnauthorizedHandler: true,
      },
    );
    clearCsrfToken();
    return result;
  },

  logout: async () => {
    try {
      await unwrapOpenApi<void>(
        openapiClient.POST('/api/v1/auth/logout'),
        'POST',
        { suppressGlobalError: true },
      );
    } finally {
      clearCsrfToken();
    }
  },

  changePassword: async (input: ChangePasswordInput) => {
    await unwrapOpenApi<void>(
      openapiClient.POST('/api/v1/auth/change-password', {
        body: input,
      }),
      'POST',
    );
    clearCsrfToken();
  },
};
