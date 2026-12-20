import { PageContainer } from '@ant-design/pro-components/layout';
import { ProTable, type ProColumns } from '@ant-design/pro-components/table';
import React, { useMemo, useState } from 'react';
import {
  Button,
  Card,
  Col,
  Descriptions,
  Drawer,
  Empty,
  Row,
  Space,
  Statistic,
  Tag,
  Typography,
} from 'antd';
import {
  CheckCircleOutlined,
  CloseCircleOutlined,
  CloudSyncOutlined,
  EyeOutlined,
  NodeIndexOutlined,
  ReloadOutlined,
  ScheduleOutlined,
} from '@ant-design/icons';
import { keepPreviousData, useQuery } from '@tanstack/react-query';
import type { Dayjs } from 'dayjs';
import { auditApi } from '../api';
import { structuredLogsKeys } from '../api/queryKeys';
import { TraceTimelineDrawer } from '../components/TraceTimelineDrawer';
import type { EventLogDto } from '../types';
import { formatJsonPretty, toUtcIso } from '../utils/logFormatters';
import { useDisplayFormat } from '@/app/providers/UserPreferencesContext';
import { useI18n } from '@/shared/i18n';
import { useResizableColumns } from '@/shared/hooks/useResizableColumns';

interface EventSearchValues {
  eventType?: string;
  eventName?: string;
  direction?: string;
  status?: string;
  traceId?: string;
  timeRange?: [Dayjs | string | null, Dayjs | string | null] | null;
}

export const EventLogsPage: React.FC = () => {
  const { t } = useI18n();
  const { formatDateTime } = useDisplayFormat();
  const [page, setPage] = useState(1);
  const [pageSize, setPageSize] = useState(20);
  const [filters, setFilters] = useState<{
    eventType?: string;
    eventName?: string;
    direction?: string;
    status?: string;
    traceId?: string;
    fromUtc?: string;
    toUtc?: string;
  }>({});
  const [selected, setSelected] = useState<EventLogDto | null>(null);
  const [activeTraceId, setActiveTraceId] = useState<string | null>(null);

  const listParams = useMemo(() => ({ page, pageSize, ...filters }), [page, pageSize, filters]);

  const summaryQuery = useQuery({
    queryKey: structuredLogsKeys.eventsSummary,
    queryFn: ({ signal }) => auditApi.getEventLogSummary(signal),
  });

  const listQuery = useQuery({
    queryKey: structuredLogsKeys.eventsList(listParams),
    queryFn: ({ signal }) => auditApi.listEventLogs(listParams, signal),
    placeholderData: keepPreviousData,
  });

  const typeMeta = useMemo<Record<string, { label: string; color: string }>>(
    () => ({
      IntegrationEvent: { label: t('audit.logs.eventTypeIntegration'), color: 'blue' },
      BackgroundJob: { label: t('audit.logs.eventTypeBackgroundJob'), color: 'purple' },
      RecurringJob: { label: t('audit.logs.eventTypeRecurringJob'), color: 'cyan' },
    }),
    [t],
  );

  const dirMeta = useMemo<Record<string, string>>(
    () => ({
      Published: t('audit.logs.eventDirPublished'),
      Consumed: t('audit.logs.eventDirConsumed'),
      Executed: t('audit.logs.eventDirExecuted'),
    }),
    [t],
  );

  const statusMeta = useMemo<Record<string, { label: string; color: string }>>(
    () => ({
      Succeeded: { label: t('audit.logs.eventStatusSucceeded'), color: 'success' },
      Failed: { label: t('audit.logs.eventStatusFailed'), color: 'error' },
      Retrying: { label: t('audit.logs.eventStatusPublished'), color: 'warning' },
    }),
    [t],
  );

  const columns = useMemo<ProColumns<EventLogDto>[]>(
    () => [
      {
        title: t('audit.colTime'),
        dataIndex: 'createdAtUtc',
        key: 'createdAtUtc',
        width: 175,
        search: false,
        render: (_, r) => formatDateTime(r.createdAtUtc),
      },
      {
        title: t('audit.logs.eventColType'),
        dataIndex: 'eventType',
        key: 'eventType',
        width: 120,
        valueType: 'select',
        valueEnum: {
          IntegrationEvent: { text: t('audit.logs.eventTypeIntegration') },
          BackgroundJob: { text: t('audit.logs.eventTypeBackgroundJob') },
          RecurringJob: { text: t('audit.logs.eventTypeRecurringJob') },
        },
        fieldProps: { placeholder: t('audit.logs.eventTypePlaceholder'), allowClear: true },
        render: (_, r) => {
          const meta = typeMeta[r.eventType] ?? { label: r.eventType, color: 'default' };
          return <Tag color={meta.color}>{meta.label}</Tag>;
        },
      },
      {
        title: t('audit.logs.eventColName'),
        dataIndex: 'eventName',
        key: 'eventName',
        width: 240,
        ellipsis: true,
        fieldProps: { placeholder: t('audit.logs.eventNamePlaceholder'), allowClear: true },
        render: (_, r) => <Typography.Text code>{r.eventName}</Typography.Text>,
      },
      {
        title: t('audit.logs.eventColDirection'),
        dataIndex: 'direction',
        key: 'direction',
        width: 95,
        valueType: 'select',
        valueEnum: {
          Published: { text: t('audit.logs.eventDirPublished') },
          Consumed: { text: t('audit.logs.eventDirConsumed') },
          Executed: { text: t('audit.logs.eventDirExecuted') },
        },
        fieldProps: { placeholder: t('audit.logs.eventDirectionPlaceholder'), allowClear: true },
        render: (_, r) => <Tag>{dirMeta[r.direction] ?? r.direction}</Tag>,
      },
      {
        title: t('audit.logs.eventColStatus'),
        dataIndex: 'status',
        key: 'status',
        width: 100,
        valueType: 'select',
        valueEnum: {
          Succeeded: { text: t('audit.logs.eventStatusSucceeded') },
          Failed: { text: t('audit.logs.eventStatusFailed') },
          Retrying: { text: t('audit.logs.eventStatusPublished') },
        },
        fieldProps: { placeholder: t('audit.logs.eventStatusPlaceholder'), allowClear: true },
        render: (_, r) => {
          const meta = statusMeta[r.status] ?? { label: r.status, color: 'default' };
          return <Tag color={meta.color}>{meta.label}</Tag>;
        },
      },
      {
        title: t('audit.logs.colDurationMs'),
        dataIndex: 'durationMs',
        key: 'durationMs',
        width: 105,
        search: false,
        render: (_, r) =>
          r.durationMs !== null && r.durationMs !== undefined
            ? t('audit.logs.durationMsValue', { ms: r.durationMs })
            : '-',
      },
      {
        title: t('audit.logs.eventColHandler'),
        dataIndex: 'handlerName',
        key: 'handlerName',
        width: 180,
        ellipsis: true,
        search: false,
        render: (_, r) => r.handlerName || '-',
      },
      {
        title: t('audit.detailTraceId'),
        dataIndex: 'traceId',
        key: 'traceId',
        width: 170,
        ellipsis: true,
        fieldProps: { placeholder: t('audit.tracePlaceholder'), allowClear: true },
        render: (_, r) =>
          r.traceId ? (
            <Typography.Link onClick={() => setActiveTraceId(r.traceId)}>{r.traceId}</Typography.Link>
          ) : (
            '-'
          ),
      },
      {
        title: t('audit.colTimeRange'),
        dataIndex: 'timeRange',
        key: 'timeRange',
        hideInTable: true,
        valueType: 'dateTimeRange',
        fieldProps: { showTime: true, placeholder: [t('audit.rangeStart'), t('audit.rangeEnd')] },
      },
      {
        title: t('common.actions'),
        key: 'actions',
        width: 100,
        fixed: 'right',
        search: false,
        render: (_, r) => (
          <Button type="link" size="small" icon={<EyeOutlined />} onClick={() => setSelected(r)}>
            {t('common.detail')}
          </Button>
        ),
      },
    ],
    [dirMeta, formatDateTime, statusMeta, t, typeMeta],
  );

  const { columns: resizableColumns, components: tableComponents } = useResizableColumns(columns, {
    tableKey: 'logs.events',
  });

  const summary = summaryQuery.data;

  return (
    <PageContainer
      title={<h1>{t('audit.logs.eventTitle')}</h1>}
      content={t('audit.logs.eventSubtitle')}
      extra={
        <Button
          icon={<ReloadOutlined />}
          loading={listQuery.isFetching || summaryQuery.isFetching}
          onClick={() => {
            void listQuery.refetch();
            void summaryQuery.refetch();
          }}
        >
          {t('common.refresh')}
        </Button>
      }
    >
      <div className="page-stack">
        <Row gutter={[16, 16]}>
          <Col xs={24} sm={12} md={6}>
            <Card>
              <Statistic
                title={t('audit.logs.eventSummaryTotal24h')}
                value={summary?.total24h ?? 0}
                prefix={<CloudSyncOutlined />}
                loading={summaryQuery.isLoading}
              />
            </Card>
          </Col>
          <Col xs={24} sm={12} md={6}>
            <Card>
              <Statistic
                title={t('audit.logs.eventSummarySucceeded')}
                value={summary?.succeededCount ?? 0}
                prefix={<CheckCircleOutlined />}
                loading={summaryQuery.isLoading}
              />
            </Card>
          </Col>
          <Col xs={24} sm={12} md={6}>
            <Card>
              <Statistic
                title={t('audit.logs.eventSummaryFailed')}
                value={summary?.failedCount ?? 0}
                prefix={<CloseCircleOutlined />}
                loading={summaryQuery.isLoading}
              />
            </Card>
          </Col>
          <Col xs={24} sm={12} md={6}>
            <Card>
              <Statistic
                title={`${t('audit.logs.eventSummaryIntegration')} / ${t('audit.logs.eventSummaryJob')}`}
                value={`${summary?.integrationEventCount ?? 0} / ${summary?.jobEventCount ?? 0}`}
                prefix={<ScheduleOutlined />}
                loading={summaryQuery.isLoading}
              />
            </Card>
          </Col>
        </Row>

        <ProTable<EventLogDto, EventSearchValues>
          headerTitle={t('audit.logs.eventTableTitle')}
          dateFormatter={false}
          search={{ labelWidth: 'auto', defaultCollapsed: false }}
          options={{ reload: () => void listQuery.refetch(), density: true, setting: true }}
          onSubmit={(values) => {
            const range = Array.isArray(values.timeRange) ? values.timeRange : null;
            setFilters({
              eventType: values.eventType || undefined,
              eventName: values.eventName?.trim() || undefined,
              direction: values.direction || undefined,
              status: values.status || undefined,
              traceId: values.traceId?.trim() || undefined,
              fromUtc: toUtcIso(range?.[0]),
              toUtc: toUtcIso(range?.[1]),
            });
            setPage(1);
          }}
          onReset={() => {
            setFilters({});
            setPage(1);
          }}
          rowKey="id"
          columns={resizableColumns}
          components={tableComponents}
          dataSource={listQuery.data?.items ?? []}
          loading={listQuery.isLoading || listQuery.isFetching}
          scroll={{ x: 1200 }}
          locale={{ emptyText: <Empty description={t('audit.logs.eventEmpty')} /> }}
          pagination={{
            current: page,
            pageSize,
            total: listQuery.data?.total ?? 0,
            showSizeChanger: true,
            pageSizeOptions: ['10', '20', '50', '100'],
            showTotal: (tot) => t('audit.logs.eventTotal', { total: tot }),
            onChange: (p, ps) => {
              setPage(p);
              setPageSize(ps);
            },
          }}
        />

        <Drawer
          title={t('audit.logs.eventDetailTitle')}
          open={Boolean(selected)}
          onClose={() => setSelected(null)}
          size="large"
          destroyOnHidden
          extra={
            selected?.traceId && (
              <Button icon={<NodeIndexOutlined />} onClick={() => setActiveTraceId(selected.traceId)}>
                {t('audit.logs.traceTimelineButton')}
              </Button>
            )
          }
        >
          {selected && (
            <Space orientation="vertical" size={16} style={{ width: '100%' }}>
              <Descriptions column={2} bordered size="small">
                <Descriptions.Item label={t('audit.colTime')}>
                  {formatDateTime(selected.createdAtUtc)}
                </Descriptions.Item>
                <Descriptions.Item label={t('audit.logs.eventColStatus')}>
                  <Tag color={statusMeta[selected.status]?.color ?? 'default'}>
                    {statusMeta[selected.status]?.label ?? selected.status}
                  </Tag>
                </Descriptions.Item>
                <Descriptions.Item label={t('audit.logs.eventColType')}>
                  <Tag color={typeMeta[selected.eventType]?.color ?? 'default'}>
                    {typeMeta[selected.eventType]?.label ?? selected.eventType}
                  </Tag>
                </Descriptions.Item>
                <Descriptions.Item label={t('audit.logs.eventColDirection')}>
                  {dirMeta[selected.direction] ?? selected.direction}
                </Descriptions.Item>
                <Descriptions.Item label={t('audit.logs.eventColName')} span={2}>
                  <Typography.Text code>{selected.eventName}</Typography.Text>
                </Descriptions.Item>
                <Descriptions.Item label={t('audit.logs.eventColModule')}>
                  {selected.sourceModule || '-'}
                </Descriptions.Item>
                <Descriptions.Item label={t('audit.logs.eventColHandler')}>
                  {selected.handlerName || '-'}
                </Descriptions.Item>
                <Descriptions.Item label={t('audit.logs.colDurationMs')}>
                  {selected.durationMs !== null && selected.durationMs !== undefined
                    ? t('audit.logs.durationMsValue', { ms: selected.durationMs })
                    : '-'}
                </Descriptions.Item>
                <Descriptions.Item label={t('audit.logs.eventColRetry')}>
                  {selected.retryCount}
                </Descriptions.Item>
                {selected.correlationId && (
                  <Descriptions.Item label={t('audit.logs.eventColCorrelation')} span={2}>
                    <Typography.Text code copyable>
                      {selected.correlationId}
                    </Typography.Text>
                  </Descriptions.Item>
                )}
                <Descriptions.Item label={t('audit.detailTraceId')} span={2}>
                  <Typography.Text code copyable>
                    {selected.traceId}
                  </Typography.Text>
                </Descriptions.Item>
                {selected.errorMessage && (
                  <Descriptions.Item label={t('audit.logs.colErrorMessage')} span={2}>
                    <Typography.Text type="danger">{selected.errorMessage}</Typography.Text>
                  </Descriptions.Item>
                )}
              </Descriptions>

              {selected.payloadJson && (
                <div>
                  <Typography.Title level={5}>{t('audit.logs.eventPayloadSection')}</Typography.Title>
                  <pre
                    style={{
                      margin: 0,
                      padding: 12,
                      background: 'var(--ant-color-fill-tertiary, #f5f5f5)',
                      borderRadius: 6,
                      fontSize: 12,
                      overflowX: 'auto',
                      maxHeight: 360,
                      whiteSpace: 'pre-wrap',
                      wordBreak: 'break-word',
                    }}
                  >
                    {formatJsonPretty(selected.payloadJson)}
                  </pre>
                </div>
              )}
            </Space>
          )}
        </Drawer>

        <TraceTimelineDrawer traceId={activeTraceId} onClose={() => setActiveTraceId(null)} />
      </div>
    </PageContainer>
  );
};

export default EventLogsPage;
