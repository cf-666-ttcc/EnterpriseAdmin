import { openapiClient, unwrapOpenApi } from '@/api/openapiClient';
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

export const monitoringApi = {
  getOverview: (signal?: AbortSignal) =>
    unwrapOpenApi<OperationalOverviewDto>(
      openapiClient.GET('/api/v1/operations/overview', { signal }),
      'GET',
      { suppressGlobalError: true },
    ),

  triggerSample: () =>
    unwrapOpenApi<OperationalOverviewDto>(
      openapiClient.POST('/api/v1/operations/monitoring/sample'),
      'POST',
    ),

  listAlerts: (params: AlertsListQuery, signal?: AbortSignal) =>
    unwrapOpenApi<PagedResult<AlertIncidentDto>>(
      openapiClient.GET('/api/v1/alerts', {
        params: { query: params },
        signal,
      }),
      'GET',
      { suppressGlobalError: true },
    ),

  getAlertDetail: (id: string, signal?: AbortSignal) =>
    unwrapOpenApi<AlertIncidentDetailDto>(
      openapiClient.GET('/api/v1/alerts/{id}', {
        params: { path: { id } },
        signal,
      }),
      'GET',
      { suppressGlobalError: true },
    ),

  acknowledgeAlert: (id: string, input: AcknowledgeAlertInput) =>
    unwrapOpenApi<AlertIncidentDetailDto>(
      openapiClient.POST('/api/v1/alerts/{id}/acknowledge', {
        params: { path: { id } },
        body: { note: input.note ?? null, rowVersion: input.rowVersion },
      }),
      'POST',
      { suppressGlobalError: true },
    ),

  listRules: (signal?: AbortSignal) =>
    unwrapOpenApi<AlertRuleDto[]>(
      openapiClient.GET('/api/v1/alert-rules', { signal }),
      'GET',
      { suppressGlobalError: true },
    ),

  updateRule: (id: string, input: UpdateAlertRuleInput) =>
    unwrapOpenApi<AlertRuleDto>(
      openapiClient.PATCH('/api/v1/alert-rules/{id}', {
        params: { path: { id } },
        body: {
          threshold: input.threshold ?? null,
          consecutiveBreachesRequired: input.consecutiveBreachesRequired ?? null,
          observationWindowSeconds: input.observationWindowSeconds ?? null,
          minSampleCount: input.minSampleCount ?? null,
          severity: input.severity ?? null,
          isEnabled: input.isEnabled ?? null,
          isThresholdConfirmed: input.isThresholdConfirmed ?? null,
          rowVersion: input.rowVersion,
        },
      }),
      'PATCH',
      { suppressGlobalError: true },
    ),
};
