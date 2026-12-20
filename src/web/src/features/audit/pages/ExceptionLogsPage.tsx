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
  BugOutlined,
  ExclamationCircleOutlined,
  EyeOutlined,
  FireOutlined,
  NodeIndexOutlined,
  ReloadOutlined,
  ThunderboltOutlined,
} from '@ant-design/icons';
import { keepPreviousData, useQuery } from '@tanstack/react-query';
import type { Dayjs } from 'dayjs';
import { auditApi } from '../api';
import { structuredLogsKeys } from '../api/queryKeys';
import { TraceTimelineDrawer } from '../components/TraceTimelineDrawer';
import type { ExceptionLogDto } from '../types';
import { toUtcIso } from '../utils/logFormatters';
import { useDisplayFormat } from '@/app/providers/UserPreferencesContext';
import { useI18n } from '@/shared/i18n';
import { useResizableColumns } from '@/shared/hooks/useResizableColumns';

interface ExceptionSearchValues {
  source?: string;
  severity?: string;
  exceptionType?: string;
  requestPath?: string;
  traceId?: string;
  timeRange?: [Dayjs | string | null, Dayjs | string | null] | null;
}

export const ExceptionLogsPage: React.FC = () => {
  const { t } = useI18n();
  const { formatDateTime } = useDisplayFormat();
  const [page, setPage] = useState(1);
  const [pageSize, setPageSize] = useState(20);
  const [filters, setFilters] = useState<{
    source?: string;
    severity?: string;
    exceptionType?: string;
    requestPath?: string;
    traceId?: string;
    fromUtc?: string;
    toUtc?: string;
  }>({});
  const [selectedId, setSelectedId] = useState<string | null>(null);
  const [selectedSeed, setSelectedSeed] = useState<ExceptionLogDto | null>(null);
  const [activeTraceId, setActiveTraceId] = useState<string | null>(null);

  const listParams = useMemo(() => ({ page, pageSize, ...filters }), [page, pageSize, filters]);

  const summaryQuery = useQuery({
    queryKey: structuredLogsKeys.exceptionsSummary,
    queryFn: ({ signal }) => auditApi.getExceptionLogSummary(signal),
  });

  const listQuery = useQuery({
    queryKey: structuredLogsKeys.exceptionsList(listParams),
    queryFn: ({ signal }) => auditApi.listExceptionLogs(listParams, signal),
    placeholderData: keepPreviousData,
  });

  const detailQuery = useQuery({
    queryKey: structuredLogsKeys.exceptionDetail(selectedId),
    queryFn: ({ signal }) => auditApi.getExceptionLogDetail(selectedId!, signal),
    enabled: Boolean(selectedId),
  });

  const activeDetail = detailQuery.data ?? selectedSeed;

  const columns = useMemo<ProColumns<ExceptionLogDto>[]>(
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
        title: t('audit.logs.exceptionColSource'),
        dataIndex: 'source',
        key: 'source',
        width: 110,
        valueType: 'select',
        valueEnum: {
          Http: { text: 'HTTP' },
          Hangfire: { text: 'Hangfire' },
          Cap: { text: 'CAP' },
          System: { text: 'System' },
        },
        fieldProps: { placeholder: t('audit.logs.exceptionSourcePlaceholder'), allowClear: true },
        render: (_, r) => <Tag color="blue">{r.source}</Tag>,
      },
      {
        title: t('audit.logs.exceptionColSeverity'),
        dataIndex: 'severity',
        key: 'severity',
        width: 95,
        valueType: 'select',
        valueEnum: {
          Error: { text: 'Error' },
          Warning: { text: 'Warning' },
          Critical: { text: 'Critical' },
        },
        fieldProps: { placeholder: t('audit.logs.exceptionSeverityPlaceholder'), allowClear: true },
        render: (_, r) => (
          <Tag color={r.severity === 'Warning' ? 'warning' : 'error'}>{r.severity}</Tag>
        ),
      },
      {
        title: t('audit.logs.exceptionColStatus'),
        dataIndex: 'statusCode',
        key: 'statusCode',
        width: 85,
        search: false,
        render: (_, r) =>
          r.statusCode ? (
            <Tag color={r.statusCode >= 500 ? 'error' : 'warning'}>{r.statusCode}</Tag>
          ) : (
            '-'
          ),
      },
      {
        title: t('audit.logs.exceptionColType'),
        dataIndex: 'exceptionType',
        key: 'exceptionType',
        width: 220,
        ellipsis: true,
        fieldProps: { placeholder: t('audit.logs.exceptionTypePlaceholder'), allowClear: true },
        render: (_, r) => <Typography.Text code>{r.exceptionType}</Typography.Text>,
      },
      {
        title: t('audit.logs.exceptionColMessage'),
        dataIndex: 'message',
        key: 'message',
        width: 260,
        ellipsis: true,
        search: false,
      },
      {
        title: t('audit.logs.exceptionColPath'),
        dataIndex: 'requestPath',
        key: 'requestPath',
        width: 210,
        ellipsis: true,
        fieldProps: { placeholder: t('audit.logs.exceptionPathPlaceholder'), allowClear: true },
        render: (_, r) =>
          r.requestPath ? `${r.httpMethod ? `${r.httpMethod} ` : ''}${r.requestPath}` : '-',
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
        width: 110,
        fixed: 'right',
        search: false,
        render: (_, r) => (
          <Button
            type="link"
            size="small"
            icon={<EyeOutlined />}
            onClick={() => {
              setSelectedSeed(r);
              setSelectedId(r.id);
            }}
          >
            {t('common.detail')}
          </Button>
        ),
      },
    ],
    [formatDateTime, t],
  );

  const { columns: resizableColumns, components: tableComponents } = useResizableColumns(columns, {
    tableKey: 'logs.exceptions',
  });

  const summary = summaryQuery.data;

  return (
    <PageContainer
      title={<h1>{t('audit.logs.exceptionTitle')}</h1>}
      content={t('audit.logs.exceptionSubtitle')}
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
                title={t('audit.logs.exceptionSummaryTotal24h')}
                value={summary?.total24h ?? 0}
                prefix={<BugOutlined />}
                loading={summaryQuery.isLoading}
              />
            </Card>
          </Col>
          <Col xs={24} sm={12} md={6}>
            <Card>
              <Statistic
                title={t('audit.logs.exceptionSummary5xx')}
                value={summary?.serverError5xxCount ?? 0}
                prefix={<FireOutlined />}
                loading={summaryQuery.isLoading}
              />
            </Card>
          </Col>
          <Col xs={24} sm={12} md={6}>
            <Card>
              <Statistic
                title={t('audit.logs.exceptionSummaryBg')}
                value={summary?.backgroundFailureCount ?? 0}
                prefix={<ThunderboltOutlined />}
                loading={summaryQuery.isLoading}
              />
            </Card>
          </Col>
          <Col xs={24} sm={12} md={6}>
            <Card>
              <Statistic
                title={t('audit.logs.exceptionSummaryTypes')}
                value={summary?.uniqueExceptionTypeCount ?? 0}
                prefix={<ExclamationCircleOutlined />}
                loading={summaryQuery.isLoading}
              />
            </Card>
          </Col>
        </Row>

        <ProTable<ExceptionLogDto, ExceptionSearchValues>
          headerTitle={t('audit.logs.exceptionTableTitle')}
          dateFormatter={false}
          search={{ labelWidth: 'auto', defaultCollapsed: false }}
          options={{ reload: () => void listQuery.refetch(), density: true, setting: true }}
          onSubmit={(values) => {
            const range = Array.isArray(values.timeRange) ? values.timeRange : null;
            setFilters({
              source: values.source || undefined,
              severity: values.severity || undefined,
              exceptionType: values.exceptionType?.trim() || undefined,
              requestPath: values.requestPath?.trim() || undefined,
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
          locale={{ emptyText: <Empty description={t('audit.logs.exceptionEmpty')} /> }}
          pagination={{
            current: page,
            pageSize,
            total: listQuery.data?.total ?? 0,
            showSizeChanger: true,
            pageSizeOptions: ['10', '20', '50', '100'],
            showTotal: (tot) => t('audit.logs.exceptionTotal', { total: tot }),
            onChange: (p, ps) => {
              setPage(p);
              setPageSize(ps);
            },
          }}
        />

        <Drawer
          title={t('audit.logs.exceptionDetailTitle')}
          open={Boolean(selectedId)}
          onClose={() => {
            setSelectedId(null);
            setSelectedSeed(null);
          }}
          size="large"
          destroyOnHidden
          extra={
            activeDetail?.traceId && (
              <Button
                icon={<NodeIndexOutlined />}
                onClick={() => setActiveTraceId(activeDetail.traceId)}
              >
                {t('audit.logs.traceTimelineButton')}
              </Button>
            )
          }
        >
          {activeDetail && (
            <Space orientation="vertical" size={16} style={{ width: '100%' }}>
              <Descriptions column={2} bordered size="small">
                <Descriptions.Item label={t('audit.colTime')}>
                  {formatDateTime(activeDetail.createdAtUtc)}
                </Descriptions.Item>
                <Descriptions.Item label={t('audit.logs.exceptionColSource')}>
                  <Tag color="blue">{activeDetail.source}</Tag>
                </Descriptions.Item>
                <Descriptions.Item label={t('audit.logs.exceptionColSeverity')}>
                  <Tag color={activeDetail.severity === 'Warning' ? 'warning' : 'error'}>
                    {activeDetail.severity}
                  </Tag>
                </Descriptions.Item>
                <Descriptions.Item label={t('audit.logs.exceptionColStatus')}>
                  {activeDetail.statusCode ?? '-'}
                </Descriptions.Item>
                <Descriptions.Item label={t('audit.logs.exceptionColErrorCode')}>
                  {activeDetail.errorCode || '-'}
                </Descriptions.Item>
                <Descriptions.Item label={t('audit.colActor')}>
                  {activeDetail.actorName || t('audit.actorSystem')}
                </Descriptions.Item>
                <Descriptions.Item label={t('audit.colClientIp')}>
                  {activeDetail.clientIp || '-'}
                </Descriptions.Item>
                <Descriptions.Item label={t('audit.detailTraceId')}>
                  <Typography.Text code copyable>
                    {activeDetail.traceId}
                  </Typography.Text>
                </Descriptions.Item>
                <Descriptions.Item label={t('audit.logs.exceptionColType')} span={2}>
                  <Typography.Text code>{activeDetail.exceptionType}</Typography.Text>
                </Descriptions.Item>
                <Descriptions.Item label={t('audit.logs.exceptionColPath')} span={2}>
                  {activeDetail.requestPath
                    ? `${activeDetail.httpMethod ? `${activeDetail.httpMethod} ` : ''}${activeDetail.requestPath}`
                    : '-'}
                </Descriptions.Item>
                {activeDetail.queryString && (
                  <Descriptions.Item label={t('audit.logs.colQueryString')} span={2}>
                    <Typography.Text code>{activeDetail.queryString}</Typography.Text>
                  </Descriptions.Item>
                )}
                <Descriptions.Item label={t('audit.logs.exceptionColMessage')} span={2}>
                  {activeDetail.message}
                </Descriptions.Item>
                {activeDetail.userAgent && (
                  <Descriptions.Item label={t('audit.logs.colUserAgent')} span={2}>
                    {activeDetail.userAgent}
                  </Descriptions.Item>
                )}
              </Descriptions>

              {activeDetail.stackTrace && (
                <div>
                  <Typography.Title level={5}>{t('audit.logs.exceptionStackTrace')}</Typography.Title>
                  <pre
                    style={{
                      margin: 0,
                      padding: 12,
                      background: 'var(--ant-color-fill-tertiary, #f5f5f5)',
                      borderRadius: 6,
                      fontSize: 12,
                      overflowX: 'auto',
                      maxHeight: 420,
                      whiteSpace: 'pre-wrap',
                      wordBreak: 'break-word',
                    }}
                  >
                    {activeDetail.stackTrace}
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

export default ExceptionLogsPage;
