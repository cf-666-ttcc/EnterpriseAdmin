import React, { useMemo, useState } from 'react';
import { PageContainer } from '@ant-design/pro-components/layout';
import {
  Button,
  Card,
  DatePicker,
  Form,
  Input,
  InputNumber,
  Select,
  Space,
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
  HttpMethodTag,
  HttpStatusTag,
  JsonCodeBlock,
  TraceLink,
} from '../components/LogBadges';
import { LogDetailDrawer } from '../components/LogDetailDrawer';
import { TraceCorrelationDrawer } from '../components/TraceCorrelationDrawer';
import type { CorrelationTarget, OutboundHttpLogDto, OutboundHttpLogListParams } from '../types';
import { cleanText, toIsoRange, type DateRangeValue } from '../utils/filterUtils';

interface OutboundSearchValues {
  clientName?: string;
  targetHost?: string;
  isSuccess?: 'true' | 'false';
  statusCode?: number;
  traceId?: string;
  range?: DateRangeValue;
}

const EMPTY_ROWS: OutboundHttpLogDto[] = [];

export const OutboundHttpLogsPage: React.FC = () => {
  const { t } = useI18n();
  const { formatDateTime } = useDisplayFormat();
  const [form] = Form.useForm<OutboundSearchValues>();
  const [page, setPage] = useState(1);
  const [pageSize, setPageSize] = useState(20);
  const [filters, setFilters] = useState<Omit<OutboundHttpLogListParams, 'page' | 'pageSize'>>({});
  const [detail, setDetail] = useState<OutboundHttpLogDto | null>(null);
  const [corrTarget, setCorrTarget] = useState<CorrelationTarget | null>(null);

  const listParams = useMemo<OutboundHttpLogListParams>(
    () => ({ ...filters, page, pageSize }),
    [filters, page, pageSize],
  );

  const query = useQuery({
    queryKey: loggingKeys.outboundHttp(listParams),
    queryFn: ({ signal }) => loggingApi.listOutboundHttp(listParams, signal),
    placeholderData: keepPreviousData,
  });

  const handleSearch = (values: OutboundSearchValues) => {
    const { fromUtc, toUtc } = toIsoRange(values.range);
    setPage(1);
    setFilters({
      clientName: cleanText(values.clientName),
      targetHost: cleanText(values.targetHost),
      isSuccess: values.isSuccess === undefined ? undefined : values.isSuccess === 'true',
      statusCode: values.statusCode,
      traceId: cleanText(values.traceId),
      fromUtc,
      toUtc,
    });
  };

  const handleReset = () => {
    form.resetFields();
    setPage(1);
    setFilters({});
  };

  const columns = useMemo<TableColumnsType<OutboundHttpLogDto>>(
    () => [
      {
        title: t('logging.colTime'),
        dataIndex: 'createdAtUtc',
        key: 'createdAtUtc',
        width: 176,
        render: (v: string) => formatDateTime(v),
      },
      {
        title: t('logging.colClientName'),
        dataIndex: 'clientName',
        key: 'clientName',
        width: 140,
        render: (v: string) => <Tag color="volcano">{v}</Tag>,
      },
      {
        title: t('logging.colMethod'),
        dataIndex: 'httpMethod',
        key: 'httpMethod',
        width: 88,
        render: (v: string) => <HttpMethodTag method={v} />,
      },
      {
        title: t('logging.colTargetUrl'),
        dataIndex: 'targetUrl',
        key: 'targetUrl',
        width: 300,
        ellipsis: true,
        render: (v: string, row) => (
          <div>
            <Typography.Text code>{v}</Typography.Text>
            {row.errorMessage ? (
              <div>
                <Typography.Text type="danger" style={{ fontSize: 12 }} ellipsis>
                  {row.errorMessage}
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
        width: 100,
        render: (v: number | null, row) =>
          v !== null ? (
            <HttpStatusTag statusCode={v} />
          ) : (
            <Tag color="red">{row.errorType || t('logging.resultFailed')}</Tag>
          ),
      },
      {
        title: t('logging.colDuration'),
        dataIndex: 'durationMs',
        key: 'durationMs',
        width: 96,
        render: (v: number) => t('logging.durationMs', { ms: v }),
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
    <PageContainer
      title={t('logging.outboundHttpTitle')}
      subTitle={t('logging.outboundHttpSubtitle')}
    >
      <div style={{ display: 'flex', flexDirection: 'column', gap: 16 }}>
        <SearchForm<OutboundSearchValues>
          form={form}
          onSearch={handleSearch}
          onReset={handleReset}
          loading={query.isFetching}
          primaryFields={
            <>
              <Form.Item name="targetHost" label={t('logging.colTargetHost')}>
                <Input allowClear />
              </Form.Item>
              <Form.Item name="clientName" label={t('logging.colClientName')}>
                <Input allowClear />
              </Form.Item>
              <Form.Item name="isSuccess" label={t('logging.colResult')}>
                <Select
                  allowClear
                  options={[
                    { label: t('logging.resultSuccess'), value: 'true' },
                    { label: t('logging.resultFailed'), value: 'false' },
                  ]}
                />
              </Form.Item>
              <Form.Item name="traceId" label={t('logging.colTraceId')}>
                <Input allowClear />
              </Form.Item>
            </>
          }
          advancedFields={
            <>
              <Form.Item name="statusCode" label={t('logging.colStatus')}>
                <InputNumber min={100} max={599} style={{ width: '100%' }} />
              </Form.Item>
              <Form.Item name="range" label={t('logging.filterTimeRange')}>
                <DatePicker.RangePicker showTime style={{ width: '100%' }} />
              </Form.Item>
            </>
          }
        />

        <AdminTable<OutboundHttpLogDto>
          tableKey="logging-outbound-http"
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
          scrollX={1240}
        />
      </div>

      <LogDetailDrawer
        open={Boolean(detail)}
        title={t('logging.outboundHttpDetailTitle')}
        traceId={detail?.traceId}
        onClose={() => setDetail(null)}
        onCorrelate={setCorrTarget}
        fields={
          detail
            ? [
                { key: 'time', label: t('logging.colTime'), value: formatDateTime(detail.createdAtUtc) },
                { key: 'client', label: t('logging.colClientName'), value: detail.clientName },
                { key: 'url', label: t('logging.colTargetUrl'), value: <><HttpMethodTag method={detail.httpMethod} /> {detail.targetUrl}</>, span: 2 },
                { key: 'status', label: t('logging.colStatus'), value: <HttpStatusTag statusCode={detail.statusCode} /> },
                { key: 'duration', label: t('logging.colDuration'), value: `${detail.durationMs} ms` },
                { key: 'error', label: t('logging.colException'), value: detail.errorType ? `${detail.errorType}: ${detail.errorMessage ?? ''}` : '-', span: 2 },
                { key: 'actor', label: t('logging.colActor'), value: detail.actorName },
                { key: 'ip', label: t('logging.colClientIp'), value: detail.clientIp },
              ]
            : []
        }
        extra={
          detail ? (
            <Space direction="vertical" size={12} style={{ width: '100%' }}>
              {detail.requestHeadersSummary ? (
                <Card size="small" title={t('logging.colRequestHeaders')}>
                  <JsonCodeBlock value={detail.requestHeadersSummary} maxHeight={180} />
                </Card>
              ) : null}
              {detail.requestBodySummary ? (
                <Card size="small" title={t('logging.colRequestBody')}>
                  <JsonCodeBlock value={detail.requestBodySummary} maxHeight={220} />
                </Card>
              ) : null}
              {detail.responseBodySummary ? (
                <Card size="small" title={t('logging.colResponseBody')}>
                  <JsonCodeBlock value={detail.responseBodySummary} maxHeight={220} />
                </Card>
              ) : null}
            </Space>
          ) : null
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
