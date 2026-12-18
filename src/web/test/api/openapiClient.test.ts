import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import {
  ApiError,
  clearCsrfToken,
  configureApiClient,
} from '@/api/client';
import {
  createFileUploadBodySerializer,
  openapiClient,
  unwrapOpenApi,
} from '@/api/openapiClient';

function jsonResponse(body: unknown, init: ResponseInit = {}): Response {
  const headers = new Headers(init.headers);
  if (!headers.has('content-type')) {
    headers.set('content-type', 'application/json');
  }
  return new Response(JSON.stringify(body), { ...init, headers });
}

describe('api/openapiClient', () => {
  const originalFetch = globalThis.fetch;

  beforeEach(() => {
    clearCsrfToken();
    configureApiClient({});
  });

  afterEach(() => {
    globalThis.fetch = originalFetch;
    clearCsrfToken();
    configureApiClient({});
    vi.restoreAllMocks();
  });

  it('strips undefined, null, and empty string query params on GET without fetching CSRF', async () => {
    const fetchMock = vi.fn<typeof fetch>().mockResolvedValueOnce(
      jsonResponse({ items: [], total: 0, page: 1, pageSize: 20 }),
    );
    globalThis.fetch = fetchMock;

    await unwrapOpenApi(
      openapiClient.GET('/api/v1/positions', {
        params: {
          query: {
            page: 1,
            pageSize: 20,
            keyword: '',
            departmentId: undefined,
            category: 'tech',
          },
        },
      }),
      'GET',
    );

    expect(fetchMock).toHaveBeenCalledTimes(1);
    const req = fetchMock.mock.calls[0]![0] as Request;
    const url = new URL(req.url, 'http://localhost');
    expect(url.pathname).toBe('/api/v1/positions');
    expect(url.searchParams.get('page')).toBe('1');
    expect(url.searchParams.get('pageSize')).toBe('20');
    expect(url.searchParams.get('category')).toBe('tech');
    expect(url.searchParams.has('keyword')).toBe(false);
    expect(url.searchParams.has('departmentId')).toBe(false);
    expect(req.headers.get('X-CSRF-TOKEN')).toBeNull();
  });

  it('fetches and caches CSRF token for mutating requests', async () => {
    const fetchMock = vi
      .fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({ token: 'csrf-tok-1', headerName: 'X-CSRF-TOKEN' }),
      )
      .mockResolvedValueOnce(new Response(null, { status: 204 }))
      .mockResolvedValueOnce(new Response(null, { status: 204 }));
    globalThis.fetch = fetchMock;

    await unwrapOpenApi<void>(
      openapiClient.POST('/api/v1/notifications/{id}/read', {
        params: { path: { id: 'n-1' } },
      }),
      'POST',
    );
    await unwrapOpenApi<void>(
      openapiClient.POST('/api/v1/notifications/{id}/read', {
        params: { path: { id: 'n-2' } },
      }),
      'POST',
    );

    // 1 CSRF fetch + 2 POSTs (CSRF token reused on second POST)
    expect(fetchMock).toHaveBeenCalledTimes(3);
    const firstPost = fetchMock.mock.calls[1]![0] as Request;
    const secondPost = fetchMock.mock.calls[2]![0] as Request;
    expect(firstPost.headers.get('X-CSRF-TOKEN')).toBe('csrf-tok-1');
    expect(secondPost.headers.get('X-CSRF-TOKEN')).toBe('csrf-tok-1');
  });

  it('uploads multipart FormData without forcing application/json Content-Type', async () => {
    const fetchMock = vi
      .fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({ token: 'csrf-upload', headerName: 'X-CSRF-TOKEN' }),
      )
      .mockResolvedValueOnce(
        jsonResponse({ id: 'file-1', originalFileName: 'sample.txt' }),
      );
    globalThis.fetch = fetchMock;

    const file = new File(['hello'], 'sample.txt', { type: 'text/plain' });
    const uploaded = await unwrapOpenApi<{ id: string }>(
      openapiClient.POST('/api/v1/files', {
        params: { query: { purpose: 'general' } },
        body: { file: file as unknown as string },
        bodySerializer: createFileUploadBodySerializer(file),
      }),
      'POST',
    );

    expect(uploaded.id).toBe('file-1');
    const uploadReq = fetchMock.mock.calls[1]![0] as Request;
    expect(uploadReq.headers.get('X-CSRF-TOKEN')).toBe('csrf-upload');
    expect(uploadReq.headers.get('content-type') ?? '').not.toContain('application/json');
  });

  it('parses ProblemDetails errors, dispatches callbacks, and clears CSRF cache on CSRF_VALIDATION_FAILED', async () => {
    const onBadRequest = vi.fn();
    const onUnauthorized = vi.fn();
    configureApiClient({ onBadRequest, onUnauthorized });

    const fetchMock = vi
      .fn<typeof fetch>()
      .mockResolvedValueOnce(
        jsonResponse({ token: 'stale-csrf', headerName: 'X-CSRF-TOKEN' }),
      )
      .mockResolvedValueOnce(
        jsonResponse(
          {
            title: 'CSRF Error',
            status: 400,
            code: 'CSRF_VALIDATION_FAILED',
            detail: 'Invalid CSRF token',
          },
          { status: 400, headers: { 'content-type': 'application/problem+json' } },
        ),
      )
      .mockResolvedValueOnce(
        jsonResponse({ token: 'fresh-csrf', headerName: 'X-CSRF-TOKEN' }),
      )
      .mockResolvedValueOnce(new Response(null, { status: 204 }));
    globalThis.fetch = fetchMock;

    await expect(
      unwrapOpenApi<void>(
        openapiClient.POST('/api/v1/notifications/{id}/read', {
          params: { path: { id: 'n-1' } },
        }),
        'POST',
      ),
    ).rejects.toMatchObject({
      name: 'ApiError',
      status: 400,
      code: 'CSRF_VALIDATION_FAILED',
    });

    expect(onBadRequest).toHaveBeenCalledTimes(1);

    // Next mutating call must re-fetch a fresh CSRF token because CSRF_VALIDATION_FAILED cleared cache
    await unwrapOpenApi<void>(
      openapiClient.POST('/api/v1/notifications/{id}/read', {
        params: { path: { id: 'n-1' } },
      }),
      'POST',
    );
    expect(fetchMock).toHaveBeenCalledTimes(4);
    const retryReq = fetchMock.mock.calls[3]![0] as Request;
    expect(retryReq.headers.get('X-CSRF-TOKEN')).toBe('fresh-csrf');
  });

  it('respects suppressUnauthorizedHandler on 401 responses', async () => {
    const onUnauthorized = vi.fn();
    configureApiClient({ onUnauthorized });

    const fetchMock = vi.fn<typeof fetch>().mockResolvedValueOnce(
      jsonResponse(
        { title: 'Unauthorized', status: 401, code: 'UNAUTHORIZED' },
        { status: 401, headers: { 'content-type': 'application/problem+json' } },
      ),
    );
    globalThis.fetch = fetchMock;

    await expect(
      unwrapOpenApi(
        openapiClient.GET('/api/v1/auth/me'),
        'GET',
        { suppressUnauthorizedHandler: true, suppressGlobalError: true },
      ),
    ).rejects.toBeInstanceOf(ApiError);

    expect(onUnauthorized).not.toHaveBeenCalled();
  });
});
