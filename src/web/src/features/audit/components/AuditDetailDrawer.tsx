import React, { useState } from 'react';
import {
  Alert,
  Button,
  Card,
  Descriptions,
  Divider,
  Drawer,
  Empty,
  Space,
  Spin,
  Table,
  Tag,
  Typography,
  type TableColumnsType,
} from 'antd';
import { DownloadOutlined, LinkOutlined } from '@ant-design/icons';
import { useQuery } from '@tanstack/react-query';
import { Link } from 'react-router-dom';
import { ApiError, downloadProtectedFile } from '@/api/client';
import { useDisplayFormat } from '@/app/providers/UserPreferencesContext';
import { useI18n } from '@/shared/i18n';
import { auditApi } from '../api';
import { auditKeys } from '../api/queryKeys';
import type {
  AnnouncementScheduleRunTraceDto,
  AnnouncementTraceDto,
  AuditEventDto,
  AuditReferenceType,
  JobExecutionAttemptDto,
  JobResultFileEntryDto,
  JobTraceDto,
  PositionImportTraceDto,
} from '../types';

export type AuditDetailTarget =
  | { kind: 'event'; eventId: string; seed?: AuditEventDto }
  | { kind: 'lookup'; refType: AuditReferenceType; refId: string }
  | { kind: 'invalid' };

interface AuditDetailDrawerProps {
  target: AuditDetailTarget | null;
  onClose: () => void;
  onSelectEventId: (eventId: string) => void;
}

function outcomeColor(outcome: string): string {
  if (outcome === 'Success' || outcome === 'Succeeded' || outcome === 'Published') return 'success';
  if (outcome === 'Running' || outcome === 'Pending' || outcome === 'PendingDue' || outcome === 'ScheduledPending') {
    return 'processing';
  }
  if (outcome === 'Expired' || outcome === 'Cancelled' || outcome === 'ScheduleCancelled' || outcome === 'Withdrawn') {
    return 'warning';
  }
  if (outcome === 'Failed' || outcome === 'Failure' || outcome === 'Denied' || outcome === 'PublishFailed') {
    return 'error';
  }
  return 'default';
}

export const AuditDetailDrawer: React.FC<AuditDetailDrawerProps> = ({
  target,
  onClose,
  onSelectEventId,
}) => {
  const { t } = useI18n();
  const { formatDateTime } = useDisplayFormat();
  const [downloadingKey, setDownloadingKey] = useState<string | null>(null);

  const detailQuery = useQuery({
    queryKey:
      target?.kind === 'event'
        ? auditKeys.detail(target.eventId)
        : target?.kind === 'lookup'
          ? auditKeys.lookup(target.refType, target.refId)
          : ['audit-events', 'detail', 'idle'],
    queryFn: ({ signal }) => {
      if (!target || target.kind === 'invalid') {
        throw new Error('invalid');
      }
      return target.kind === 'event'
        ? auditApi.getDetail(target.eventId, signal)
        : auditApi.lookup(target.refType, target.refId, signal);
    },
    enabled: Boolean(target && target.kind !== 'invalid'),
    retry: false,
  });

  const handleDownload = async (key: string, url: string, fallbackName: string) => {
    setDownloadingKey(key);
    try {
      await downloadProtectedFile(url, fallbackName);
    } catch {
      // ProblemDetails errors are surfaced by downloadProtectedFile
    } finally {
      setDownloadingKey(null);
    }
  };

  const renderFileEntry = (label: string, entry: JobResultFileEntryDto, keyPrefix: string) => {
    const statusMap: Record<string, { text: string; color: string }> = {
      Available: { text: t('audit.fileStatusAvailable'), color: 'success' },
      Restricted: { text: t('audit.fileStatusRestricted'), color: 'warning' },
      Expired: { text: t('audit.fileStatusExpired'), color: 'default' },
      Unavailable: { text: t('audit.fileStatusUnavailable'), color: 'default' },
      NotGenerated: { text: t('audit.fileStatusNotGenerated'), color: 'default' },
      ModuleDisabled: { text: t('audit.fileStatusModuleDisabled'), color: 'warning' },
    };
    const meta = statusMap[entry.status] ?? { text: entry.status, color: 'default' };
    const dlKey = `${keyPrefix}:${entry.fileId ?? 'none'}`;

    return (
      <Space wrap size="small">
        <Typography.Text strong>{label}</Typography.Text>
        <Tag color={meta.color}>{meta.text}</Tag>
        {entry.exists && entry.canDownload && entry.downloadUrl && (
          <Button
            type="link"
            size="small"
            icon={<DownloadOutlined />}
            loading={downloadingKey === dlKey}
            onClick={() =>
              void handleDownload(dlKey, entry.downloadUrl!, entry.fileName || 'result.csv')
            }
          >
            {entry.fileName || t('audit.fileDownload')}
          </Button>
        )}
      </Space>
    );
  };

  const attemptColumns: TableColumnsType<JobExecutionAttemptDto> = [
    {
      title: t('audit.attemptColGen'),
      key: 'gen',
      width: 110,
      render: (_, r) =>
        t('audit.attemptColGenValue', { gen: r.retryGeneration, attempt: r.attemptNumber }),
    },
    {
      title: t('audit.attemptColTrigger'),
      dataIndex: 'triggerKind',
      width: 96,
      render: (kind: string) => {
        const key =
          kind === 'ManualRetry'
            ? 'audit.attemptTriggerManualRetry'
            : kind === 'AutoRetry'
              ? 'audit.attemptTriggerAutoRetry'
              : 'audit.attemptTriggerInitial';
        return <Tag color={kind === 'ManualRetry' ? 'purple' : 'default'}>{t(key)}</Tag>;
      },
    },
    {
      title: t('audit.attemptColStatus'),
      dataIndex: 'status',
      width: 92,
      render: (status: string) => <Tag color={outcomeColor(status)}>{status}</Tag>,
    },
    {
      title: t('audit.attemptColId'),
      dataIndex: 'executionId',
      width: 120,
      ellipsis: true,
      render: (id: string) => (
        <Typography.Text code copyable={{ text: id }}>
          {id.slice(0, 8)}
        </Typography.Text>
      ),
    },
    {
      title: t('audit.attemptColTrace'),
      dataIndex: 'traceId',
      width: 150,
      ellipsis: true,
      render: (traceId: string) => (
        <Typography.Text code copyable={{ text: traceId }}>
          {traceId}
        </Typography.Text>
      ),
    },
    {
      title: t('audit.attemptColTime'),
      key: 'time',
      width: 170,
      render: (_, r) => (
        <Space orientation="vertical" size={0}>
          <span>{formatDateTime(r.startedAtUtc)}</span>
          {r.finishedAtUtc && (
            <Typography.Text type="secondary" style={{ fontSize: 12 }}>
              {formatDateTime(r.finishedAtUtc)}
            </Typography.Text>
          )}
        </Space>
      ),
    },
    {
      title: t('audit.attemptColError'),
      dataIndex: 'errorSummary',
      ellipsis: true,
      render: (val: string | null) => val || '-',
    },
  ];

  const renderJobSection = (title: string, job: JobTraceDto, keyPrefix: string) => (
    <Card size="small" title={title} style={{ marginTop: 12 }}>
      <Descriptions size="small" column={2} bordered>
        <Descriptions.Item label={t('audit.jobId')} span={2}>
          <Typography.Text code copyable={{ text: job.jobId }}>
            {job.jobId}
          </Typography.Text>
          {job.canOpenJob && (
            <Link to="/jobs" style={{ marginLeft: 12 }}>
              <LinkOutlined /> {t('audit.jobOpenCenter')}
            </Link>
          )}
        </Descriptions.Item>
        <Descriptions.Item label={t('audit.jobType')}>{job.jobType}</Descriptions.Item>
        <Descriptions.Item label={t('audit.jobStatus')}>
          <Tag color={outcomeColor(job.status)}>{job.status}</Tag>
        </Descriptions.Item>
        <Descriptions.Item label={t('audit.jobRetryGen')}>{job.retryGeneration}</Descriptions.Item>
        <Descriptions.Item label={t('audit.jobHangfireId')}>
          {job.hangfireJobId || '-'}
        </Descriptions.Item>
        <Descriptions.Item label={t('audit.jobCorrelationId')} span={2}>
          {job.correlationId ? (
            <Typography.Text code copyable={{ text: job.correlationId }}>
              {job.correlationId}
            </Typography.Text>
          ) : (
            t('audit.correlationUnrecorded')
          )}
        </Descriptions.Item>
        {job.errorSummary && (
          <Descriptions.Item label={t('audit.jobErrorSummary')} span={2}>
            <Typography.Text type="danger">{job.errorSummary}</Typography.Text>
          </Descriptions.Item>
        )}
      </Descriptions>

      <div style={{ marginTop: 10 }}>
        {renderFileEntry(t('audit.importResultFile'), job.resultFile, keyPrefix)}
      </div>

      <Divider style={{ margin: '12px 0' }} />
      <Typography.Text strong>{t('audit.jobAttemptsTitle')}</Typography.Text>
      <Table<JobExecutionAttemptDto>
        style={{ marginTop: 8 }}
        size="small"
        rowKey="executionId"
        pagination={false}
        scroll={{ x: 760 }}
        locale={{ emptyText: <Empty description={t('audit.jobAttemptsEmpty')} /> }}
        dataSource={job.attempts}
        columns={attemptColumns}
      />
    </Card>
  );

  const renderPositionImport = (trace: PositionImportTraceDto) => {
    const enqueueLabelMap: Record<string, string> = {
      Confirmed: t('audit.importEnqueueConfirmed'),
      PreviewOnly: t('audit.importEnqueuePreviewOnly'),
      Unrecorded: t('audit.importEnqueueUnrecorded'),
    };
    const businessLabelMap: Record<string, { text: string; color: string }> = {
      NotEnqueued: { text: t('audit.importBusinessNotEnqueued'), color: 'default' },
      EnqueuedPending: { text: t('audit.importBusinessEnqueuedPending'), color: 'processing' },
      Running: { text: t('audit.importBusinessRunning'), color: 'processing' },
      Succeeded: { text: t('audit.importBusinessSucceeded'), color: 'success' },
      Failed: { text: t('audit.importBusinessFailed'), color: 'error' },
      Unrecorded: { text: t('audit.importBusinessUnrecorded'), color: 'default' },
    };
    const businessMeta = businessLabelMap[trace.businessOutcome] ?? {
      text: trace.businessOutcome,
      color: 'default',
    };

    return (
      <div style={{ marginTop: 12 }}>
        <Card size="small" title={t('audit.correlationChainPositionImport')}>
          <Descriptions size="small" column={2} bordered>
            <Descriptions.Item label={t('audit.importBatchId')} span={2}>
              {trace.batchId ? (
                <Typography.Text code copyable={{ text: trace.batchId }}>
                  {trace.batchId}
                </Typography.Text>
              ) : (
                t('audit.correlationUnrecorded')
              )}
            </Descriptions.Item>
            <Descriptions.Item label={t('audit.importEnqueueOutcome')}>
              <Tag color={trace.enqueueOutcome === 'Confirmed' ? 'blue' : 'default'}>
                {enqueueLabelMap[trace.enqueueOutcome] ?? trace.enqueueOutcome}
              </Tag>
            </Descriptions.Item>
            <Descriptions.Item label={t('audit.importBusinessOutcome')}>
              <Tag color={businessMeta.color}>{businessMeta.text}</Tag>
            </Descriptions.Item>
            {trace.batchDetail && (
              <>
                <Descriptions.Item label={t('audit.importBatchFileName')}>
                  {trace.batchDetail.fileName}
                </Descriptions.Item>
                <Descriptions.Item label={t('audit.importBatchVersion')}>
                  {trace.batchDetail.templateVersion}
                </Descriptions.Item>
                <Descriptions.Item label={t('audit.importBatchSummary')} span={2}>
                  {t('audit.importBatchCounts', {
                    total: trace.batchDetail.totalRows,
                    valid: trace.batchDetail.validRows,
                    invalid: trace.batchDetail.invalidRows,
                    written: trace.batchDetail.writtenRows,
                  })}
                </Descriptions.Item>
              </>
            )}
          </Descriptions>

          {!trace.batchDetail && (
            <Alert
              style={{ marginTop: 10 }}
              type={trace.batchAccessStatus === 'Restricted' ? 'warning' : 'info'}
              showIcon
              title={
                trace.batchAccessStatus === 'Restricted'
                  ? t('audit.importBatchRestricted')
                  : trace.batchAccessStatus === 'ModuleDisabled'
                    ? t('audit.importBatchModuleDisabled')
                    : t('audit.importBatchUnavailable')
              }
            />
          )}

          <Space orientation="vertical" size={6} style={{ marginTop: 10, width: '100%' }}>
            {renderFileEntry(t('audit.importResultFile'), trace.resultFile, 'import-result')}
            {renderFileEntry(t('audit.importErrorReportFile'), trace.errorReportFile, 'import-errors')}
          </Space>
        </Card>

        {trace.importJob && renderJobSection(t('audit.importJobTitle'), trace.importJob, 'import-job')}
        {trace.errorReportJob &&
          renderJobSection(t('audit.importErrorJobTitle'), trace.errorReportJob, 'error-report-job')}
      </div>
    );
  };

  const renderAnnouncement = (trace: AnnouncementTraceDto) => {
    const lifecycleLabels: Record<string, string> = {
      Draft: t('audit.announcementStatusDraft'),
      ScheduledPending: t('audit.announcementStatusScheduledPending'),
      Published: t('audit.announcementStatusPublished'),
      Withdrawn: t('audit.announcementStatusWithdrawn'),
      PublishFailed: t('audit.announcementStatusPublishFailed'),
      Expired: t('audit.announcementStatusExpired'),
      ScheduleCancelled: t('audit.announcementStatusScheduleCancelled'),
      Unrecorded: t('audit.announcementStatusUnrecorded'),
    };

    const runStatusLabels: Record<string, string> = {
      PendingDue: t('audit.runStatusPendingDue'),
      Published: t('audit.runStatusPublished'),
      Failed: t('audit.runStatusFailed'),
      Expired: t('audit.runStatusExpired'),
      Cancelled: t('audit.runStatusCancelled'),
    };

    const runColumns: TableColumnsType<AnnouncementScheduleRunTraceDto> = [
      {
        title: t('audit.runColId'),
        dataIndex: 'scheduleRunId',
        width: 115,
        render: (id: string) => (
          <Typography.Text code copyable={{ text: id }}>
            {id.slice(0, 8)}
          </Typography.Text>
        ),
      },
      {
        title: t('audit.runColStatus'),
        dataIndex: 'status',
        width: 105,
        render: (status: string) => (
          <Tag color={outcomeColor(status)}>{runStatusLabels[status] ?? status}</Tag>
        ),
      },
      {
        title: t('audit.runColScheduledAt'),
        key: 'scheduledAt',
        width: 185,
        render: (_, r) => (
          <Space orientation="vertical" size={0}>
            <span>{formatDateTime(r.scheduledAtUtc)}</span>
            <Typography.Text type="secondary" style={{ fontSize: 12 }}>
              {r.timezone}
            </Typography.Text>
          </Space>
        ),
      },
      {
        title: t('audit.runColVersions'),
        key: 'versions',
        width: 165,
        render: (_, r) => (
          <Typography.Text code>
            {r.scheduledVersion.slice(0, 8)} {'->'}{' '}
            {r.publishedVersion ? r.publishedVersion.slice(0, 8) : '-'}
          </Typography.Text>
        ),
      },
      {
        title: t('audit.runColTraces'),
        key: 'traces',
        width: 170,
        render: (_, r) => (
          <Space orientation="vertical" size={0}>
            <Typography.Text code ellipsis style={{ maxWidth: 155 }}>
              {r.scheduleTraceId}
            </Typography.Text>
            {r.executionTraceId && (
              <Typography.Text code ellipsis style={{ maxWidth: 155 }}>
                {r.executionTraceId}
              </Typography.Text>
            )}
          </Space>
        ),
      },
      {
        title: t('audit.runColFailure'),
        key: 'failure',
        ellipsis: true,
        render: (_, r) => r.failureSummary || r.failureCode || '-',
      },
    ];

    return (
      <div style={{ marginTop: 12 }}>
        <Card size="small" title={t('audit.correlationChainAnnouncement')}>
          <Descriptions size="small" column={2} bordered>
            <Descriptions.Item label={t('audit.announcementId')} span={2}>
              {trace.announcementId ? (
                <Typography.Text code copyable={{ text: trace.announcementId }}>
                  {trace.announcementId}
                </Typography.Text>
              ) : (
                t('audit.correlationUnrecorded')
              )}
              {trace.canOpenManagement && (
                <Link to="/system/announcements" style={{ marginLeft: 12 }}>
                  <LinkOutlined /> {t('audit.announcementOpenManage')}
                </Link>
              )}
              {trace.canOpenPersonal && (
                <Link to="/notifications" style={{ marginLeft: 12 }}>
                  <LinkOutlined /> {t('audit.announcementOpenInbox')}
                </Link>
              )}
            </Descriptions.Item>
            <Descriptions.Item label={t('audit.announcementLifecycle')}>
              <Tag color={outcomeColor(trace.lifecycleStatus)}>
                {lifecycleLabels[trace.lifecycleStatus] ?? trace.lifecycleStatus}
              </Tag>
            </Descriptions.Item>
            <Descriptions.Item label={t('audit.announcementVersion')}>
              {trace.targetVersion ? (
                <Typography.Text code copyable={{ text: trace.targetVersion }}>
                  {trace.targetVersion.slice(0, 8)}
                </Typography.Text>
              ) : (
                '-'
              )}
            </Descriptions.Item>
            {trace.publishFailureSummary && (
              <Descriptions.Item label={t('audit.runColFailure')} span={2}>
                <Typography.Text type="danger">{trace.publishFailureSummary}</Typography.Text>
              </Descriptions.Item>
            )}
          </Descriptions>

          <Divider style={{ margin: '12px 0' }} />
          <Typography.Text strong>{t('audit.announcementContentTitle')}</Typography.Text>
          {trace.content ? (
            <div style={{ marginTop: 8 }}>
              <Typography.Paragraph strong style={{ marginBottom: 4 }}>
                {trace.content.title}
              </Typography.Paragraph>
              {trace.content.summary && (
                <Typography.Paragraph type="secondary" style={{ marginBottom: 6 }}>
                  {trace.content.summary}
                </Typography.Paragraph>
              )}
              <Typography.Paragraph
                style={{ whiteSpace: 'pre-wrap', marginBottom: 0, maxHeight: 160, overflowY: 'auto' }}
              >
                {trace.content.body}
              </Typography.Paragraph>
            </div>
          ) : (
            <Alert
              style={{ marginTop: 8 }}
              type={trace.contentAccessStatus === 'Restricted' ? 'warning' : 'info'}
              showIcon
              title={
                trace.contentAccessStatus === 'Restricted'
                  ? t('audit.announcementContentRestricted')
                  : trace.contentAccessStatus === 'ModuleDisabled'
                    ? t('audit.announcementContentModuleDisabled')
                    : t('audit.announcementContentUnavailable')
              }
            />
          )}

          {trace.accessibleAttachments.length > 0 && (
            <div style={{ marginTop: 10 }}>
              <Typography.Text strong>{t('audit.announcementAttachments')}</Typography.Text>
              <Space wrap style={{ marginTop: 6, display: 'flex' }}>
                {trace.accessibleAttachments.map((att) => {
                  const key = `ann-att:${att.fileId}`;
                  return (
                    <Button
                      key={att.fileId}
                      size="small"
                      icon={<DownloadOutlined />}
                      loading={downloadingKey === key}
                      onClick={() => void handleDownload(key, att.downloadUrl, att.fileName)}
                    >
                      {att.fileName}
                    </Button>
                  );
                })}
              </Space>
            </div>
          )}

          <Divider style={{ margin: '12px 0' }} />
          <Typography.Text strong>{t('audit.announcementReceiptsTitle')}</Typography.Text>
          {trace.deliverySummary ? (
            <div style={{ marginTop: 8 }}>
              <Typography.Text>
                {t('audit.announcementReceiptsCounts', {
                  total: trace.deliverySummary.totalRecipients,
                  delivered: trace.deliverySummary.deliveredCount,
                  read: trace.deliverySummary.readCount,
                  acknowledged: trace.deliverySummary.acknowledgedCount,
                })}
              </Typography.Text>
              {trace.deliverySummary.isScopedPartial && (
                <Tag style={{ marginLeft: 8 }}>{t('audit.announcementReceiptsPartial')}</Tag>
              )}
            </div>
          ) : (
            <Alert
              style={{ marginTop: 8 }}
              type={trace.receiptsAccessStatus === 'Restricted' ? 'warning' : 'info'}
              showIcon
              title={
                trace.receiptsAccessStatus === 'Restricted'
                  ? t('audit.announcementReceiptsRestricted')
                  : trace.receiptsAccessStatus === 'NotPublished'
                    ? t('audit.announcementReceiptsNotPublished')
                    : trace.receiptsAccessStatus === 'ModuleDisabled'
                      ? t('audit.announcementContentModuleDisabled')
                      : t('audit.announcementContentUnavailable')
              }
            />
          )}

          <Divider style={{ margin: '12px 0' }} />
          <Typography.Text strong>{t('audit.announcementRunsTitle')}</Typography.Text>
          <Table<AnnouncementScheduleRunTraceDto>
            style={{ marginTop: 8 }}
            size="small"
            rowKey="scheduleRunId"
            pagination={false}
            scroll={{ x: 760 }}
            locale={{ emptyText: <Empty description={t('audit.announcementRunsEmpty')} /> }}
            dataSource={trace.scheduleRuns}
            columns={runColumns}
          />
        </Card>

        {trace.deliveryJob &&
          renderJobSection(t('audit.announcementDeliveryJob'), trace.deliveryJob, 'delivery-job')}
      </div>
    );
  };

  const detail = detailQuery.data;
  const activeEvent = detail?.event ?? (target?.kind === 'event' ? target.seed : undefined);

  const errorBanner = (() => {
    if (target?.kind === 'invalid') {
      return <Alert type="warning" showIcon title={t('audit.detailInvalidRef')} />;
    }
    if (!detailQuery.isError) return null;
    const err = detailQuery.error;
    if (err instanceof ApiError && err.status === 404) {
      return <Alert type="warning" showIcon title={t('audit.detailReferenceNotFound')} />;
    }
    return (
      <Alert
        type="error"
        showIcon
        title={t('audit.detailLoadFailed')}
        description={err instanceof ApiError ? err.localizedMessage : undefined}
      />
    );
  })();

  const relatedColumns: TableColumnsType<AuditEventDto> = [
    {
      title: t('audit.colTime'),
      dataIndex: 'createdAtUtc',
      width: 165,
      render: (val: string) => formatDateTime(val),
    },
    {
      title: t('audit.colAction'),
      dataIndex: 'action',
      width: 170,
    },
    {
      title: t('audit.colOutcome'),
      dataIndex: 'outcome',
      width: 90,
      render: (val: string) => <Tag color={outcomeColor(val)}>{val}</Tag>,
    },
    {
      title: t('audit.detailTraceId'),
      dataIndex: 'traceId',
      ellipsis: true,
    },
    {
      title: t('common.actions'),
      key: 'open',
      width: 72,
      render: (_, r) =>
        r.id !== activeEvent?.id ? (
          <Button type="link" size="small" onClick={() => onSelectEventId(r.id)}>
            {t('audit.relatedOpenEvent')}
          </Button>
        ) : null,
    },
  ];

  return (
    <Drawer
      title={t('audit.detailTitle')}
      size={820}
      open={Boolean(target)}
      onClose={onClose}
    >
      {errorBanner}

      {detailQuery.isLoading && !activeEvent && (
        <div style={{ padding: 32, textAlign: 'center' }}>
          <Spin />
        </div>
      )}

      {activeEvent && (
        <>
          <Card size="small" title={t('audit.detailSectionOrigin')}>
            <Descriptions bordered column={1} size="small">
              <Descriptions.Item label={t('audit.detailId')}>
                <Typography.Text code copyable={{ text: activeEvent.id }}>
                  {activeEvent.id}
                </Typography.Text>
              </Descriptions.Item>
              <Descriptions.Item label={t('audit.colTime')}>
                {formatDateTime(activeEvent.createdAtUtc)}
              </Descriptions.Item>
              <Descriptions.Item label={t('audit.detailRawUtc')}>
                {activeEvent.createdAtUtc}
              </Descriptions.Item>
              <Descriptions.Item label={t('audit.colActor')}>
                {activeEvent.actorName || t('audit.actorSystemShort')} ({activeEvent.actorId || '-'})
              </Descriptions.Item>
              <Descriptions.Item label={t('audit.colAction')}>{activeEvent.action}</Descriptions.Item>
              <Descriptions.Item label={t('audit.detailResourceType')}>
                {activeEvent.resourceType}
              </Descriptions.Item>
              <Descriptions.Item label={t('audit.detailResourceId')}>
                {activeEvent.resourceId || '-'}
              </Descriptions.Item>
              <Descriptions.Item label={t('audit.colOutcome')}>
                <Tag color={outcomeColor(activeEvent.outcome)}>{activeEvent.outcome}</Tag>
              </Descriptions.Item>
              <Descriptions.Item label={t('audit.colClientIp')}>
                {activeEvent.clientIp || '-'}
              </Descriptions.Item>
              <Descriptions.Item label={t('audit.detailTraceId')}>
                <Typography.Text code copyable={{ text: activeEvent.traceId }}>
                  {activeEvent.traceId}
                </Typography.Text>
              </Descriptions.Item>
              <Descriptions.Item label={t('audit.detailMetadata')}>
                <pre style={{ margin: 0, whiteSpace: 'pre-wrap', wordBreak: 'break-all' }}>
                  {activeEvent.metadataJson || '{}'}
                </pre>
              </Descriptions.Item>
            </Descriptions>
          </Card>

          {detailQuery.isLoading && (
            <div style={{ padding: 16, textAlign: 'center' }}>
              <Spin size="small" />
            </div>
          )}

          {detail && (
            <>
              {detail.correlation.correlationStatus === 'Unrecorded' &&
                !detail.positionImport &&
                !detail.announcement &&
                !detail.backgroundJob && (
                  <Alert
                    style={{ marginTop: 12 }}
                    type="info"
                    showIcon
                    title={t('audit.correlationUnrecorded')}
                    description={t('audit.correlationUnrecordedHint')}
                  />
                )}

              {detail.positionImport && renderPositionImport(detail.positionImport)}
              {detail.announcement && renderAnnouncement(detail.announcement)}
              {!detail.positionImport &&
                !detail.announcement &&
                detail.backgroundJob &&
                renderJobSection(
                  t('audit.correlationChainBackgroundJob'),
                  detail.backgroundJob,
                  'bg-job',
                )}

              <Card
                size="small"
                title={t('audit.detailSectionRelatedEvents')}
                style={{ marginTop: 12 }}
              >
                <Table<AuditEventDto>
                  size="small"
                  rowKey="id"
                  pagination={false}
                  scroll={{ x: 640 }}
                  locale={{ emptyText: <Empty description={t('audit.relatedEventsEmpty')} /> }}
                  dataSource={detail.relatedEvents}
                  columns={relatedColumns}
                />
              </Card>
            </>
          )}
        </>
      )}
    </Drawer>
  );
};
