import {
  ensureCsrfToken,
  getCsrfHeaderName,
  handleApiErrorResponse,
  handleApiNetworkError,
  isMutatingMethod,
  type ApiErrorHandlingOptions,
} from '@/api/client';
import type { PagedResult } from '@/api/types';
import type {
  AcknowledgeAlertInput,
  AlertIncidentDetailDto,
  AlertIncidentDto,
  AlertRuleDto,
  AlertsListQuery,
  OperationalOverviewDto,
  UpdateAlertRuleInput,
} from '../types';

async function monitoringRequest<T>(
  url: string,
  options: {
    method?: 'GET' | 'POST' | 'PUT' | 'PATCH' | 'DELETE';
    body?: unknown;
    signal?: AbortSignal;
    errorOptions?: ApiErrorHandlingOptions;
  } = {},
): Promise<T> {
  const method = options.method ?? 'GET';
  const errorOptions = options.errorOptions ?? {};
  const headers: Record<string, string> = {
    Accept: 'application/json',
  };

  if (options.body !== undefined) {
    headers['Content-Type'] = 'application/json';
  }

  let response: Response;
  try {
    if (isMutatingMethod(method)) {
      const token = await ensureCsrfToken(false, options.signal);
      headers[getCsrfHeaderName()] = token;
    }

    response = await fetch(url, {
      method,
      credentials: 'include',
      headers,
      body: options.body !== undefined ? JSON.stringify(options.body) : undefined,
      signal: options.signal,
    });
  } catch (err) {
    handleApiNetworkError(err, errorOptions);
  }

  if (!response.ok) {
    await handleApiErrorResponse(response, method, errorOptions);
  }

  if (response.status === 204) {
    return undefined as T;
  }

  return (await response.json()) as T;
}

export const monitoringApi = {
  getOverview: (signal?: AbortSignal) =>
    monitoringRequest<OperationalOverviewDto>('/api/v1/operations/overview', {
      signal,
      errorOptions: { suppressGlobalError: true },
    }),

  triggerSample: () =>
    monitoringRequest<OperationalOverviewDto>('/api/v1/operations/monitoring/sample', {
      method: 'POST',
    }),

  listAlerts: (params: AlertsListQuery, signal?: AbortSignal) => {
    const qs = new URLSearchParams();
    if (params.page) qs.set('page', String(params.page));
    if (params.pageSize) qs.set('pageSize', String(params.pageSize));
    if (params.status) qs.set('status', params.status);
    if (params.severity) qs.set('severity', params.severity);
    if (params.ruleKey) qs.set('ruleKey', params.ruleKey);
    if (params.scope) qs.set('scope', params.scope);
    if (params.keyword) qs.set('keyword', params.keyword);
    const query = qs.toString();
    return monitoringRequest<PagedResult<AlertIncidentDto>>(
      `/api/v1/alerts${query ? `?${query}` : ''}`,
      { signal, errorOptions: { suppressGlobalError: true } },
    );
  },

  getAlertDetail: (id: string, signal?: AbortSignal) =>
    monitoringRequest<AlertIncidentDetailDto>(`/api/v1/alerts/${encodeURIComponent(id)}`, {
      signal,
      errorOptions: { suppressGlobalError: true },
    }),

  acknowledgeAlert: (id: string, input: AcknowledgeAlertInput) =>
    monitoringRequest<AlertIncidentDetailDto>(
      `/api/v1/alerts/${encodeURIComponent(id)}/acknowledge`,
      {
        method: 'POST',
        body: input,
        errorOptions: { suppressGlobalError: true },
      },
    ),

  listRules: (signal?: AbortSignal) =>
    monitoringRequest<AlertRuleDto[]>('/api/v1/alert-rules', {
      signal,
      errorOptions: { suppressGlobalError: true },
    }),

  updateRule: (id: string, input: UpdateAlertRuleInput) =>
    monitoringRequest<AlertRuleDto>(`/api/v1/alert-rules/${encodeURIComponent(id)}`, {
      method: 'PATCH',
      body: input,
      errorOptions: { suppressGlobalError: true },
    }),
};
