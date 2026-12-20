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
  ClockCircleOutlined,
  ExclamationCircleOutlined,
  EyeOutlined,
  FireOutlined,
  NodeIndexOutlined,
  ReloadOutlined,
  SendOutlined,
  WarningOutlined,
} from '@ant-design/icons';
import { keepPreviousData, useQuery } from '@tanstack/react-query';
import type { Dayjs } from 'dayjs';
import { auditApi } from '../api';
import { structuredLogsKeys } from '../api/queryKeys';
import { TraceTimelineDrawer } from '../components/TraceTimelineDrawer';
import type { RequestLogDto } from '../types';
import { formatBytes, toUtcIso } from '../utils/logFormatters';
import { useDisplayFormat } from '@/app/providers/UserPreferencesContext';
import { useI18n } from '@/shared/i18n';
import { useResizableColumns } from '@/shared/hooks/useResizableColumns';

interface RequestSearchValues {
  httpMethod?: string;
  requestPath?: string;
  statusClass?: string;
  isSlow?: string;
  actorName?: string;
  clientIp?: string;
  traceId?: string;
  timeRange?: [Dayjs | string | null, Dayjs | string | null] | null;
}

const METHOD_COLORS: Record<string, string> = {
  GET: 'blue',
  POST: 'green',
  PUT: 'orange',
  PATCH: 'cyan',
  DELETE: 'red',
};

function statusTagColor(code: number): string {
  if (code >= 500) return 'error';
  if (code >= 400) return 'warning';
  if (code >= 300) return 'processing';
  return 'success';
}

export const RequestLogsPage: React.FC = () => {
  const { t } = useI18n();
  const { formatDateTime } = useDisplayFormat();
  const [page, setPage] = useState(1);
  const [pageSize, setPageSize] = useState(20);
  const [filters, setFilters] = useState<{
    httpMethod?: string;
    requestPath?: string;
    statusClass?: string;
    isSlow?: boolean;
    actorName?: string;
    clientIp?: string;
    traceId?: string;
    fromUtc?: string;
    toUtc?: string;
  }>({});
  const [selected, setSelected] = useState<RequestLogDto | null>(null);
  const [activeTraceId, setActiveTraceId] = useState<string | null>(null);

  const listParams = useMemo(() => ({ page, pageSize, ...filters }), [page, pageSize, filters]);

  const summaryQuery = useQuery({
    queryKey: structuredLogsKeys.requestsSummary,
    queryFn: ({ signal }) => auditApi.getRequestLogSummary(signal),
  });

  const listQuery = useQuery({
    queryKey: structuredLogsKeys.requestsList(listParams),
    queryFn: ({ signal }) => auditApi.listRequestLogs(listParams, signal),
    placeholderData: keepPreviousData,
  });

  const columns = useMemo<ProColumns<RequestLogDto>[]>(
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
        title: t('audit.logs.requestColMethod'),
        dataIndex: 'httpMethod',
        key: 'httpMethod',
        width: 90,
        valueType: 'select',
        valueEnum: {
          GET: { text: 'GET' },
          POST: { text: 'POST' },
          PUT: { text: 'PUT' },
          PATCH: { text: 'PATCH' },
          DELETE: { text: 'DELETE' },
        },
        fieldProps: { placeholder: t('audit.logs.requestMethodPlaceholder'), allowClear: true },
        render: (_, r) => <Tag color={METHOD_COLORS[r.httpMethod] ?? 'default'}>{r.httpMethod}</Tag>,
      },
      {
        title: t('audit.logs.requestColPath'),
        dataIndex: 'requestPath',
        key: 'requestPath',
        width: 240,
        ellipsis: true,
        fieldProps: { placeholder: t('audit.logs.requestPathPlaceholder'), allowClear: true },
        render: (_, r) => <Typography.Text code>{r.requestPath}</Typography.Text>,
      },
      {
        title: t('audit.logs.requestColStatus'),
        dataIndex: 'statusCode',
        key: 'statusCode',
        width: 90,
        search: false,
        render: (_, r) => <Tag color={statusTagColor(r.statusCode)}>{r.statusCode}</Tag>,
      },
      {
        title: t('audit.logs.requestStatusClass'),
        dataIndex: 'statusClass',
        key: 'statusClass',
        hideInTable: true,
        valueType: 'select',
        valueEnum: {
          '2xx': { text: '2xx' },
          '3xx': { text: '3xx' },
          '4xx': { text: '4xx' },
          '5xx': { text: '5xx' },
        },
        fieldProps: { allowClear: true },
      },
      {
        title: t('audit.logs.colDurationMs'),
        dataIndex: 'durationMs',
        key: 'durationMs',
        width: 115,
        search: false,
        render: (_, r) => (
          <Space size={4}>
            <span>{t('audit.logs.durationMsValue', { ms: r.durationMs })}</span>
            {r.isSlow && <Tag color="volcano">{t('audit.logs.requestSlowTag')}</Tag>}
          </Space>
        ),
      },
      {
        title: t('audit.logs.requestSlowOnly'),
        dataIndex: 'isSlow',
        key: 'isSlow',
        hideInTable: true,
        valueType: 'select',
        valueEnum: {
          true: { text: t('audit.logs.requestSlowTag') },
          false: { text: t('audit.logs.requestNormalTag') },
        },
        fieldProps: { allowClear: true },
      },
      {
        title: t('audit.colActor'),
        dataIndex: 'actorName',
        key: 'actorName',
        width: 130,
        fieldProps: { placeholder: t('audit.actorNamePlaceholder'), allowClear: true },
        render: (_, r) => r.actorName || t('audit.actorSystem'),
      },
      {
        title: t('audit.colClientIp'),
        dataIndex: 'clientIp',
        key: 'clientIp',
        width: 130,
        fieldProps: { placeholder: t('audit.clientIpPlaceholder'), allowClear: true },
        render: (_, r) => r.clientIp || '-',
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
    [formatDateTime, t],
  );

  const { columns: resizableColumns, components: tableComponents } = useResizableColumns(columns, {
    tableKey: 'logs.requests',
  });

  const summary = summaryQuery.data;

  return (
    <PageContainer
      title={<h1>{t('audit.logs.requestTitle')}</h1>}
      content={t('audit.logs.requestSubtitle')}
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
          <Col xs={24} sm={12} lg={6}>
            <Card>
              <Statistic
                title={t('audit.logs.requestSummaryTotal24h')}
                value={summary?.total24h ?? 0}
                prefix={<SendOutlined />}
                loading={summaryQuery.isLoading}
              />
            </Card>
          </Col>
          <Col xs={24} sm={12} lg={6}>
            <Card>
              <Statistic
                title={t('audit.logs.requestSummarySlow')}
                value={summary?.slowCount ?? 0}
                prefix={<WarningOutlined />}
                loading={summaryQuery.isLoading}
              />
            </Card>
          </Col>
          <Col xs={24} sm={12} lg={6}>
            <Card>
              <Statistic
                title={t('audit.logs.requestSummaryErrors')}
                value={`${summary?.clientError4xxCount ?? 0} / ${summary?.serverError5xxCount ?? 0}`}
                prefix={summary?.serverError5xxCount ? <FireOutlined /> : <ExclamationCircleOutlined />}
                loading={summaryQuery.isLoading}
              />
            </Card>
          </Col>
          <Col xs={24} sm={12} lg={6}>
            <Card>
              <Statistic
                title={t('audit.logs.requestSummaryAvgMs')}
                value={summary?.avgDurationMs ?? 0}
                suffix="ms"
                prefix={<ClockCircleOutlined />}
                loading={summaryQuery.isLoading}
              />
            </Card>
          </Col>
        </Row>

        <ProTable<RequestLogDto, RequestSearchValues>
          headerTitle={t('audit.logs.requestTableTitle')}
          dateFormatter={false}
          search={{ labelWidth: 'auto', defaultCollapsed: false }}
          options={{ reload: () => void listQuery.refetch(), density: true, setting: true }}
          onSubmit={(values) => {
            const range = Array.isArray(values.timeRange) ? values.timeRange : null;
            setFilters({
              httpMethod: values.httpMethod || undefined,
              requestPath: values.requestPath?.trim() || undefined,
              statusClass: values.statusClass || undefined,
              isSlow: values.isSlow === 'true' ? true : values.isSlow === 'false' ? false : undefined,
              actorName: values.actorName?.trim() || undefined,
              clientIp: values.clientIp?.trim() || undefined,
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
          locale={{ emptyText: <Empty description={t('audit.logs.requestEmpty')} /> }}
          pagination={{
            current: page,
            pageSize,
            total: listQuery.data?.total ?? 0,
            showSizeChanger: true,
            pageSizeOptions: ['10', '20', '50', '100'],
            showTotal: (tot) => t('audit.logs.requestTotal', { total: tot }),
            onChange: (p, ps) => {
              setPage(p);
              setPageSize(ps);
            },
          }}
        />

        <Drawer
          title={t('audit.logs.requestDetailTitle')}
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
            <Descriptions column={2} bordered size="small">
              <Descriptions.Item label={t('audit.colTime')}>
                {formatDateTime(selected.createdAtUtc)}
              </Descriptions.Item>
              <Descriptions.Item label={t('audit.logs.requestColStatus')}>
                <Tag color={statusTagColor(selected.statusCode)}>{selected.statusCode}</Tag>
              </Descriptions.Item>
              <Descriptions.Item label={t('audit.logs.requestColMethod')}>
                <Tag color={METHOD_COLORS[selected.httpMethod] ?? 'default'}>{selected.httpMethod}</Tag>
              </Descriptions.Item>
              <Descriptions.Item label={t('audit.logs.colDurationMs')}>
                {t('audit.logs.durationMsValue', { ms: selected.durationMs })}{' '}
                {selected.isSlow && <Tag color="volcano">{t('audit.logs.requestSlowTag')}</Tag>}
              </Descriptions.Item>
              <Descriptions.Item label={t('audit.logs.requestColPath')} span={2}>
                <Typography.Text code>{selected.requestPath}</Typography.Text>
              </Descriptions.Item>
              {selected.routeTemplate && (
                <Descriptions.Item label={t('audit.logs.requestColRoute')} span={2}>
                  <Typography.Text code>{selected.routeTemplate}</Typography.Text>
                </Descriptions.Item>
              )}
              {selected.queryString && (
                <Descriptions.Item label={t('audit.logs.colQueryString')} span={2}>
                  <Typography.Text code>{selected.queryString}</Typography.Text>
                </Descriptions.Item>
              )}
              <Descriptions.Item label={t('audit.logs.requestColBytes')} span={2}>
                {formatBytes(selected.requestBytes)} / {formatBytes(selected.responseBytes)}
              </Descriptions.Item>
              <Descriptions.Item label={t('audit.colActor')}>
                {selected.actorName || t('audit.actorSystem')}
              </Descriptions.Item>
              <Descriptions.Item label={t('audit.colClientIp')}>
                {selected.clientIp || '-'}
              </Descriptions.Item>
              <Descriptions.Item label={t('audit.loginColDevice')} span={2}>
                {[selected.browser, selected.operatingSystem].filter(Boolean).join(' / ') || '-'}
              </Descriptions.Item>
              <Descriptions.Item label={t('audit.detailTraceId')} span={2}>
                <Typography.Text code copyable>
                  {selected.traceId}
                </Typography.Text>
              </Descriptions.Item>
            </Descriptions>
          )}
        </Drawer>

        <TraceTimelineDrawer traceId={activeTraceId} onClose={() => setActiveTraceId(null)} />
      </div>
    </PageContainer>
  );
};

export default RequestLogsPage;
