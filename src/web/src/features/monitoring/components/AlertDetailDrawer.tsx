import React, { useState } from 'react';
import {
  Alert,
  App as AntdApp,
  Button,
  Card,
  Descriptions,
  Divider,
  Drawer,
  Input,
  Result,
  Select,
  Skeleton,
  Space,
  Spin,
  Tag,
  Typography,
} from 'antd';
import {
  CheckOutlined,
  LinkOutlined,
  ReloadOutlined,
  RobotOutlined,
  ThunderboltOutlined,
} from '@ant-design/icons';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useNavigate } from 'react-router-dom';
import { ApiError } from '@/api/client';
import { agentsApi } from '@/features/agents/api';
import { agentsKeys } from '@/features/agents/api/queryKeys';
import type { AgentAlertDiagnosisDto } from '@/features/agents/types';
import { useAuthAccess } from '@/app/providers/AuthContext';
import { useDisplayFormat } from '@/app/providers/UserPreferencesContext';
import { useAgentCopilot, useRegisterAgentContext } from '@/shared/agent/context';
import { useI18n } from '@/shared/i18n';
import { monitoringApi } from '../api';
import { monitoringKeys } from '../api/queryKeys';
import { AlertSeverityTag, AlertStatusTag } from './SignalStatusTag';
import { formatOperatorExpr } from '../utils/formatters';

interface AlertDetailDrawerProps {
  incidentId: string | null;
  open: boolean;
  onClose: () => void;
}

export const AlertDetailDrawer: React.FC<AlertDetailDrawerProps> = ({
  incidentId,
  open,
  onClose,
}) => {
  const { message } = AntdApp.useApp();
  const { t } = useI18n();
  const navigate = useNavigate();
  const { hasPermission } = useAuthAccess();
  const copilot = useAgentCopilot();
  const { formatDateTime } = useDisplayFormat();
  const qc = useQueryClient();
  const [ackNote, setAckNote] = useState('');
  const [conflictError, setConflictError] = useState<string | null>(null);
  const [selectedDiagnosisId, setSelectedDiagnosisId] = useState<string | null>(null);

  const canHandle = hasPermission('alerts.handle');
  const canReadAudit = hasPermission('logging.read');
  const canUseAgent = hasPermission('agents.chat');

  const detailQuery = useQuery({
    queryKey: monitoringKeys.alertDetail(incidentId ?? ''),
    queryFn: ({ signal }) => monitoringApi.getAlertDetail(incidentId!, signal),
    enabled: open && Boolean(incidentId),
  });

  const diagnosesQuery = useQuery({
    queryKey: agentsKeys.alertDiagnoses(incidentId ?? ''),
    queryFn: ({ signal }) => agentsApi.getAlertDiagnoses(incidentId!, signal),
    enabled: open && Boolean(incidentId),
    retry: false,
    refetchInterval: (query) => {
      const latest = query.state.data?.[0];
      return latest && (latest.status === 'Pending' || latest.status === 'Running') ? 3000 : false;
    },
  });

  const triggerDiagnosisMutation = useMutation({
    mutationFn: () => {
      if (!incidentId) {
        throw new Error('Alert ID not set');
      }
      return agentsApi.triggerAlertDiagnosis(incidentId);
    },
    onSuccess: async (res) => {
      message.success(
        res.deduplicated
          ? t('monitoring.aiDiagnosisDeduplicated')
          : t('monitoring.aiDiagnosisTriggered'),
      );
      await qc.invalidateQueries({ queryKey: agentsKeys.alertDiagnoses(incidentId ?? '') });
    },
    onError: (err) => {
      message.error(err instanceof ApiError ? err.localizedMessage : t('monitoring.aiDiagnosisTriggerError'));
    },
  });

  const ackMutation = useMutation({
    mutationFn: () => {
      const current = detailQuery.data;
      if (!current) {
        throw new Error('Alert detail not loaded');
      }
      return monitoringApi.acknowledgeAlert(current.id, {
        note: ackNote.trim() || null,
        rowVersion: current.rowVersion,
      });
    },
    onSuccess: async () => {
      setConflictError(null);
      setAckNote('');
      message.success(t('monitoring.detailAckSuccess'));
      await qc.invalidateQueries({ queryKey: monitoringKeys.alertsAll });
      await qc.invalidateQueries({ queryKey: monitoringKeys.overview });
    },
    onError: (err) => {
      if (err instanceof ApiError && err.category === 'conflict') {
        setConflictError(err.localizedMessage || t('monitoring.conflictRefreshTip'));
        return;
      }
      message.error(err instanceof ApiError ? err.localizedMessage : t('monitoring.alertsLoadError'));
    },
  });

  const handleClose = () => {
    setAckNote('');
    setConflictError(null);
    setSelectedDiagnosisId(null);
    onClose();
  };

  const detail = detailQuery.data;

  useRegisterAgentContext(
    open && detail
      ? {
          moduleKey: 'monitoring',
          routePath: '/operations/alerts',
          entityType: 'AlertIncident',
          entityId: detail.id,
          title: detail.ruleName,
        }
      : null,
  );

  const err = detailQuery.error;
  const isForbidden = err instanceof ApiError && err.category === 'forbidden';
  const diagnoses = diagnosesQuery.data ?? [];
  const latestDiagnosis: AgentAlertDiagnosisDto | undefined = diagnoses[0];
  const activeDiagnosis: AgentAlertDiagnosisDto | undefined =
    (selectedDiagnosisId ? diagnoses.find((d) => d.id === selectedDiagnosisId) : undefined)
    ?? latestDiagnosis;
  const isAgentModuleUnavailable =
    diagnosesQuery.isError &&
    diagnosesQuery.error instanceof ApiError &&
    (diagnosesQuery.error.code === 'MODULE_DISABLED' ||
      diagnosesQuery.error.category === 'forbidden' ||
      diagnosesQuery.error.status === 404);

  const confidenceColor = (confidence: string | null) => {
    switch (confidence) {
      case 'High':
        return 'success';
      case 'Medium':
        return 'processing';
      default:
        return 'default';
    }
  };

  const diagnosisStatusColor = (status: string) => {
    switch (status) {
      case 'Succeeded':
        return 'success';
      case 'Running':
      case 'Pending':
        return 'processing';
      case 'Failed':
        return 'error';
      default:
        return 'default';
    }
  };

  return (
    <Drawer
      title={t('monitoring.detailTitle')}
      open={open}
      onClose={handleClose}
      size={640}
      destroyOnHidden
      extra={
        incidentId ? (
          <Button
            size="small"
            icon={<ReloadOutlined />}
            loading={detailQuery.isFetching}
            onClick={() => {
              setConflictError(null);
              void detailQuery.refetch();
              if (!isAgentModuleUnavailable) {
                void diagnosesQuery.refetch();
              }
            }}
          >
            {t('monitoring.actionRefreshView')}
          </Button>
        ) : null
      }
    >
      {detailQuery.isPending ? (
        <Skeleton active paragraph={{ rows: 8 }} />
      ) : isForbidden ? (
        <Result
          status="403"
          title={t('monitoring.forbiddenTitle')}
          subTitle={err.localizedMessage}
        />
      ) : detailQuery.isError ? (
        <Alert
          type="error"
          showIcon
          title={t('monitoring.alertsLoadError')}
          description={err instanceof ApiError ? err.localizedMessage : undefined}
          action={
            <Button size="small" onClick={() => void detailQuery.refetch()}>
              {t('monitoring.actionRetry')}
            </Button>
          }
        />
      ) : detail ? (
        <Space orientation="vertical" size="middle" style={{ width: '100%' }}>
          <Space wrap>
            <AlertStatusTag status={detail.status} />
            <AlertSeverityTag severity={detail.severity} />
            <Typography.Text strong>{detail.ruleName}</Typography.Text>
            <Typography.Text code>{detail.ruleKey}</Typography.Text>
          </Space>

          {detail.evaluationPausedReason && (
            <Alert
              type="warning"
              showIcon
              title={t('monitoring.ruleDisabledOpenBadge')}
              description={detail.evaluationPausedReason}
            />
          )}

          {conflictError && (
            <Alert
              type="warning"
              showIcon
              title={conflictError}
              action={
                <Button
                  size="small"
                  onClick={() => {
                    setConflictError(null);
                    void detailQuery.refetch();
                  }}
                >
                  {t('monitoring.actionRefreshView')}
                </Button>
              }
            />
          )}

          <Descriptions column={1} bordered size="small">
            <Descriptions.Item label={t('monitoring.colRuleAndScope')}>
              <Space wrap>
                <Tag>{detail.scope}</Tag>
                <Typography.Text type="secondary">{detail.metricKey}</Typography.Text>
              </Space>
            </Descriptions.Item>
            <Descriptions.Item label={t('monitoring.dataSource')}>
              <Typography.Text code>{detail.dataSource}</Typography.Text>
            </Descriptions.Item>
            <Descriptions.Item label={t('monitoring.colObservedVsThreshold')}>
              <Space wrap>
                <Typography.Text strong>
                  {detail.lastObservedValue !== null ? `${detail.lastObservedValue} ${detail.unit}` : '—'}
                </Typography.Text>
                <Typography.Text type="secondary">
                  ({formatOperatorExpr(detail.comparisonOperatorSnapshot, detail.thresholdSnapshot, detail.unit)})
                </Typography.Text>
              </Space>
            </Descriptions.Item>
            <Descriptions.Item label={t('monitoring.colTriggeredAt')}>
              {formatDateTime(detail.triggeredAtUtc)}
            </Descriptions.Item>
            <Descriptions.Item label={t('monitoring.detailSampleTime')}>
              {formatDateTime(detail.lastSampleAtUtc)}
            </Descriptions.Item>
            <Descriptions.Item label={t('monitoring.detailLastObservedAt')}>
              {formatDateTime(detail.lastObservedAtUtc)}
            </Descriptions.Item>
            {detail.sampleCount !== null && (
              <Descriptions.Item label={t('monitoring.detailSampleCount')}>
                {detail.sampleCount}
              </Descriptions.Item>
            )}
            <Descriptions.Item label={t('monitoring.detailTriggerReason')}>
              {detail.triggerReason}
            </Descriptions.Item>
            <Descriptions.Item label={t('monitoring.detailAckBy')}>
              {detail.acknowledgedByName ?? '—'}
            </Descriptions.Item>
            <Descriptions.Item label={t('monitoring.detailAckAt')}>
              {detail.acknowledgedAtUtc ? formatDateTime(detail.acknowledgedAtUtc) : '—'}
            </Descriptions.Item>
            {detail.acknowledgeNote && (
              <Descriptions.Item label={t('monitoring.detailAckNote')}>
                {detail.acknowledgeNote}
              </Descriptions.Item>
            )}
            <Descriptions.Item label={t('monitoring.colResolvedAt')}>
              {detail.resolvedAtUtc ? formatDateTime(detail.resolvedAtUtc) : '—'}
            </Descriptions.Item>
            {detail.resolvedReason && (
              <Descriptions.Item label={t('monitoring.detailResolvedReason')}>
                {detail.resolvedReason}
              </Descriptions.Item>
            )}
          </Descriptions>

          {canHandle && detail.status !== 'Resolved' && (
            <>
              <Divider style={{ margin: '8px 0' }} />
              <Space orientation="vertical" size="small" style={{ width: '100%' }}>
                <Typography.Text strong>{t('monitoring.detailAckSection')}</Typography.Text>
                <Input.TextArea
                  rows={3}
                  maxLength={500}
                  showCount
                  value={ackNote}
                  onChange={(e) => setAckNote(e.target.value)}
                  placeholder={t('monitoring.detailAckNotePlaceholder')}
                />
                <Button
                  type="primary"
                  icon={<CheckOutlined />}
                  loading={ackMutation.isPending}
                  onClick={() => ackMutation.mutate()}
                >
                  {t('monitoring.detailAckSubmit')}
                </Button>
              </Space>
            </>
          )}

          {!isAgentModuleUnavailable && (
            <>
              <Divider style={{ margin: '8px 0' }} />
              <Space orientation="vertical" size="small" style={{ width: '100%' }}>
                <Space style={{ width: '100%', justifyContent: 'space-between' }} wrap>
                  <Space size={6}>
                    <RobotOutlined />
                    <Typography.Text strong>{t('monitoring.aiDiagnosisSection')}</Typography.Text>
                  </Space>
                  {canUseAgent && (
                    <Button
                      size="small"
                      type="primary"
                      ghost
                      icon={<ThunderboltOutlined />}
                      data-testid="alert-trigger-ai-diagnosis-btn"
                      loading={triggerDiagnosisMutation.isPending}
                      disabled={
                        latestDiagnosis?.status === 'Pending' ||
                        latestDiagnosis?.status === 'Running'
                      }
                      onClick={() => triggerDiagnosisMutation.mutate()}
                    >
                      {latestDiagnosis
                        ? t('monitoring.aiDiagnosisActionRerun')
                        : t('monitoring.aiDiagnosisActionTrigger')}
                    </Button>
                  )}
                </Space>

                {diagnosesQuery.isLoading ? (
                  <Skeleton active paragraph={{ rows: 3 }} />
                ) : !activeDiagnosis ? (
                  <Alert
                    type="info"
                    showIcon
                    title={t('monitoring.aiDiagnosisEmpty')}
                  />
                ) : (
                  <Card size="small" data-testid="alert-ai-diagnosis-card">
                    <Space orientation="vertical" size="small" style={{ width: '100%' }}>
                      {diagnoses.length > 1 && (
                        <div style={{ display: 'flex', alignItems: 'center', justifyContent: 'space-between', gap: 8, flexWrap: 'wrap' }}>
                          <Typography.Text type="secondary" style={{ fontSize: 12 }}>
                            {t('monitoring.aiDiagnosisHistorySelectLabel', { count: diagnoses.length })}
                          </Typography.Text>
                          <Select
                            size="small"
                            style={{ minWidth: 260 }}
                            aria-label={t('monitoring.aiDiagnosisHistorySelectLabel', { count: diagnoses.length })}
                            data-testid="alert-ai-diagnosis-history-select"
                            value={activeDiagnosis.id}
                            onChange={(val) => setSelectedDiagnosisId(val)}
                            options={diagnoses.map((item, idx) => ({
                              value: item.id,
                              label: `${formatDateTime(item.completedAtUtc ?? item.createdAtUtc)} · ${t(`monitoring.aiDiagnosisStatus.${item.status}`)}${idx === 0 ? ` (${t('monitoring.aiDiagnosisLatestTag')})` : ''}`,
                            }))}
                          />
                        </div>
                      )}
                      <Space wrap size={6}>
                        <Tag color={diagnosisStatusColor(activeDiagnosis.status)}>
                          {t(`monitoring.aiDiagnosisStatus.${activeDiagnosis.status}`)}
                        </Tag>
                        {activeDiagnosis.id === latestDiagnosis?.id && diagnoses.length > 1 && (
                          <Tag color="geekblue">{t('monitoring.aiDiagnosisLatestTag')}</Tag>
                        )}
                        {activeDiagnosis.confidence && (
                          <Tag color={confidenceColor(activeDiagnosis.confidence)}>
                            {t('monitoring.aiDiagnosisConfidence', {
                              level: activeDiagnosis.confidence,
                            })}
                          </Tag>
                        )}
                        <Tag>{activeDiagnosis.triggerSource}</Tag>
                        {activeDiagnosis.providerNameSnapshot && activeDiagnosis.modelSnapshot && (
                          <Typography.Text type="secondary" style={{ fontSize: 12 }}>
                            {activeDiagnosis.providerNameSnapshot} · {activeDiagnosis.modelSnapshot}
                          </Typography.Text>
                        )}
                      </Space>

                      {(activeDiagnosis.status === 'Pending' ||
                        activeDiagnosis.status === 'Running') && (
                        <Space>
                          <Spin size="small" />
                          <Typography.Text type="secondary">
                            {t('monitoring.aiDiagnosisRunningHint')}
                          </Typography.Text>
                        </Space>
                      )}

                      {activeDiagnosis.status === 'Failed' && (
                        <Alert
                          type="error"
                          showIcon
                          title={activeDiagnosis.errorMessage ?? t('monitoring.aiDiagnosisFailedHint')}
                        />
                      )}

                      {activeDiagnosis.status === 'Succeeded' && (
                        <>
                          {activeDiagnosis.summary && (
                            <div>
                              <Typography.Text strong>{t('monitoring.aiDiagnosisSummaryLabel')}</Typography.Text>
                              <Typography.Paragraph style={{ margin: '4px 0 0' }}>
                                {activeDiagnosis.summary}
                              </Typography.Paragraph>
                            </div>
                          )}
                          {activeDiagnosis.probableRootCause && (
                            <div>
                              <Typography.Text strong>{t('monitoring.aiDiagnosisRootCauseLabel')}</Typography.Text>
                              <Typography.Paragraph style={{ margin: '4px 0 0' }}>
                                {activeDiagnosis.probableRootCause}
                              </Typography.Paragraph>
                            </div>
                          )}
                          {activeDiagnosis.impactAssessment && (
                            <div>
                              <Typography.Text strong>{t('monitoring.aiDiagnosisImpactLabel')}</Typography.Text>
                              <Typography.Paragraph style={{ margin: '4px 0 0' }}>
                                {activeDiagnosis.impactAssessment}
                              </Typography.Paragraph>
                            </div>
                          )}
                          {activeDiagnosis.evidenceItems.length > 0 && (
                            <div>
                              <Typography.Text strong>{t('monitoring.aiDiagnosisEvidenceLabel')}</Typography.Text>
                              <ul style={{ margin: '4px 0 0', paddingLeft: 18 }}>
                                {activeDiagnosis.evidenceItems.map((item) => (
                                  <li key={item}>{item}</li>
                                ))}
                              </ul>
                            </div>
                          )}
                          {activeDiagnosis.recommendedActions.length > 0 && (
                            <div>
                              <Typography.Text strong>{t('monitoring.aiDiagnosisActionsLabel')}</Typography.Text>
                              <ul style={{ margin: '4px 0 0', paddingLeft: 18 }}>
                                {activeDiagnosis.recommendedActions.map((item) => (
                                  <li key={item}>{item}</li>
                                ))}
                              </ul>
                            </div>
                          )}
                          {activeDiagnosis.relatedTraceIds.length > 0 && (
                            <Space wrap size={4}>
                              <Typography.Text strong>{t('monitoring.aiDiagnosisTracesLabel')}</Typography.Text>
                              {activeDiagnosis.relatedTraceIds.map((traceId) => (
                                <Typography.Text key={traceId} code copyable>
                                  {traceId}
                                </Typography.Text>
                              ))}
                            </Space>
                          )}
                        </>
                      )}

                      <Space size={8} wrap>
                        <Typography.Text type="secondary" style={{ fontSize: 12 }}>
                          {formatDateTime(activeDiagnosis.completedAtUtc ?? activeDiagnosis.createdAtUtc)}
                        </Typography.Text>
                        {activeDiagnosis.durationMs !== null && (
                          <Typography.Text type="secondary" style={{ fontSize: 12 }}>
                            {t('monitoring.aiDiagnosisDurationMeta', { ms: activeDiagnosis.durationMs })}
                          </Typography.Text>
                        )}
                        {(activeDiagnosis.inputTokens !== null || activeDiagnosis.outputTokens !== null) && (
                          <Typography.Text type="secondary" style={{ fontSize: 12 }}>
                            {t('monitoring.aiDiagnosisTokensMeta', {
                              input: activeDiagnosis.inputTokens ?? 0,
                              output: activeDiagnosis.outputTokens ?? 0,
                            })}
                          </Typography.Text>
                        )}
                      </Space>
                    </Space>
                  </Card>
                )}
              </Space>
            </>
          )}

          <Divider style={{ margin: '8px 0' }} />
          <Space orientation="vertical" size="small" style={{ width: '100%' }}>
            <Space style={{ width: '100%', justifyContent: 'space-between' }}>
              <Typography.Text strong>{t('monitoring.detailAuditSection')}</Typography.Text>
              <Space size={4}>
                {canUseAgent && (
                  <Button
                    type="link"
                    size="small"
                    icon={<RobotOutlined />}
                    data-testid="alert-diagnose-agent-link"
                    onClick={() => {
                      if (copilot) {
                        copilot.openCopilot({
                          agentSlug: 'ops-troubleshooter',
                          prompt: t('monitoring.aiCopilotDiagnosePrompt', {
                            rule: detail.ruleName,
                            id: detail.id,
                          }),
                          autoSend: false,
                          contextOverride: {
                            moduleKey: 'monitoring',
                            routePath: '/operations/alerts',
                            entityType: 'AlertIncident',
                            entityId: detail.id,
                            title: detail.ruleName,
                          },
                        });
                      } else {
                        handleClose();
                        navigate(`/agents?alertId=${encodeURIComponent(detail.id)}`);
                      }
                    }}
                  >
                    {t('monitoring.actionDiagnoseWithAgent')}
                  </Button>
                )}
                {(() => {
                  const corr = detail.auditCorrelation;
                  let targetUrl: string | null = null;
                  if (canReadAudit && corr.auditDetailLinkEnabled) {
                    const traceId = corr.traceId || (corr.auditRefType === 'TraceId' ? corr.auditRefId : null);
                    if (traceId) {
                      targetUrl = `/logging/correlation?traceId=${encodeURIComponent(traceId)}`;
                    }
                  }
                  return targetUrl ? (
                    <Button
                      type="link"
                      size="small"
                      icon={<LinkOutlined />}
                      data-testid="alert-audit-detail-link"
                      onClick={() => {
                        handleClose();
                        navigate(targetUrl);
                      }}
                    >
                      {t('monitoring.actionOpenAuditDetail')}
                    </Button>
                  ) : null;
                })()}
              </Space>
            </Space>
            <Descriptions column={1} bordered size="small">
              <Descriptions.Item label={t('monitoring.detailResourceType')}>
                <Typography.Text code>{detail.auditCorrelation.resourceType}</Typography.Text>
              </Descriptions.Item>
              <Descriptions.Item label={t('monitoring.detailResourceId')}>
                <Typography.Text code copyable>
                  {detail.auditCorrelation.resourceId}
                </Typography.Text>
              </Descriptions.Item>
              <Descriptions.Item label={t('monitoring.detailTraceId')}>
                {detail.auditCorrelation.traceId ? (
                  <Typography.Text code copyable>
                    {detail.auditCorrelation.traceId}
                  </Typography.Text>
                ) : (
                  '—'
                )}
              </Descriptions.Item>
            </Descriptions>
            <Alert
              type="info"
              showIcon
              title={
                !canReadAudit
                  ? t('monitoring.detailAuditNoPermHint')
                  : detail.auditCorrelation.auditDetailLinkEnabled
                    ? detail.auditCorrelation.integrationHint
                    : t('monitoring.detailAuditUnavailableHint')
              }
            />
          </Space>
        </Space>
      ) : null}
    </Drawer>
  );
};
