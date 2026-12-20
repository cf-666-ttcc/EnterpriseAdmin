import React, { useState } from 'react';
import {
  Alert,
  App as AntdApp,
  Button,
  Descriptions,
  Divider,
  Drawer,
  Input,
  Result,
  Skeleton,
  Space,
  Tag,
  Typography,
} from 'antd';
import { CheckOutlined, LinkOutlined, ReloadOutlined } from '@ant-design/icons';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useNavigate } from 'react-router-dom';
import { ApiError } from '@/api/client';
import { isAuditReferenceType } from '@/features/audit/types';
import { useAuthAccess } from '@/app/providers/AuthContext';
import { useDisplayFormat } from '@/app/providers/UserPreferencesContext';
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
  const { formatDateTime } = useDisplayFormat();
  const qc = useQueryClient();
  const [ackNote, setAckNote] = useState('');
  const [conflictError, setConflictError] = useState<string | null>(null);

  const canHandle = hasPermission('alerts.handle');
  const canReadAudit = hasPermission('audit.read');

  const detailQuery = useQuery({
    queryKey: monitoringKeys.alertDetail(incidentId ?? ''),
    queryFn: ({ signal }) => monitoringApi.getAlertDetail(incidentId!, signal),
    enabled: open && Boolean(incidentId),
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
    onClose();
  };

  const detail = detailQuery.data;
  const err = detailQuery.error;
  const isForbidden = err instanceof ApiError && err.category === 'forbidden';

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

          <Divider style={{ margin: '8px 0' }} />
          <Space orientation="vertical" size="small" style={{ width: '100%' }}>
            <Space style={{ width: '100%', justifyContent: 'space-between' }}>
              <Typography.Text strong>{t('monitoring.detailAuditSection')}</Typography.Text>
              {(() => {
                const corr = detail.auditCorrelation;
                const guidPattern = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;
                let targetUrl: string | null = null;
                if (canReadAudit && corr.auditDetailLinkEnabled) {
                  if (corr.auditEventId && guidPattern.test(corr.auditEventId)) {
                    targetUrl = `/audit?eventId=${encodeURIComponent(corr.auditEventId)}`;
                  } else if (
                    corr.auditRefType &&
                    corr.auditRefId &&
                    isAuditReferenceType(corr.auditRefType)
                  ) {
                    targetUrl = `/audit?refType=${encodeURIComponent(corr.auditRefType)}&refId=${encodeURIComponent(corr.auditRefId)}`;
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
