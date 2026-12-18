import createClient, { type Middleware } from 'openapi-fetch';
import type { paths } from '@openapi-schema';
import {
  ensureCsrfToken,
  getCsrfHeaderName,
  handleApiErrorResponse,
  handleApiNetworkError,
  isMutatingMethod,
  type ApiErrorHandlingOptions,
} from './client';

const csrfMiddleware: Middleware = {
  async onRequest({ request }) {
    if (!request.headers.has('Accept')) {
      request.headers.set('Accept', 'application/json');
    }
    if (isMutatingMethod(request.method)) {
      const token = await ensureCsrfToken(false, request.signal);
      request.headers.set(getCsrfHeaderName(), token);
    }
    return request;
  },
};

function resolveDefaultBaseUrl(): string {
  if (typeof window !== 'undefined' && window.location?.origin && window.location.origin !== 'null') {
    return window.location.origin;
  }
  return '';
}

/**
 * Strongly-typed OpenAPI fetch client bound to `@openapi-schema` (`openapi.generated.ts` in Full edition,
 * `openapi.framework.generated.ts` in Framework edition), sharing cookie auth and CSRF protection with `apiRequest`.
 */
export const openapiClient = createClient<paths>({
  baseUrl: resolveDefaultBaseUrl(),
  credentials: 'include',
  fetch: (input: Request) => globalThis.fetch(input),
  querySerializer(query) {
    const params = new URLSearchParams();
    for (const [key, value] of Object.entries(query)) {
      if (value === undefined || value === null || value === '') continue;
      if (Array.isArray(value)) {
        for (const item of value) {
          if (item !== undefined && item !== null && item !== '') {
            params.append(key, String(item));
          }
        }
      } else {
        params.set(key, String(value));
      }
    }
    return params.toString();
  },
});

openapiClient.use(csrfMiddleware);

/**
 * Builds a `multipart/form-data` `bodySerializer` for single-file uploads (`POST /api/v1/files`)
 * so `openapi-fetch` leaves `Content-Type` unset and lets the browser emit the boundary header.
 */
export function createFileUploadBodySerializer(file: File): () => FormData {
  return () => {
    const formData = new FormData();
    formData.append('file', file);
    return formData;
  };
}

interface OpenApiResult {
  data?: unknown;
  error?: unknown;
  response: Response;
}

/**
 * Unwraps an `openapi-fetch` response into its typed payload or throws a normalized `ApiError`
 * through the same ProblemDetails parser and global callback pipeline as `apiRequest`.
 */
export async function unwrapOpenApi<T>(
  requestPromise: Promise<OpenApiResult>,
  method: 'GET' | 'POST' | 'PUT' | 'PATCH' | 'DELETE',
  options: ApiErrorHandlingOptions = {},
): Promise<T> {
  let result: OpenApiResult;
  try {
    result = await requestPromise;
  } catch (err) {
    handleApiNetworkError(err, options);
  }

  if (!result.response.ok) {
    await handleApiErrorResponse(result.response, method, options, result.error);
  }

  return result.data as T;
}
