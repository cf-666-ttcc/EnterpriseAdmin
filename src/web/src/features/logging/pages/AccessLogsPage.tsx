import React, { useMemo, useState } from 'react';
import { PageContainer } from '@ant-design/pro-components/layout';
import {
  Button,
  DatePicker,
  Form,
  Input,
  InputNumber,
  Select,
  Tag,
  Typography,
  type TableColumnsType,
} from 'antd';
import { keepPreviousData, useQuery } from '@tanstack/react-query';
import { useDisplayFormat } from '@/app/providers/UserPreferencesContext';
import { AdminTable } from '@/shared/components/AdminTable';
import { SearchForm } from '@/shared/components/SearchForm';
import { useI18n } from '@/shared/i18n';
import { loggingApi } from '../api';
import { loggingKeys } from '../api/queryKeys';
import {
  ClientEndpointCell,
  HttpMethodTag,
  HttpStatusTag,
  TraceLink,
} from '../components/LogBadges';
import { LogDetailDrawer } from '../components/LogDetailDrawer';
import { TraceCorrelationDrawer } from '../components/TraceCorrelationDrawer';
import type { AccessLogDto, AccessLogListParams, CorrelationTarget } from '../types';
import { cleanText, toIsoRange, type DateRangeValue } from '../utils/filterUtils';

interface AccessSearchValues {
  traceId?: string;
  httpMethod?: string;
  path?: string;
  statusCode?: number;
  isSlow?: 'true' | 'false';
  actorName?: string;
  clientIp?: string;
  range?: DateRangeValue;
}

const EMPTY_ROWS: AccessLogDto[] = [];

export const AccessLogsPage: React.FC = () => {
  const { t } = useI18n();
  const { formatDateTime } = useDisplayFormat();
  const [form] = Form.useForm<AccessSearchValues>();
  const [page, setPage] = useState(1);
  const [pageSize, setPageSize] = useState(20);
  const [filters, setFilters] = useState<Omit<AccessLogListParams, 'page' | 'pageSize'>>({});
  const [detail, setDetail] = useState<AccessLogDto | null>(null);
  const [corrTarget, setCorrTarget] = useState<CorrelationTarget | null>(null);

  const listParams = useMemo<AccessLogListParams>(
    () => ({ ...filters, page, pageSize }),
    [filters, page, pageSize],
  );

  const query = useQuery({
    queryKey: loggingKeys.access(listParams),
    queryFn: ({ signal }) => loggingApi.listAccess(listParams, signal),
    placeholderData: keepPreviousData,
  });

  const handleSearch = (values: AccessSearchValues) => {
    const { fromUtc, toUtc } = toIsoRange(values.range);
    setPage(1);
    setFilters({
      traceId: cleanText(values.traceId),
      method: values.httpMethod,
      path: cleanText(values.path),
      statusCode: values.statusCode,
      isSlow: values.isSlow === undefined ? undefined : values.isSlow === 'true',
      clientIp: cleanText(values.clientIp),
      fromUtc,
      toUtc,
    });
  };

  const handleReset = () => {
    form.resetFields();
    setPage(1);
    setFilters({});
  };

  const columns = useMemo<TableColumnsType<AccessLogDto>>(
    () => [
      {
        title: t('logging.colTime'),
        dataIndex: 'createdAtUtc',
        key: 'createdAtUtc',
        width: 176,
        render: (v: string) => formatDateTime(v),
      },
      {
        title: t('logging.colMethod'),
        dataIndex: 'httpMethod',
        key: 'httpMethod',
        width: 90,
        render: (v: string) => <HttpMethodTag method={v} />,
      },
      {
        title: t('logging.colPath'),
        dataIndex: 'requestPath',
        key: 'requestPath',
        width: 260,
        ellipsis: true,
        render: (v: string, row) => (
          <div>
            <Typography.Text code>{v}</Typography.Text>
            {row.queryString ? (
              <div>
                <Typography.Text type="secondary" style={{ fontSize: 12 }} ellipsis>
                  {row.queryString}
                </Typography.Text>
              </div>
            ) : null}
          </div>
        ),
      },
      {
        title: t('logging.colStatus'),
        dataIndex: 'statusCode',
        key: 'statusCode',
        width: 96,
        render: (v: number) => <HttpStatusTag statusCode={v} />,
      },
      {
        title: t('logging.colDuration'),
        dataIndex: 'durationMs',
        key: 'durationMs',
        width: 112,
        render: (v: number, row) => (
          <span>
            {t('logging.durationMs', { ms: v })}{' '}
            {row.isSlow ? <Tag color="orange">{t('logging.slowTag')}</Tag> : null}
          </span>
        ),
      },
      {
        title: t('logging.colActor'),
        dataIndex: 'actorName',
        key: 'actorName',
        width: 130,
        render: (v: string | null) => v || '-',
      },
      {
        title: t('logging.colClient'),
        key: 'client',
        width: 230,
        render: (_, row) => (
          <ClientEndpointCell
            clientIp={row.clientIp}
            ipLocation={row.ipLocation}
            browser={row.browser}
            operatingSystem={row.operatingSystem}
            deviceType={row.deviceType}
            onCorrelate={setCorrTarget}
          />
        ),
      },
      {
        title: t('logging.colTraceId'),
        dataIndex: 'traceId',
        key: 'traceId',
        width: 150,
        render: (v: string) => <TraceLink traceId={v} onCorrelate={setCorrTarget} />,
      },
      {
        title: t('common.actions'),
        key: 'actions',
        width: 90,
        fixed: 'right',
        render: (_, row) => (
          <Button type="link" size="small" onClick={() => setDetail(row)}>
            {t('logging.viewDetail')}
          </Button>
        ),
      },
    ],
    [formatDateTime, t],
  );

  return (
    <PageContainer title={t('logging.accessTitle')} subTitle={t('logging.accessSubtitle')}>
      <div style={{ display: 'flex', flexDirection: 'column', gap: 16 }}>
        <SearchForm<AccessSearchValues>
          form={form}
          onSearch={handleSearch}
          onReset={handleReset}
          loading={query.isFetching}
          primaryFields={
            <>
              <Form.Item name="path" label={t('logging.colPath')}>
                <Input allowClear placeholder={t('logging.placeholderPath')} />
              </Form.Item>
              <Form.Item name="httpMethod" label={t('logging.colMethod')}>
                <Select
                  allowClear
                  options={['GET', 'POST', 'PUT', 'PATCH', 'DELETE'].map((m) => ({
                    label: m,
                    value: m,
                  }))}
                />
              </Form.Item>
              <Form.Item name="statusCode" label={t('logging.colStatus')}>
                <InputNumber min={100} max={599} style={{ width: '100%' }} />
              </Form.Item>
              <Form.Item name="traceId" label={t('logging.colTraceId')}>
                <Input allowClear />
              </Form.Item>
            </>
          }
          advancedFields={
            <>
              <Form.Item name="actorName" label={t('logging.colActor')}>
                <Input allowClear />
              </Form.Item>
              <Form.Item name="clientIp" label={t('logging.colClientIp')}>
                <Input allowClear />
              </Form.Item>
              <Form.Item name="isSlow" label={t('logging.filterSlowOnly')}>
                <Select
                  allowClear
                  options={[
                    { label: t('common.yes'), value: 'true' },
                    { label: t('common.no'), value: 'false' },
                  ]}
                />
              </Form.Item>
              <Form.Item name="range" label={t('logging.filterTimeRange')}>
                <DatePicker.RangePicker showTime style={{ width: '100%' }} />
              </Form.Item>
            </>
          }
        />

        <AdminTable<AccessLogDto>
          tableKey="logging-access"
          rowKey="id"
          columns={columns}
          dataSource={query.data?.items ?? EMPTY_ROWS}
          loading={query.isLoading || query.isFetching}
          error={query.error}
          onRetry={() => void query.refetch()}
          total={query.data?.total ?? 0}
          page={page}
          pageSize={pageSize}
          onPageChange={(p, ps) => {
            setPage(p);
            setPageSize(ps);
          }}
          onRefresh={() => void query.refetch()}
          emptyDescription={t('logging.empty')}
          scrollX={1320}
        />
      </div>

      <LogDetailDrawer
        open={Boolean(detail)}
        title={t('logging.accessDetailTitle')}
        traceId={detail?.traceId}
        onClose={() => setDetail(null)}
        onCorrelate={setCorrTarget}
        fields={
          detail
            ? [
                { key: 'time', label: t('logging.colTime'), value: formatDateTime(detail.createdAtUtc) },
                { key: 'method', label: t('logging.colMethod'), value: <HttpMethodTag method={detail.httpMethod} /> },
                { key: 'path', label: t('logging.colPath'), value: detail.requestPath, span: 2 },
                { key: 'route', label: t('logging.colRouteTemplate'), value: detail.routeTemplate },
                { key: 'query', label: t('logging.colQueryString'), value: detail.queryString },
                { key: 'status', label: t('logging.colStatus'), value: <HttpStatusTag statusCode={detail.statusCode} /> },
                { key: 'duration', label: t('logging.colDuration'), value: `${detail.durationMs} ms` },
                { key: 'reqBytes', label: t('logging.colRequestBytes'), value: detail.requestBytes ?? '-' },
                { key: 'resBytes', label: t('logging.colResponseBytes'), value: detail.responseBytes ?? '-' },
                { key: 'actor', label: t('logging.colActor'), value: detail.actorName },
                { key: 'session', label: t('logging.filterSessionId'), value: detail.sessionId },
                { key: 'ip', label: t('logging.colClientIp'), value: `${detail.clientIp ?? '-'} ${detail.ipLocation ? `(${detail.ipLocation})` : ''}` },
                { key: 'device', label: t('logging.colDevice'), value: [detail.browser, detail.operatingSystem, detail.deviceType].filter(Boolean).join(' · ') || '-' },
                { key: 'referer', label: t('logging.colReferer'), value: detail.referer, span: 2 },
                { key: 'ua', label: t('logging.colUserAgent'), value: detail.userAgent, span: 2 },
              ]
            : []
        }
      />

      <TraceCorrelationDrawer
        target={corrTarget}
        onClose={() => setCorrTarget(null)}
        onChangeTarget={setCorrTarget}
      />
    </PageContainer>
  );
};
