import type { CsrfTokenResponse, ProblemDetails } from './types';

export type ApiErrorKind = 'http' | 'network' | 'aborted';

/**
 * Normalized API error wrapping ProblemDetails, HTTP metadata, and network/abort causes.
 */
export class ApiError extends Error {
  public readonly kind: ApiErrorKind;
  public readonly status: number;
  public readonly problem?: ProblemDetails;
  public readonly retryAfterSeconds?: number;

  constructor(options: {
    message: string;
    kind: ApiErrorKind;
    status: number;
    problem?: ProblemDetails;
    retryAfterSeconds?: number;
  }) {
    super(options.message);
    this.name = 'ApiError';
    this.kind = options.kind;
    this.status = options.status;
    this.problem = options.problem;
    this.retryAfterSeconds = options.retryAfterSeconds;
  }

  get code(): string | undefined {
    return this.problem?.code;
  }

  get traceId(): string | undefined {
    return this.problem?.traceId;
  }

  get fieldErrors(): Record<string, string[]> | undefined {
    return this.problem?.errors;
  }
}

export interface ApiClientCallbacks {
  onUnauthorized?: () => void;
  onForbidden?: (error: ApiError) => void;
  onConflict?: (error: ApiError) => void;
  onRateLimited?: (error: ApiError) => void;
  onServerError?: (error: ApiError) => void;
}

let callbacks: ApiClientCallbacks = {};
let cachedCsrfToken: string | null = null;
let csrfHeaderName = 'X-CSRF-TOKEN';
let csrfPromise: Promise<string> | null = null;

export function configureApiClient(nextCallbacks: ApiClientCallbacks): void {
  callbacks = nextCallbacks;
}

export function clearCsrfToken(): void {
  cachedCsrfToken = null;
  csrfPromise = null;
}

const MUTATING_METHODS = new Set(['POST', 'PUT', 'PATCH', 'DELETE']);

function parseRetryAfter(headerValue: string | null): number | undefined {
  if (!headerValue) return undefined;
  const seconds = Number(headerValue);
  if (Number.isFinite(seconds) && seconds >= 0) {
    return Math.ceil(seconds);
  }
  const targetDate = Date.parse(headerValue);
  if (!Number.isNaN(targetDate)) {
    return Math.max(0, Math.ceil((targetDate - Date.now()) / 1000));
  }
  return undefined;
}

async function parseProblemDetails(response: Response): Promise<ProblemDetails> {
  const contentType = response.headers.get('content-type') ?? '';
  if (contentType.includes('application/problem+json') || contentType.includes('application/json')) {
    try {
      const data = (await response.json()) as Partial<ProblemDetails>;
      return {
        type: data.type ?? 'about:blank',
        title: data.title ?? response.statusText ?? '请求失败',
        status: data.status ?? response.status,
        detail: data.detail,
        code: data.code,
        traceId: data.traceId,
        errors: data.errors,
      };
    } catch {
      // Fall through to generic ProblemDetails
    }
  }
  return {
    type: 'about:blank',
    title: response.statusText || '请求失败',
    status: response.status,
  };
}

/**
 * Fetch and cache CSRF token from GET /api/v1/auth/csrf.
 */
export async function ensureCsrfToken(forceRefresh = false): Promise<string> {
  if (cachedCsrfToken && !forceRefresh) {
    return cachedCsrfToken;
  }
  if (!csrfPromise || forceRefresh) {
    csrfPromise = (async () => {
      const response = await fetch('/api/v1/auth/csrf', {
        method: 'GET',
        credentials: 'include',
        headers: {
          Accept: 'application/json',
        },
      });
      if (!response.ok) {
        const problem = await parseProblemDetails(response);
        throw new ApiError({
          message: problem.title ?? '获取安全令牌失败',
          kind: 'http',
          status: response.status,
          problem,
        });
      }
      const data = (await response.json()) as CsrfTokenResponse;
      cachedCsrfToken = data.token;
      if (data.headerName) {
        csrfHeaderName = data.headerName;
      }
      return data.token;
    })().finally(() => {
      csrfPromise = null;
    });
  }
  return csrfPromise;
}

export interface RequestOptions {
  method?: 'GET' | 'POST' | 'PUT' | 'PATCH' | 'DELETE';
  body?: unknown;
  query?: Record<string, string | number | boolean | undefined | null>;
  signal?: AbortSignal;
  headers?: Record<string, string>;
  /** Skip global error toast/handler when caller handles it inline (e.g. login form). */
  suppressGlobalError?: boolean;
  /** Skip 401 redirect/clear handler (e.g. initial /auth/me check). */
  suppressUnauthorizedHandler?: boolean;
}

function buildUrl(path: string, query?: RequestOptions['query']): string {
  if (!query) return path;
  const params = new URLSearchParams();
  for (const [key, value] of Object.entries(query)) {
    if (value !== undefined && value !== null && value !== '') {
      params.set(key, String(value));
    }
  }
  const qs = params.toString();
  return qs ? `${path}?${qs}` : path;
}

/**
 * Core same-origin API client with Cookie auth, CSRF protection, and ProblemDetails parsing.
 * Never auto-retries non-idempotent writes or login requests.
 */
export async function apiRequest<T>(path: string, options: RequestOptions = {}): Promise<T> {
  const method = options.method ?? 'GET';
  const url = buildUrl(path, options.query);
  const headers: Record<string, string> = {
    Accept: 'application/json',
    ...options.headers,
  };

  if (options.body !== undefined) {
    headers['Content-Type'] = 'application/json';
  }

  if (MUTATING_METHODS.has(method)) {
    const token = await ensureCsrfToken();
    headers[csrfHeaderName] = token;
  }

  let response: Response;
  try {
    response = await fetch(url, {
      method,
      credentials: 'include',
      headers,
      body: options.body !== undefined ? JSON.stringify(options.body) : undefined,
      signal: options.signal,
    });
  } catch (err) {
    if (err instanceof DOMException && err.name === 'AbortError') {
      throw new ApiError({
        message: '请求已取消',
        kind: 'aborted',
        status: 0,
      });
    }
    throw new ApiError({
      message: '网络连接异常，请检查网络后重试',
      kind: 'network',
      status: 0,
    });
  }

  if (!response.ok) {
    const problem = await parseProblemDetails(response);
    const retryAfterSeconds = parseRetryAfter(response.headers.get('retry-after'));
    const error = new ApiError({
      message: problem.detail || problem.title || `请求失败 (${response.status})`,
      kind: 'http',
      status: response.status,
      problem,
      retryAfterSeconds,
    });

    if (response.status === 401 && !options.suppressUnauthorizedHandler) {
      clearCsrfToken();
      callbacks.onUnauthorized?.();
    } else if (!options.suppressGlobalError) {
      if (response.status === 403) {
        callbacks.onForbidden?.(error);
      } else if (response.status === 409) {
        callbacks.onConflict?.(error);
      } else if (response.status === 429) {
        callbacks.onRateLimited?.(error);
      } else if (response.status >= 500) {
        callbacks.onServerError?.(error);
      }
    }

    throw error;
  }

  if (response.status === 204) {
    return undefined as T;
  }

  const contentType = response.headers.get('content-type') ?? '';
  if (!contentType.includes('application/json')) {
    return undefined as T;
  }

  return (await response.json()) as T;
}
