import React, { useMemo } from 'react';
import { PageContainer } from '@ant-design/pro-components/layout';
import {
  Alert,
  App as AntdApp,
  Button,
  Card,
  Col,
  Descriptions,
  Empty,
  Result,
  Row,
  Skeleton,
  Space,
  Statistic,
  Table,
  Tag,
  Typography,
  type TableColumnsType,
} from 'antd';
import {
  AlertOutlined,
  CloudSyncOutlined,
  DashboardOutlined,
  DatabaseOutlined,
  FolderOutlined,
  HddOutlined,
  PlayCircleOutlined,
  ReloadOutlined,
  ThunderboltOutlined,
} from '@ant-design/icons';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useNavigate } from 'react-router-dom';
import { ApiError } from '@/api/client';
import { useAuth } from '@/app/providers/AuthContext';
import { useDisplayFormat } from '@/app/providers/UserPreferencesContext';
import { useI18n } from '@/shared/i18n';
import { monitoringApi } from '../api';
import { monitoringKeys } from '../api/queryKeys';
import { SignalStatusTag } from '../components/SignalStatusTag';
import type { JobTypeSummaryDto, RoutePerformanceDto } from '../types';

function formatBytes(bytes: number | null | undefined): string {
  if (bytes === null || bytes === undefined) return '—';
  if (bytes === 0) return '0 B';
  const units = ['B', 'KB', 'MB', 'GB', 'TB'];
  let val = bytes;
  let idx = 0;
  while (val >= 1024 && idx < units.length - 1) {
    val /= 1024;
    idx++;
  }
  return `${val.toFixed(idx === 0 ? 0 : 2)} ${units[idx]}`;
}

function formatDuration(seconds: number | null | undefined): string {
  if (seconds === null || seconds === undefined) return '—';
  const total = Math.max(0, Math.floor(seconds));
  const days = Math.floor(total / 86400);
  const hours = Math.floor((total % 86400) / 3600);
  const mins = Math.floor((total % 3600) / 60);
  const secs = total % 60;
  if (days > 0) return `${days}d ${hours}h ${mins}m`;
  if (hours > 0) return `${hours}h ${mins}m ${secs}s`;
  if (mins > 0) return `${mins}m ${secs}s`;
  return `${secs}s`;
}

export const MonitoringOverviewPage: React.FC = () => {
  const { message } = AntdApp.useApp();
  const { t } = useI18n();
  const navigate = useNavigate();
  const qc = useQueryClient();
  const { user, hasPermission } = useAuth();
  const { formatDateTime } = useDisplayFormat();

  const canManageRecurring = hasPermission('jobs.recurring.manage');
  const isSystemAdmin = Boolean(
    user?.roles?.some((r) => r.toLowerCase() === 'systemadmin'),
  );

  const overviewQuery = useQuery({
    queryKey: monitoringKeys.overview,
    queryFn: ({ signal }) => monitoringApi.getOverview(signal),
    refetchOnWindowFocus: false,
  });

  const sampleMutation = useMutation({
    mutationFn: () => monitoringApi.triggerSample(),
    onSuccess: async (nextData) => {
      qc.setQueryData(monitoringKeys.overview, nextData);
      await qc.invalidateQueries({ queryKey: monitoringKeys.alertsAll });
      await qc.invalidateQueries({ queryKey: monitoringKeys.rules });
      message.success(t('monitoring.sampleSuccess'));
    },
    onError: (err) => {
      message.error(err instanceof ApiError ? err.localizedMessage : t('monitoring.loadError'));
    },
  });

  const routeColumns = useMemo<TableColumnsType<RoutePerformanceDto>>(() => [
    {
      title: t('monitoring.colMethod'),
      dataIndex: 'method',
      key: 'method',
      width: 90,
      render: (m: string) => <Tag>{m}</Tag>,
    },
    {
      title: t('monitoring.colRoute'),
      dataIndex: 'routeTemplate',
      key: 'routeTemplate',
      render: (val: string) => <Typography.Text code>{val}</Typography.Text>,
    },
    {
      title: t('monitoring.colRequests'),
      dataIndex: 'totalRequests',
      key: 'totalRequests',
      width: 110,
    },
    {
      title: t('monitoring.col5xx'),
      dataIndex: 'serverErrorCount',
      key: 'serverErrorCount',
      width: 100,
      render: (val: number) =>
        val > 0 ? <Tag color="error">{val}</Tag> : <Typography.Text>{val}</Typography.Text>,
    },
    {
      title: t('monitoring.col4xx'),
      dataIndex: 'clientErrorCount',
      key: 'clientErrorCount',
      width: 100,
    },
    {
      title: t('monitoring.colP95'),
      dataIndex: 'p95LatencyMs',
      key: 'p95LatencyMs',
      width: 110,
      render: (val: number | null) => (val !== null ? `${val}` : '—'),
    },
  ], [t]);

  const jobTypeColumns = useMemo<TableColumnsType<JobTypeSummaryDto>>(() => [
    {
      title: t('monitoring.colJobType'),
      dataIndex: 'jobType',
      key: 'jobType',
      render: (val: string) => <Typography.Text code>{val}</Typography.Text>,
    },
    { title: t('monitoring.colPending'), dataIndex: 'pendingCount', key: 'pendingCount', width: 100 },
    { title: t('monitoring.colRunning'), dataIndex: 'runningCount', key: 'runningCount', width: 100 },
    {
      title: t('monitoring.colSucceeded24h'),
      dataIndex: 'succeededLast24hCount',
      key: 'succeededLast24hCount',
      width: 120,
    },
    {
      title: t('monitoring.colFailed24h'),
      dataIndex: 'failedLast24hCount',
      key: 'failedLast24hCount',
      width: 120,
      render: (val: number) =>
        val > 0 ? <Tag color="error">{val}</Tag> : <Typography.Text>{val}</Typography.Text>,
    },
  ], [t]);

  const err = overviewQuery.error;
  if (err instanceof ApiError && err.category === 'forbidden') {
    return (
      <PageContainer title={t('monitoring.overviewTitle')}>
        <Result
          status="403"
          title={t('monitoring.forbiddenTitle')}
          subTitle={t('monitoring.forbiddenDesc')}
        />
      </PageContainer>
    );
  }

  const data = overviewQuery.data;

  const renderSampleFooter = (
    dataSource: string,
    lastSuccessAtUtc: string | null,
    lastAttemptAtUtc: string | null,
    isStale: boolean,
    errorSummary: string | null,
  ) => (
    <Space orientation="vertical" size={4} style={{ width: '100%', marginTop: 12 }}>
      <Typography.Text type="secondary" style={{ fontSize: 12 }}>
        {t('monitoring.dataSource')}：<Typography.Text code style={{ fontSize: 12 }}>{dataSource}</Typography.Text>
      </Typography.Text>
      <Typography.Text type="secondary" style={{ fontSize: 12 }}>
        {t('monitoring.lastSuccessAt')}：
        {lastSuccessAtUtc ? formatDateTime(lastSuccessAtUtc) : t('monitoring.neverCollected')}
        {lastAttemptAtUtc ? ` · ${t('monitoring.lastAttemptAt')}：${formatDateTime(lastAttemptAtUtc)}` : ''}
      </Typography.Text>
      {isStale && (
        <Alert type="warning" showIcon title={t('monitoring.staleRetentionTip')} />
      )}
      {errorSummary && <Alert type="error" showIcon title={errorSummary} />}
    </Space>
  );

  return (
    <PageContainer
      title={t('monitoring.overviewTitle')}
      subTitle={t('monitoring.overviewSubtitle')}
      extra={[
        <Button
          key="sample"
          type="primary"
          icon={<PlayCircleOutlined />}
          loading={sampleMutation.isPending}
          onClick={() => sampleMutation.mutate()}
        >
          {t('monitoring.actionSampleNow')}
        </Button>,
        <Button
          key="refresh"
          icon={<ReloadOutlined />}
          loading={overviewQuery.isFetching}
          onClick={() => void overviewQuery.refetch()}
        >
          {t('monitoring.actionRefreshView')}
        </Button>,
        <Button
          key="alerts"
          icon={<AlertOutlined />}
          onClick={() => navigate('/operations/alerts')}
        >
          {t('monitoring.actionOpenAlerts')}
        </Button>,
      ]}
    >
      {overviewQuery.isPending ? (
        <Card>
          <Skeleton active paragraph={{ rows: 10 }} />
        </Card>
      ) : overviewQuery.isError ? (
        <Alert
          type="error"
          showIcon
          title={t('monitoring.loadError')}
          description={err instanceof ApiError ? err.localizedMessage : undefined}
          action={
            <Button size="small" onClick={() => void overviewQuery.refetch()}>
              {t('monitoring.actionRetry')}
            </Button>
          }
        />
      ) : data ? (
        <Space orientation="vertical" size="middle" style={{ width: '100%' }}>
          <Alert
            type="info"
            showIcon
            title={data.service.inAppLimitationNote}
            description={t('monitoring.overviewGeneratedHint', {
              time: formatDateTime(data.generatedAtUtc),
            })}
          />

          {/* Alert Summary Banner */}
          <Card size="small" title={t('monitoring.alertSummaryTitle')}>
            {data.alertSummary.dataAvailable ? (
              <Row gutter={[16, 16]} align="middle">
                <Col xs={24} sm={8} md={6}>
                  <Statistic
                    title={t('monitoring.alertActiveCount')}
                    value={data.alertSummary.activeCount ?? 0}
                    styles={{
                      content: {
                        color: (data.alertSummary.activeCount ?? 0) > 0 ? '#cf1322' : undefined,
                      },
                    }}
                  />
                </Col>
                <Col xs={24} sm={8} md={6}>
                  <Statistic
                    title={t('monitoring.alertAckCount')}
                    value={data.alertSummary.acknowledgedCount ?? 0}
                    styles={{
                      content: {
                        color:
                          (data.alertSummary.acknowledgedCount ?? 0) > 0 ? '#d46b08' : undefined,
                      },
                    }}
                  />
                </Col>
                <Col xs={24} sm={8} md={6}>
                  <Statistic
                    title={t('monitoring.alertEnabledRules')}
                    value={`${data.alertSummary.enabledRuleCount ?? 0} / ${data.alertSummary.totalRuleCount ?? 0}`}
                  />
                </Col>
                <Col xs={24} md={6} style={{ textAlign: 'right' }}>
                  <Button type="link" icon={<AlertOutlined />} onClick={() => navigate('/operations/alerts')}>
                    {t('monitoring.actionOpenAlerts')}
                  </Button>
                </Col>
              </Row>
            ) : (
              <Alert
                type="warning"
                showIcon
                title={data.alertSummary.errorSummary ?? t('monitoring.alertsLoadError')}
              />
            )}
          </Card>

          {/* Section 1: Independent Liveness & Readiness Cards */}
          <Card title={t('monitoring.sectionService')}>
            <Row gutter={[16, 16]}>
              <Col xs={24} md={12} xl={6}>
                <Card
                  size="small"
                  title={
                    <Space>
                      <DashboardOutlined />
                      <span>{t('monitoring.cardProcessLive')}</span>
                    </Space>
                  }
                  extra={
                    <Tag color={data.service.liveStatus === 'Healthy' ? 'success' : 'error'}>
                      {data.service.liveStatus === 'Healthy'
                        ? t('monitoring.stateHealthy')
                        : t('monitoring.stateUnhealthy')}
                    </Tag>
                  }
                >
                  <Descriptions column={1} size="small">
                    <Descriptions.Item label={t('monitoring.serviceVersion')}>
                      {data.service.version} ({data.service.edition})
                    </Descriptions.Item>
                    <Descriptions.Item label={t('monitoring.serviceUptime')}>
                      {formatDuration(data.service.uptimeSeconds)}
                    </Descriptions.Item>
                    <Descriptions.Item label={t('monitoring.serviceStartedAt')}>
                      {formatDateTime(data.service.startedAtUtc)}
                    </Descriptions.Item>
                    <Descriptions.Item label={t('monitoring.dataSource')}>
                      <Typography.Text code style={{ fontSize: 12 }}>
                        {data.service.dataSource}
                      </Typography.Text>
                    </Descriptions.Item>
                  </Descriptions>
                </Card>
              </Col>

              <Col xs={24} md={12} xl={6}>
                <Card
                  size="small"
                  title={
                    <Space>
                      <DatabaseOutlined />
                      <span>{t('monitoring.cardDatabaseReady')}</span>
                    </Space>
                  }
                  extra={
                    <SignalStatusTag status={data.database.status} isStale={data.database.isStale} />
                  }
                >
                  <Statistic
                    value={
                      data.database.ready === true
                        ? t('monitoring.stateReady')
                        : data.database.ready === false
                          ? t('monitoring.stateNotReady')
                          : t('monitoring.stateUnknown')
                    }
                    styles={{
                      content: {
                        fontSize: 20,
                        color:
                          data.database.ready === true
                            ? '#3f8600'
                            : data.database.ready === false
                              ? '#cf1322'
                              : undefined,
                      },
                    }}
                  />
                  {data.database.durationMs !== null && (
                    <Typography.Text type="secondary" style={{ fontSize: 12 }}>
                      {t('monitoring.probeDurationWithMs', { ms: data.database.durationMs })}
                    </Typography.Text>
                  )}
                  {data.database.pendingOutageStartedAtUtc && (
                    <Alert
                      style={{ marginTop: 8 }}
                      type="error"
                      showIcon
                      title={t('monitoring.pendingDbOutage', {
                        time: formatDateTime(data.database.pendingOutageStartedAtUtc),
                      })}
                    />
                  )}
                  {renderSampleFooter(
                    data.database.dataSource,
                    data.database.lastSuccessAtUtc,
                    data.database.lastAttemptAtUtc,
                    data.database.isStale,
                    data.database.errorSummary,
                  )}
                </Card>
              </Col>

              <Col xs={24} md={12} xl={6}>
                <Card
                  size="small"
                  title={
                    <Space>
                      <FolderOutlined />
                      <span>{t('monitoring.cardFileStorageReady')}</span>
                    </Space>
                  }
                  extra={
                    <SignalStatusTag
                      status={data.fileStorage.status}
                      isStale={data.fileStorage.isStale}
                    />
                  }
                >
                  <Statistic
                    value={
                      !data.fileStorage.enabled
                        ? t('monitoring.stateDisabled')
                        : data.fileStorage.ready === true
                          ? t('monitoring.stateReady')
                          : data.fileStorage.ready === false
                            ? t('monitoring.stateNotReady')
                            : t('monitoring.stateUnknown')
                    }
                    styles={{
                      content: {
                        fontSize: 20,
                        color:
                          data.fileStorage.ready === true
                            ? '#3f8600'
                            : data.fileStorage.ready === false
                              ? '#cf1322'
                              : undefined,
                      },
                    }}
                  />
                  <Typography.Text type="secondary" style={{ fontSize: 12 }}>
                    {data.fileStorage.provider}
                    {data.fileStorage.availableFreeSpaceBytes !== null
                      ? ` · ${t('monitoring.storageFreeSpace')}：${formatBytes(data.fileStorage.availableFreeSpaceBytes)}`
                      : ''}
                  </Typography.Text>
                  {renderSampleFooter(
                    data.fileStorage.dataSource,
                    data.fileStorage.lastSuccessAtUtc,
                    data.fileStorage.lastAttemptAtUtc,
                    data.fileStorage.isStale,
                    data.fileStorage.errorSummary,
                  )}
                </Card>
              </Col>

              <Col xs={24} md={12} xl={6}>
                <Card
                  size="small"
                  title={
                    <Space>
                      <CloudSyncOutlined />
                      <span>{t('monitoring.cardWorkerState')}</span>
                    </Space>
                  }
                  extra={
                    <SignalStatusTag
                      status={data.backgroundProcessing.status}
                      isStale={data.backgroundProcessing.isStale}
                    />
                  }
                >
                  <Statistic
                    value={t(`monitoring.worker.${data.backgroundProcessing.workerState}`)}
                    styles={{
                      content: {
                        fontSize: 18,
                        color:
                          data.backgroundProcessing.workerState === 'Active'
                            ? '#3f8600'
                            : data.backgroundProcessing.workerState === 'HeartbeatStale' ||
                                data.backgroundProcessing.workerState === 'NoActiveServer' ||
                                data.backgroundProcessing.workerState === 'Unavailable'
                              ? '#cf1322'
                              : undefined,
                      },
                    }}
                  />
                  <Typography.Text type="secondary" style={{ fontSize: 12 }}>
                    {t('monitoring.jobsActiveServers')}：
                    {data.backgroundProcessing.activeServerCount !== null
                      ? `${data.backgroundProcessing.activeServerCount} / ${data.backgroundProcessing.totalWorkers ?? 0}`
                      : '—'}
                  </Typography.Text>
                  {renderSampleFooter(
                    data.backgroundProcessing.dataSource,
                    data.backgroundProcessing.lastSuccessAtUtc,
                    data.backgroundProcessing.lastAttemptAtUtc,
                    data.backgroundProcessing.isStale,
                    data.backgroundProcessing.errorSummary,
                  )}
                </Card>
              </Col>
            </Row>
          </Card>

          {/* Section 2: API Performance & Diagnostic Separation */}
          <Card
            title={
              <Space>
                <ThunderboltOutlined />
                <span>{t('monitoring.sectionApi')}</span>
              </Space>
            }
            extra={
              <Space wrap>
                {data.apiPerformance.isLowTraffic && (
                  <Tag color="gold">
                    {t('monitoring.apiLowTrafficTag', {
                      min: data.apiPerformance.lowTrafficMinSamples,
                    })}
                  </Tag>
                )}
                <SignalStatusTag
                  status={data.apiPerformance.status}
                  isStale={data.apiPerformance.isStale}
                />
              </Space>
            }
          >
            <Space orientation="vertical" size="middle" style={{ width: '100%' }}>
              <Typography.Text type="secondary">
                {t('monitoring.apiWindowMeta', {
                  avail: data.apiPerformance.availabilityStatusRange,
                  window: data.apiPerformance.windowSeconds,
                  min: data.apiPerformance.lowTrafficMinSamples,
                })}
              </Typography.Text>

              <Row gutter={[16, 16]}>
                <Col xs={24} lg={14}>
                  <Card size="small" type="inner" title={t('monitoring.apiAvailabilityCard')}>
                    <Row gutter={[16, 16]}>
                      <Col xs={12} sm={6}>
                        <Statistic
                          title={t('monitoring.apiTotalRequests')}
                          value={
                            data.apiPerformance.totalRequests !== null
                              ? data.apiPerformance.totalRequests
                              : '—'
                          }
                        />
                      </Col>
                      <Col xs={12} sm={6}>
                        <Statistic
                          title={t('monitoring.apiServerErrors')}
                          value={
                            data.apiPerformance.serverErrorCount !== null
                              ? data.apiPerformance.serverErrorCount
                              : '—'
                          }
                          styles={{
                            content: {
                              color:
                                (data.apiPerformance.serverErrorCount ?? 0) > 0
                                  ? '#cf1322'
                                  : undefined,
                            },
                          }}
                        />
                      </Col>
                      <Col xs={12} sm={6}>
                        <Statistic
                          title={t('monitoring.apiServerErrorRate')}
                          value={
                            data.apiPerformance.serverErrorRatePercent !== null
                              ? `${data.apiPerformance.serverErrorRatePercent}%`
                              : data.apiPerformance.status === 'NoTraffic'
                                ? t('monitoring.apiNoSampleValue')
                                : '—'
                          }
                        />
                      </Col>
                      <Col xs={12} sm={6}>
                        <Statistic
                          title={t('monitoring.apiP95Latency')}
                          value={
                            data.apiPerformance.p95LatencyMs !== null
                              ? `${data.apiPerformance.p95LatencyMs} ms`
                              : data.apiPerformance.status === 'NoTraffic'
                                ? t('monitoring.apiNoSampleValue')
                                : '—'
                          }
                        />
                      </Col>
                    </Row>
                  </Card>
                </Col>

                <Col xs={24} lg={10}>
                  <Card size="small" type="inner" title={t('monitoring.apiDiagnosticCard')}>
                    <Row gutter={[16, 16]}>
                      <Col xs={8}>
                        <Statistic
                          title={t('monitoring.apiClientErrors')}
                          value={
                            data.apiPerformance.clientErrorCount !== null
                              ? data.apiPerformance.clientErrorCount
                              : '—'
                          }
                        />
                      </Col>
                      <Col xs={8}>
                        <Statistic
                          title={t('monitoring.apiAuthDenied')}
                          value={
                            data.apiPerformance.authDeniedCount !== null
                              ? data.apiPerformance.authDeniedCount
                              : '—'
                          }
                        />
                      </Col>
                      <Col xs={8}>
                        <Statistic
                          title={t('monitoring.apiOther4xx')}
                          value={
                            data.apiPerformance.validationAndOther4xxCount !== null
                              ? data.apiPerformance.validationAndOther4xxCount
                              : '—'
                          }
                        />
                      </Col>
                    </Row>
                    <Typography.Text type="secondary" style={{ fontSize: 12, display: 'block', marginTop: 8 }}>
                      {data.apiPerformance.diagnosticStatusRange}
                      {data.apiPerformance.lastRequestRecordedAtUtc
                        ? ` · ${t('monitoring.apiLastRequestAt')}：${formatDateTime(data.apiPerformance.lastRequestRecordedAtUtc)}`
                        : ''}
                    </Typography.Text>
                  </Card>
                </Col>
              </Row>

              <Card size="small" type="inner" title={t('monitoring.apiRoutesTitle')}>
                {data.apiPerformance.topRoutes.length > 0 ? (
                  <Table<RoutePerformanceDto>
                    size="small"
                    pagination={false}
                    rowKey={(r) => `${r.method}:${r.routeTemplate}`}
                    columns={routeColumns}
                    dataSource={data.apiPerformance.topRoutes}
                    scroll={{ x: 640 }}
                  />
                ) : (
                  <Empty
                    image={Empty.PRESENTED_IMAGE_SIMPLE}
                    description={
                      data.apiPerformance.status === 'NotCollected'
                        ? t('monitoring.apiRoutesEmptyNotCollected')
                        : t('monitoring.apiRoutesEmptyNoTraffic')
                    }
                  />
                )}
              </Card>

              {renderSampleFooter(
                data.apiPerformance.dataSource,
                data.apiPerformance.lastSuccessAtUtc,
                data.apiPerformance.lastAttemptAtUtc,
                data.apiPerformance.isStale,
                data.apiPerformance.errorSummary,
              )}
            </Space>
          </Card>

          {/* Section 3: Background Processing & Queue (F10) */}
          <Card
            title={
              <Space>
                <CloudSyncOutlined />
                <span>{t('monitoring.sectionJobs')}</span>
              </Space>
            }
            extra={
              <Space wrap>
                <Button size="small" onClick={() => navigate('/jobs')}>
                  {t('monitoring.actionOpenJobs')}
                </Button>
                {canManageRecurring && (
                  <Button size="small" onClick={() => navigate('/jobs/recurring')}>
                    {t('monitoring.actionOpenRecurring')}
                  </Button>
                )}
                {isSystemAdmin && (
                  <Button size="small" href="/hangfire" target="_blank" rel="noreferrer">
                    {t('monitoring.actionOpenHangfire')}
                  </Button>
                )}
                <SignalStatusTag
                  status={data.backgroundProcessing.status}
                  isStale={data.backgroundProcessing.isStale}
                />
              </Space>
            }
          >
            <Space orientation="vertical" size="middle" style={{ width: '100%' }}>
              <Row gutter={[16, 16]}>
                <Col xs={12} sm={8} lg={4}>
                  <Statistic
                    title={t('monitoring.jobsPendingTotal')}
                    value={
                      data.backgroundProcessing.pendingTotalCount !== null
                        ? data.backgroundProcessing.pendingTotalCount
                        : '—'
                    }
                  />
                </Col>
                <Col xs={12} sm={8} lg={4}>
                  <Statistic
                    title={t('monitoring.jobsExecutableNow')}
                    value={
                      data.backgroundProcessing.executableNowCount !== null
                        ? data.backgroundProcessing.executableNowCount
                        : '—'
                    }
                  />
                </Col>
                <Col xs={12} sm={8} lg={4}>
                  <Statistic
                    title={t('monitoring.jobsWaitingRetry')}
                    value={
                      data.backgroundProcessing.waitingRetryBackoffCount !== null
                        ? data.backgroundProcessing.waitingRetryBackoffCount
                        : '—'
                    }
                  />
                </Col>
                <Col xs={12} sm={8} lg={4}>
                  <Statistic
                    title={t('monitoring.jobsProcessing')}
                    value={
                      data.backgroundProcessing.processingCount !== null
                        ? data.backgroundProcessing.processingCount
                        : '—'
                    }
                  />
                </Col>
                <Col xs={12} sm={8} lg={4}>
                  <Statistic
                    title={t('monitoring.jobsFailedHangfire')}
                    value={
                      data.backgroundProcessing.failedJobCount !== null
                        ? data.backgroundProcessing.failedJobCount
                        : '—'
                    }
                    styles={{
                      content: {
                        color:
                          (data.backgroundProcessing.failedJobCount ?? 0) > 0
                            ? '#cf1322'
                            : undefined,
                      },
                    }}
                  />
                </Col>
                <Col xs={12} sm={8} lg={4}>
                  <Statistic
                    title={t('monitoring.jobsLeaseExpired')}
                    value={
                      data.backgroundProcessing.leaseExpiredAvailable
                        ? (data.backgroundProcessing.leaseExpiredCount ?? 0)
                        : t('monitoring.jobsLeaseUnavailable')
                    }
                    styles={{ content: { fontSize: 16 } }}
                  />
                </Col>
              </Row>

              <Alert
                type="info"
                showIcon
                title={data.backgroundProcessing.leaseExpiredNote}
              />

              <Descriptions column={{ xs: 1, sm: 2, md: 3 }} size="small" bordered>
                <Descriptions.Item label={t('monitoring.jobsLatestHeartbeat')}>
                  {data.backgroundProcessing.latestServerHeartbeatUtc
                    ? formatDateTime(data.backgroundProcessing.latestServerHeartbeatUtc)
                    : '—'}
                </Descriptions.Item>
                <Descriptions.Item label={t('monitoring.jobsRecurringSummary')}>
                  {data.backgroundProcessing.appJobStatsAvailable
                    ? `${data.backgroundProcessing.enabledRecurringTaskCount ?? 0} / ${data.backgroundProcessing.recurringTaskCount ?? 0}`
                    : '—'}
                </Descriptions.Item>
                <Descriptions.Item label={t('monitoring.jobsOldestPending')}>
                  {data.backgroundProcessing.oldestPendingAppJobAgeSeconds !== null
                    ? formatDuration(data.backgroundProcessing.oldestPendingAppJobAgeSeconds)
                    : '—'}
                </Descriptions.Item>
              </Descriptions>

              <Card size="small" type="inner" title={t('monitoring.jobsAppTableTitle')}>
                {data.backgroundProcessing.appJobStatsNote && (
                  <Alert
                    type="warning"
                    showIcon
                    style={{ marginBottom: 12 }}
                    title={data.backgroundProcessing.appJobStatsNote}
                  />
                )}
                {data.backgroundProcessing.appJobsByType.length > 0 ? (
                  <Table<JobTypeSummaryDto>
                    size="small"
                    pagination={false}
                    rowKey="jobType"
                    columns={jobTypeColumns}
                    dataSource={data.backgroundProcessing.appJobsByType}
                    scroll={{ x: 560 }}
                  />
                ) : (
                  <Empty
                    image={Empty.PRESENTED_IMAGE_SIMPLE}
                    description={
                      data.backgroundProcessing.status === 'NotCollected'
                        ? t('monitoring.noDataYet')
                        : t('monitoring.jobsAppEmpty')
                    }
                  />
                )}
              </Card>

              {renderSampleFooter(
                data.backgroundProcessing.dataSource,
                data.backgroundProcessing.lastSuccessAtUtc,
                data.backgroundProcessing.lastAttemptAtUtc,
                data.backgroundProcessing.isStale,
                data.backgroundProcessing.errorSummary,
              )}
            </Space>
          </Card>

          {/* Section 4: File Storage Aggregate Summary */}
          <Card
            title={
              <Space>
                <HddOutlined />
                <span>{t('monitoring.sectionStorage')}</span>
              </Space>
            }
            extra={
              <SignalStatusTag
                status={data.fileStorage.status}
                isStale={data.fileStorage.isStale}
              />
            }
          >
            {data.fileStorage.aggregateStatsNote && (
              <Alert
                type="warning"
                showIcon
                style={{ marginBottom: 12 }}
                title={data.fileStorage.aggregateStatsNote}
              />
            )}
            <Row gutter={[16, 16]}>
              <Col xs={12} sm={8} lg={4}>
                <Statistic
                  title={t('monitoring.storageFreeSpace')}
                  value={formatBytes(data.fileStorage.availableFreeSpaceBytes)}
                />
              </Col>
              <Col xs={12} sm={8} lg={4}>
                <Statistic
                  title={t('monitoring.storageMinSpace')}
                  value={`${data.fileStorage.minFreeSpaceMb} MB`}
                />
              </Col>
              <Col xs={12} sm={8} lg={4}>
                <Statistic
                  title={t('monitoring.storageActiveBytes')}
                  value={
                    data.fileStorage.aggregateStats
                      ? formatBytes(data.fileStorage.aggregateStats.activeBytes)
                      : '—'
                  }
                />
              </Col>
              <Col xs={12} sm={8} lg={4}>
                <Statistic
                  title={t('monitoring.storageActiveCount')}
                  value={
                    data.fileStorage.aggregateStats
                      ? data.fileStorage.aggregateStats.activeCount
                      : '—'
                  }
                />
              </Col>
              <Col xs={12} sm={8} lg={4}>
                <Statistic
                  title={t('monitoring.storagePendingCleanup')}
                  value={
                    data.fileStorage.aggregateStats
                      ? data.fileStorage.aggregateStats.pendingCleanupCount
                      : '—'
                  }
                />
              </Col>
              <Col xs={12} sm={8} lg={4}>
                <Statistic
                  title={t('monitoring.storageMissingCount')}
                  value={
                    data.fileStorage.aggregateStats
                      ? data.fileStorage.aggregateStats.missingCount
                      : '—'
                  }
                  styles={{
                    content: {
                      color:
                        (data.fileStorage.aggregateStats?.missingCount ?? 0) > 0
                          ? '#cf1322'
                          : undefined,
                    },
                  }}
                />
              </Col>
            </Row>
            {renderSampleFooter(
              data.fileStorage.dataSource,
              data.fileStorage.lastSuccessAtUtc,
              data.fileStorage.lastAttemptAtUtc,
              data.fileStorage.isStale,
              data.fileStorage.errorSummary,
            )}
          </Card>

          {/* Section 5: Unconfigured Sources (No Fake Charts or Zeros) */}
          <Card title={t('monitoring.sectionUnconfigured')}>
            <Row gutter={[16, 16]}>
              <Col xs={24} md={8}>
                <Card
                  size="small"
                  title={t('monitoring.historySourceTitle')}
                  extra={<SignalStatusTag status={data.externalSources.historyQueryStatus} />}
                >
                  <Typography.Paragraph type="secondary" style={{ marginBottom: 0 }}>
                    {data.externalSources.historyQueryNote}
                  </Typography.Paragraph>
                </Card>
              </Col>
              <Col xs={24} md={8}>
                <Card
                  size="small"
                  title={t('monitoring.hostMetricsTitle')}
                  extra={<SignalStatusTag status={data.externalSources.hostMetricsStatus} />}
                >
                  <Typography.Paragraph type="secondary" style={{ marginBottom: 0 }}>
                    {data.externalSources.hostMetricsNote}
                  </Typography.Paragraph>
                </Card>
              </Col>
              <Col xs={24} md={8}>
                <Card
                  size="small"
                  title={t('monitoring.dbResourceTitle')}
                  extra={<SignalStatusTag status={data.externalSources.dbResourceMetricsStatus} />}
                >
                  <Typography.Paragraph type="secondary" style={{ marginBottom: 0 }}>
                    {data.externalSources.dbResourceMetricsNote}
                  </Typography.Paragraph>
                </Card>
              </Col>
            </Row>
          </Card>
        </Space>
      ) : null}
    </PageContainer>
  );
};
