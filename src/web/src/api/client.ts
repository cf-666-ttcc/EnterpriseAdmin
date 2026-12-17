import type { CsrfTokenResponse, ProblemDetails } from './types';
import { hasTranslation, translate, translateFieldMessage } from '@/shared/i18n';

export type ApiErrorKind = 'http' | 'network' | 'aborted';

export type ApiErrorCategory =
  | 'unauthorized'
  | 'forbidden'
  | 'not_found'
  | 'validation'
  | 'conflict'
  | 'rate_limited'
  | 'server'
  | 'network'
  | 'aborted'
  | 'unknown';

function resolveErrorCategory(kind: ApiErrorKind, status: number): ApiErrorCategory {
  if (kind === 'aborted') return 'aborted';
  if (kind === 'network') return 'network';
  if (status === 401) return 'unauthorized';
  if (status === 403) return 'forbidden';
  if (status === 404) return 'not_found';
  if (status === 400 || status === 422) return 'validation';
  if (status === 409) return 'conflict';
  if (status === 429) return 'rate_limited';
  if (status >= 500) return 'server';
  return 'unknown';
}

/**
 * Normalized API error wrapping ProblemDetails, HTTP metadata, and network/abort causes.
 */
export class ApiError extends Error {
  public readonly kind: ApiErrorKind;
  public readonly category: ApiErrorCategory;
  public readonly status: number;
  public readonly problem?: ProblemDetails;
  public readonly retryAfterSeconds?: number;
  /** True when the global API client callback already surfaced UI feedback for this error. */
  public globalHandled: boolean;

  constructor(options: {
    message: string;
    kind: ApiErrorKind;
    status: number;
    problem?: ProblemDetails;
    retryAfterSeconds?: number;
    globalHandled?: boolean;
  }) {
    super(options.message);
    this.name = 'ApiError';
    this.kind = options.kind;
    this.category = resolveErrorCategory(options.kind, options.status);
    this.status = options.status;
    this.problem = options.problem;
    this.retryAfterSeconds = options.retryAfterSeconds;
    this.globalHandled = Boolean(options.globalHandled);
  }

  get code(): string | undefined {
    return this.problem?.code;
  }

  get traceId(): string | undefined {
    return this.problem?.traceId;
  }

  get localizedMessage(): string {
    const key = `errors.${this.code}`;
    if (this.code && hasTranslation(key)) return translate(key);
    return this.problem?.detail || this.problem?.title || this.message;
  }

  get fieldErrors(): Record<string, string[]> | undefined {
    const fields = this.problem?.errors;
    return fields && Object.fromEntries(
      Object.entries(fields).map(([name, messages]) => [name, messages.map(translateFieldMessage)]),
    );
  }
}

export interface ApiClientCallbacks {
  onUnauthorized?: () => void;
  onBadRequest?: (error: ApiError) => void;
  onForbidden?: (error: ApiError) => void;
  onNotFound?: (error: ApiError) => void;
  onConflict?: (error: ApiError) => void;
  onRateLimited?: (error: ApiError) => void;
  onServerError?: (error: ApiError) => void;
  onNetworkError?: (error: ApiError) => void;
}

let callbacks: ApiClientCallbacks = {};
let cachedCsrfToken: string | null = null;
let csrfHeaderName = 'X-CSRF-TOKEN';
let csrfPromise: Promise<string> | null = null;
let csrfGeneration = 0;

export function configureApiClient(nextCallbacks: ApiClientCallbacks): void {
  callbacks = nextCallbacks;
}

export function clearCsrfToken(): void {
  csrfGeneration += 1;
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

function createAbortError(): ApiError {
  return new ApiError({
    message: translate('errors.requestAborted'),
    kind: 'aborted',
    status: 0,
  });
}

function raceWithAbort<T>(promise: Promise<T>, signal?: AbortSignal): Promise<T> {
  if (!signal) return promise;
  if (signal.aborted) {
    return Promise.reject(createAbortError());
  }
  return new Promise<T>((resolve, reject) => {
    const onAbort = () => reject(createAbortError());
    signal.addEventListener('abort', onAbort, { once: true });
    promise.then(
      (value) => {
        signal.removeEventListener('abort', onAbort);
        resolve(value);
      },
      (err) => {
        signal.removeEventListener('abort', onAbort);
        reject(err);
      },
    );
  });
}

async function parseProblemDetails(response: Response): Promise<ProblemDetails> {
  const headerTraceId =
    response.headers.get('x-correlation-id') ?? response.headers.get('x-trace-id') ?? undefined;
  const contentType = response.headers.get('content-type') ?? '';
  if (contentType.includes('application/problem+json') || contentType.includes('application/json')) {
    try {
      const data = (await response.json()) as Partial<ProblemDetails>;
      return {
        type: data.type ?? 'about:blank',
        title: data.title ?? response.statusText ?? translate('errors.requestFailed'),
        status: data.status ?? response.status,
        detail: data.detail,
        code: data.code,
        traceId: data.traceId ?? headerTraceId,
        errors: data.errors,
      };
    } catch {
      // Fall through to generic ProblemDetails
    }
  }
  return {
    type: 'about:blank',
    title: response.statusText || translate('errors.requestFailed'),
    status: response.status,
    traceId: headerTraceId,
  };
}

/**
 * Fetch and cache CSRF token from GET /api/v1/auth/csrf.
 * Uses a generation counter so stale in-flight fetches never overwrite post-login/post-logout state.
 */
export async function ensureCsrfToken(forceRefresh = false, signal?: AbortSignal): Promise<string> {
  if (signal?.aborted) {
    throw createAbortError();
  }
  if (cachedCsrfToken && !forceRefresh) {
    return cachedCsrfToken;
  }
  if (!csrfPromise || forceRefresh) {
    if (forceRefresh) {
      csrfGeneration += 1;
      cachedCsrfToken = null;
    }
    const requestGen = csrfGeneration;
    const activePromise = (async () => {
      let response: Response;
      try {
        response = await fetch('/api/v1/auth/csrf', {
          method: 'GET',
          credentials: 'include',
          headers: {
            Accept: 'application/json',
          },
        });
      } catch (err) {
        if (err instanceof DOMException && err.name === 'AbortError') {
          throw createAbortError();
        }
        throw new ApiError({
          message: translate('errors.csrfNetworkError'),
          kind: 'network',
          status: 0,
        });
      }
      if (!response.ok) {
        const problem = await parseProblemDetails(response);
        throw new ApiError({
          message: problem.detail || problem.title || translate('errors.csrfFailed'),
          kind: 'http',
          status: response.status,
          problem,
        });
      }
      const data = (await response.json()) as CsrfTokenResponse;
      // Only commit to cache if no clearCsrfToken/forceRefresh occurred while in-flight
      if (requestGen === csrfGeneration) {
        cachedCsrfToken = data.token;
        if (data.headerName) {
          csrfHeaderName = data.headerName;
        }
      }
      return data.token;
    })().finally(() => {
      if (csrfPromise === activePromise) {
        csrfPromise = null;
      }
    });
    csrfPromise = activePromise;
  }
  return raceWithAbort(csrfPromise, signal);
}

export interface RequestOptions {
  method?: 'GET' | 'POST' | 'PUT' | 'PATCH' | 'DELETE';
  body?: unknown;
  query?: Record<string, string | number | boolean | undefined | null>;
  signal?: AbortSignal;
  headers?: Record<string, string>;
  /** Skip all global error toast/handler when caller renders every error inline (e.g. login form). */
  suppressGlobalError?: boolean;
  /** Skip global toast for 400/422 validation errors when the calling form renders field/inline errors. */
  suppressValidationError?: boolean;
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

function dispatchGlobalHttpError(error: ApiError, method: string): boolean {
  if (error.category === 'validation' && callbacks.onBadRequest) {
    callbacks.onBadRequest(error);
    return true;
  }
  if (error.category === 'forbidden' && callbacks.onForbidden) {
    callbacks.onForbidden(error);
    return true;
  }
  if (error.category === 'not_found' && MUTATING_METHODS.has(method) && callbacks.onNotFound) {
    callbacks.onNotFound(error);
    return true;
  }
  if (error.category === 'conflict' && callbacks.onConflict) {
    callbacks.onConflict(error);
    return true;
  }
  if (error.category === 'rate_limited' && callbacks.onRateLimited) {
    callbacks.onRateLimited(error);
    return true;
  }
  if (error.category === 'server' && callbacks.onServerError) {
    callbacks.onServerError(error);
    return true;
  }
  return false;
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

  const isFormData = typeof FormData !== 'undefined' && options.body instanceof FormData;
  if (options.body !== undefined && !isFormData) {
    headers['Content-Type'] = 'application/json';
  }

  if (MUTATING_METHODS.has(method)) {
    try {
      const token = await ensureCsrfToken(false, options.signal);
      headers[csrfHeaderName] = token;
    } catch (err) {
      if (err instanceof ApiError) {
        if (err.category === 'network' && !options.suppressGlobalError && callbacks.onNetworkError) {
          callbacks.onNetworkError(err);
          err.globalHandled = true;
        } else if (err.kind === 'http' && !options.suppressGlobalError) {
          err.globalHandled = dispatchGlobalHttpError(err, 'GET');
        }
      }
      throw err;
    }
  }

  let response: Response;
  try {
    response = await fetch(url, {
      method,
      credentials: 'include',
      headers,
      body:
        options.body === undefined
          ? undefined
          : isFormData
            ? (options.body as FormData)
            : JSON.stringify(options.body),
      signal: options.signal,
    });
  } catch (err) {
    if (err instanceof DOMException && err.name === 'AbortError') {
      throw createAbortError();
    }
    const netError = new ApiError({
      message: translate('errors.networkError'),
      kind: 'network',
      status: 0,
    });
    if (!options.suppressGlobalError && callbacks.onNetworkError) {
      callbacks.onNetworkError(netError);
      netError.globalHandled = true;
    }
    throw netError;
  }

  if (!response.ok) {
    const problem = await parseProblemDetails(response);
    const retryAfterSeconds = parseRetryAfter(response.headers.get('retry-after'));
    const error = new ApiError({
      message:
        problem.detail ||
        problem.title ||
        translate('errors.requestFailedStatus', { status: response.status }),
      kind: 'http',
      status: response.status,
      problem,
      retryAfterSeconds,
    });

    if (response.status === 401 && !options.suppressUnauthorizedHandler) {
      clearCsrfToken();
      if (callbacks.onUnauthorized) {
        callbacks.onUnauthorized();
        error.globalHandled = true;
      }
    } else {
      if (response.status === 400 && problem.code === 'CSRF_VALIDATION_FAILED') {
        clearCsrfToken();
      }
      const skipForValidation =
        Boolean(options.suppressValidationError) && error.category === 'validation';
      if (!options.suppressGlobalError && !skipForValidation) {
        error.globalHandled = dispatchGlobalHttpError(error, method);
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

/**
 * Downloads a protected file via fetch so HTTP 401/403/404 ProblemDetails are surfaced cleanly
 * as UI notifications rather than navigating a browser tab to raw JSON.
 */
export async function downloadProtectedFile(url: string, fallbackFileName: string): Promise<void> {
  let response: Response;
  try {
    response = await fetch(url, {
      method: 'GET',
      credentials: 'include',
    });
  } catch {
    const netError = new ApiError({
      message: translate('errors.downloadNetworkError'),
      kind: 'network',
      status: 0,
    });
    if (callbacks.onNetworkError) {
      callbacks.onNetworkError(netError);
      netError.globalHandled = true;
    }
    throw netError;
  }

  if (!response.ok) {
    const problem = await parseProblemDetails(response);
    const error = new ApiError({
      message:
        problem.detail ||
        problem.title ||
        translate('errors.downloadFailedStatus', { status: response.status }),
      kind: 'http',
      status: response.status,
      problem,
    });
    if (response.status === 401) {
      clearCsrfToken();
      if (callbacks.onUnauthorized) {
        callbacks.onUnauthorized();
        error.globalHandled = true;
      }
    } else if (response.status === 404 && callbacks.onNotFound) {
      callbacks.onNotFound(error);
      error.globalHandled = true;
    } else {
      error.globalHandled = dispatchGlobalHttpError(error, 'GET');
    }
    throw error;
  }

  const disposition = response.headers.get('content-disposition') ?? '';
  const utf8Match = /filename\*=UTF-8''([^;]+)/i.exec(disposition);
  const asciiMatch = /filename="?([^";]+)"?/i.exec(disposition);
  const fileName = utf8Match?.[1]
    ? decodeURIComponent(utf8Match[1])
    : asciiMatch?.[1] || fallbackFileName;

  const blob = await response.blob();
  const objectUrl = URL.createObjectURL(blob);
  try {
    const anchor = document.createElement('a');
    anchor.href = objectUrl;
    anchor.download = fileName;
    document.body.appendChild(anchor);
    anchor.click();
    document.body.removeChild(anchor);
  } finally {
    URL.revokeObjectURL(objectUrl);
  }
}
