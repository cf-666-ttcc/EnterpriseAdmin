export type SignalSampleStatus =
  | 'NotCollected'
  | 'Ok'
  | 'NoTraffic'
  | 'Stale'
  | 'Failed'
  | 'NotConfigured';

export type AlertIncidentStatus = 'Active' | 'Acknowledged' | 'Resolved';

export type AlertSeverity = 'Critical' | 'Warning' | 'Info';

export interface ServiceLivenessDto {
  serviceName: string;
  version: string;
  edition: string;
  environment: string;
  processId: number;
  startedAtUtc: string;
  uptimeSeconds: number;
  liveStatus: string;
  dataSource: string;
  inAppLimitationNote: string;
}

export interface DependencyProbeDto {
  status: SignalSampleStatus;
  ready: boolean | null;
  durationMs: number | null;
  dataSource: string;
  lastSuccessAtUtc: string | null;
  lastAttemptAtUtc: string | null;
  isStale: boolean;
  errorSummary: string | null;
  pendingOutageStartedAtUtc: string | null;
}

export interface FileStorageAggregateStatsDto {
  activeBytes: number;
  activeCount: number;
  linkedCount: number;
  deletedCount: number;
  expiredCount: number;
  missingCount: number;
  pendingCleanupCount: number;
}

export interface FileStorageSignalDto {
  status: SignalSampleStatus;
  enabled: boolean;
  ready: boolean | null;
  provider: string;
  minFreeSpaceMb: number;
  availableFreeSpaceBytes: number | null;
  probeDurationMs: number | null;
  aggregateStatsAvailable: boolean;
  aggregateStats: FileStorageAggregateStatsDto | null;
  aggregateStatsNote: string | null;
  dataSource: string;
  lastSuccessAtUtc: string | null;
  lastAttemptAtUtc: string | null;
  isStale: boolean;
  errorSummary: string | null;
}

export interface RoutePerformanceDto {
  method: string;
  routeTemplate: string;
  totalRequests: number;
  serverErrorCount: number;
  clientErrorCount: number;
  p95LatencyMs: number | null;
}

export interface ApiPerformanceSignalDto {
  status: SignalSampleStatus;
  windowSeconds: number;
  lowTrafficMinSamples: number;
  isLowTraffic: boolean;
  availabilityStatusRange: string;
  diagnosticStatusRange: string;
  totalRequests: number | null;
  serverErrorCount: number | null;
  serverErrorRatePercent: number | null;
  p95LatencyMs: number | null;
  clientErrorCount: number | null;
  authDeniedCount: number | null;
  validationAndOther4xxCount: number | null;
  lastRequestRecordedAtUtc: string | null;
  topRoutes: RoutePerformanceDto[];
  dataSource: string;
  lastSuccessAtUtc: string | null;
  lastAttemptAtUtc: string | null;
  isStale: boolean;
  errorSummary: string | null;
}

export interface JobTypeSummaryDto {
  jobType: string;
  pendingCount: number;
  runningCount: number;
  succeededLast24hCount: number;
  failedLast24hCount: number;
}

export interface BackgroundProcessingSignalDto {
  status: SignalSampleStatus;
  hangfireServerEnabled: boolean;
  workerState: string;
  activeServerCount: number | null;
  totalWorkers: number | null;
  latestServerHeartbeatUtc: string | null;
  pendingTotalCount: number | null;
  executableNowCount: number | null;
  waitingRetryBackoffCount: number | null;
  processingCount: number | null;
  failedJobCount: number | null;
  leaseExpiredAvailable: boolean;
  leaseExpiredCount: number | null;
  leaseExpiredNote: string;
  appJobStatsAvailable: boolean;
  appJobsPendingCount: number | null;
  appJobsRunningCount: number | null;
  appJobsSucceededLast24hCount: number | null;
  appJobsFailedLast24hCount: number | null;
  oldestPendingAppJobAgeSeconds: number | null;
  recurringTaskCount: number | null;
  enabledRecurringTaskCount: number | null;
  appJobsByType: JobTypeSummaryDto[];
  appJobStatsNote: string | null;
  dataSource: string;
  lastSuccessAtUtc: string | null;
  lastAttemptAtUtc: string | null;
  isStale: boolean;
  errorSummary: string | null;
}

export interface ExternalSourcesSummaryDto {
  historyQueryConfigured: boolean;
  historyQueryStatus: SignalSampleStatus;
  historyQueryNote: string;
  otlpExportConfigured: boolean;
  hostMetricsStatus: SignalSampleStatus;
  hostMetricsNote: string;
  dbResourceMetricsStatus: SignalSampleStatus;
  dbResourceMetricsNote: string;
}

export interface AlertSummaryDto {
  dataAvailable: boolean;
  activeCount: number | null;
  acknowledgedCount: number | null;
  enabledRuleCount: number | null;
  totalRuleCount: number | null;
  errorSummary: string | null;
}

export interface OperationalOverviewDto {
  generatedAtUtc: string;
  sampleStaleThresholdSeconds: number;
  httpWindowSeconds: number;
  lowTrafficMinSamples: number;
  service: ServiceLivenessDto;
  database: DependencyProbeDto;
  fileStorage: FileStorageSignalDto;
  apiPerformance: ApiPerformanceSignalDto;
  backgroundProcessing: BackgroundProcessingSignalDto;
  externalSources: ExternalSourcesSummaryDto;
  alertSummary: AlertSummaryDto;
}

export interface AuditCorrelationRefDto {
  resourceType: string;
  resourceId: string;
  traceId: string | null;
  auditDetailLinkEnabled: boolean;
  integrationHint: string;
  auditRefType?: string | null;
  auditRefId?: string | null;
  auditEventId?: string | null;
}

export interface AlertIncidentDto {
  id: string;
  ruleId: string;
  ruleKey: string;
  ruleName: string;
  scope: string;
  metricKey: string;
  unit: string;
  severity: AlertSeverity | string;
  status: AlertIncidentStatus;
  dataSource: string;
  triggeredAtUtc: string;
  triggerReason: string;
  triggerValue: number | null;
  thresholdSnapshot: number;
  comparisonOperatorSnapshot: string;
  lastSampleAtUtc: string;
  lastObservedAtUtc: string;
  lastObservedValue: number | null;
  sampleCount: number | null;
  acknowledgedByName: string | null;
  acknowledgedAtUtc: string | null;
  resolvedAtUtc: string | null;
  ruleCurrentlyEnabled: boolean;
  rowVersion: string;
}

export interface AlertIncidentDetailDto {
  id: string;
  ruleId: string;
  ruleKey: string;
  ruleName: string;
  scope: string;
  metricKey: string;
  unit: string;
  severity: AlertSeverity | string;
  status: AlertIncidentStatus;
  dataSource: string;
  triggeredAtUtc: string;
  triggerReason: string;
  triggerValue: number | null;
  thresholdSnapshot: number;
  comparisonOperatorSnapshot: string;
  lastSampleAtUtc: string;
  lastObservedAtUtc: string;
  lastObservedValue: number | null;
  sampleCount: number | null;
  acknowledgedById: string | null;
  acknowledgedByName: string | null;
  acknowledgedAtUtc: string | null;
  acknowledgeNote: string | null;
  resolvedAtUtc: string | null;
  resolvedReason: string | null;
  ruleCurrentlyEnabled: boolean;
  evaluationPausedReason: string | null;
  relatedJobType: string | null;
  auditCorrelation: AuditCorrelationRefDto;
  rowVersion: string;
}

export interface AlertRuleDto {
  id: string;
  ruleKey: string;
  name: string;
  description: string | null;
  scope: string;
  metricKey: string;
  comparisonOperator: string;
  unit: string;
  threshold: number;
  consecutiveBreachesRequired: number;
  observationWindowSeconds: number;
  minSampleCount: number;
  severity: AlertSeverity | string;
  isEnabled: boolean;
  isThresholdConfirmed: boolean;
  statusRangeNote: string | null;
  consecutiveBreachCount: number;
  lastEvaluatedAtUtc: string | null;
  lastEvaluatedSampleAtUtc: string | null;
  updatedAtUtc: string;
  rowVersion: string;
}

export interface AlertsListQuery {
  page?: number;
  pageSize?: number;
  status?: AlertIncidentStatus;
  severity?: AlertSeverity;
  ruleKey?: string;
  scope?: string;
  keyword?: string;
}

export interface AcknowledgeAlertInput {
  note?: string | null;
  rowVersion: string;
}

export interface UpdateAlertRuleInput {
  threshold?: number;
  consecutiveBreachesRequired?: number;
  observationWindowSeconds?: number;
  minSampleCount?: number;
  severity?: AlertSeverity;
  isEnabled?: boolean;
  isThresholdConfirmed?: boolean;
  rowVersion: string;
}
