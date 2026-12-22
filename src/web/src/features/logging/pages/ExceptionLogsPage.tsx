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
  Tag,
  Typography,
  type TableColumnsType,
} from 'antd';
import { RobotOutlined } from '@ant-design/icons';
import { keepPreviousData, useQuery } from '@tanstack/react-query';
import { useDisplayFormat } from '@/app/providers/UserPreferencesContext';
import { useAgentCopilot, useRegisterAgentContext } from '@/shared/agent/context';
import { AdminTable } from '@/shared/components/AdminTable';
import { SearchForm } from '@/shared/components/SearchForm';
import { useI18n } from '@/shared/i18n';
import { loggingApi } from '../api';
import { loggingKeys } from '../api/queryKeys';
import {
  HttpMethodTag,
  HttpStatusTag,
  JsonCodeBlock,
  SeverityTag,
  TraceLink,
} from '../components/LogBadges';
import { LogDetailDrawer } from '../components/LogDetailDrawer';
import { TraceCorrelationDrawer } from '../components/TraceCorrelationDrawer';
import type { CorrelationTarget, ExceptionLogDto, ExceptionLogListParams } from '../types';
import { cleanText, toIsoRange, type DateRangeValue } from '../utils/filterUtils';

interface ExceptionSearchValues {
  traceId?: string;
  source?: string;
  severity?: string;
  exceptionType?: string;
  statusCode?: number;
  actorName?: string;
  range?: DateRangeValue;
}

const EMPTY_ROWS: ExceptionLogDto[] = [];

export const ExceptionLogsPage: React.FC = () => {
  const { t } = useI18n();
  const { formatDateTime } = useDisplayFormat();
  const copilot = useAgentCopilot();
  const [form] = Form.useForm<ExceptionSearchValues>();
  const [page, setPage] = useState(1);
  const [pageSize, setPageSize] = useState(20);
  const [filters, setFilters] = useState<Omit<ExceptionLogListParams, 'page' | 'pageSize'>>({});
  const [detail, setDetail] = useState<ExceptionLogDto | null>(null);
  const [corrTarget, setCorrTarget] = useState<CorrelationTarget | null>(null);

  useRegisterAgentContext(
    useMemo(
      () =>
        detail
          ? {
              moduleKey: 'logging',
              routePath: '/logging/exceptions',
              entityType: 'ExceptionLog',
              entityId: detail.id,
              title: detail.exceptionType,
            }
          : {
              moduleKey: 'logging',
              routePath: '/logging/exceptions',
              title: t('logging.exceptionsTitle'),
            },
      [detail, t],
    ),
  );

  const listParams = useMemo<ExceptionLogListParams>(
    () => ({ ...filters, page, pageSize }),
    [filters, page, pageSize],
  );

  const query = useQuery({
    queryKey: loggingKeys.exceptions(listParams),
    queryFn: ({ signal }) => loggingApi.listExceptions(listParams, signal),
    placeholderData: keepPreviousData,
  });

  const handleSearch = (values: ExceptionSearchValues) => {
    const { fromUtc, toUtc } = toIsoRange(values.range);
    setPage(1);
    setFilters({
      traceId: cleanText(values.traceId),
      source: values.source,
      severity: values.severity,
      exceptionType: cleanText(values.exceptionType),
      fromUtc,
      toUtc,
    });
  };

  const handleReset = () => {
    form.resetFields();
    setPage(1);
    setFilters({});
  };

  const columns = useMemo<TableColumnsType<ExceptionLogDto>>(
    () => [
      {
        title: t('logging.colTime'),
        dataIndex: 'createdAtUtc',
        key: 'createdAtUtc',
        width: 176,
        render: (v: string) => formatDateTime(v),
      },
      {
        title: t('logging.colSeverity'),
        dataIndex: 'severity',
        key: 'severity',
        width: 100,
        render: (v: string) => <SeverityTag severity={v} />,
      },
      {
        title: t('logging.colSource'),
        dataIndex: 'source',
        key: 'source',
        width: 120,
        render: (v: string) => <Tag>{v}</Tag>,
      },
      {
        title: t('logging.colException'),
        dataIndex: 'exceptionType',
        key: 'exceptionType',
        width: 280,
        ellipsis: true,
        render: (v: string, row) => (
          <div>
            <Typography.Text strong type="danger">
              {v}
            </Typography.Text>
            <div>
              <Typography.Text type="secondary" style={{ fontSize: 12 }} ellipsis>
                {row.message}
              </Typography.Text>
            </div>
          </div>
        ),
      },
      {
        title: t('logging.colEndpoint'),
        key: 'endpoint',
        width: 220,
        ellipsis: true,
        render: (_, row) =>
          row.requestPath ? (
            <span>
              <HttpMethodTag method={row.httpMethod} />
              <Typography.Text code>{row.requestPath}</Typography.Text>
            </span>
          ) : (
            '-'
          ),
      },
      {
        title: t('logging.colStatus'),
        dataIndex: 'statusCode',
        key: 'statusCode',
        width: 90,
        render: (v: number | null) => <HttpStatusTag statusCode={v} />,
      },
      {
        title: t('logging.colActor'),
        dataIndex: 'actorName',
        key: 'actorName',
        width: 120,
        render: (v: string | null) => v || '-',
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
      title={t('logging.exceptionsTitle')}
      subTitle={t('logging.exceptionsSubtitle')}
      extra={
        copilot ? (
          <Button
            icon={<RobotOutlined />}
            onClick={() =>
              copilot.openCopilot({
                agentSlug: 'log-analyst',
                prompt: detail
                  ? t('logging.aiAnalyzeExceptionItemPrompt', {
                      id: detail.id,
                      traceId: detail.traceId,
                      type: detail.exceptionType,
                    })
                  : t('logging.aiAnalyzeExceptionsPrompt'),
                autoSend: true,
              })
            }
          >
            {t('logging.aiAnalyzeExceptions')}
          </Button>
        ) : null
      }
    >
      <div style={{ display: 'flex', flexDirection: 'column', gap: 16 }}>
        <SearchForm<ExceptionSearchValues>
          form={form}
          onSearch={handleSearch}
          onReset={handleReset}
          loading={query.isFetching}
          primaryFields={
            <>
              <Form.Item name="exceptionType" label={t('logging.colException')}>
                <Input allowClear />
              </Form.Item>
              <Form.Item name="severity" label={t('logging.colSeverity')}>
                <Select
                  allowClear
                  options={['Warning', 'Error', 'Critical'].map((v) => ({ label: v, value: v }))}
                />
              </Form.Item>
              <Form.Item name="source" label={t('logging.colSource')}>
                <Select
                  allowClear
                  options={['Http', 'Hangfire', 'Logger', 'Background'].map((v) => ({
                    label: v,
                    value: v,
                  }))}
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
              <Form.Item name="actorName" label={t('logging.colActor')}>
                <Input allowClear />
              </Form.Item>
              <Form.Item name="range" label={t('logging.filterTimeRange')}>
                <DatePicker.RangePicker showTime style={{ width: '100%' }} />
              </Form.Item>
            </>
          }
        />

        <AdminTable<ExceptionLogDto>
          tableKey="logging-exceptions"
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
          scrollX={1380}
        />
      </div>

      <LogDetailDrawer
        open={Boolean(detail)}
        title={detail?.exceptionType || t('logging.exceptionsDetailTitle')}
        traceId={detail?.traceId}
        onClose={() => setDetail(null)}
        onCorrelate={setCorrTarget}
        fields={
          detail
            ? [
                { key: 'time', label: t('logging.colTime'), value: formatDateTime(detail.createdAtUtc) },
                { key: 'severity', label: t('logging.colSeverity'), value: <SeverityTag severity={detail.severity} /> },
                { key: 'source', label: t('logging.colSource'), value: detail.source },
                { key: 'status', label: t('logging.colStatus'), value: <HttpStatusTag statusCode={detail.statusCode} /> },
                { key: 'errorCode', label: t('logging.colFailureCode'), value: detail.errorCode },
                { key: 'actor', label: t('logging.colActor'), value: detail.actorName },
                { key: 'path', label: t('logging.colEndpoint'), value: `${detail.httpMethod ?? ''} ${detail.requestPath ?? ''}`.trim() || '-', span: 2 },
                { key: 'message', label: t('logging.colMessage'), value: detail.message, span: 2 },
                { key: 'ip', label: t('logging.colClientIp'), value: `${detail.clientIp ?? '-'} ${detail.ipLocation ? `(${detail.ipLocation})` : ''}` },
                { key: 'session', label: t('logging.filterSessionId'), value: detail.sessionId },
              ]
            : []
        }
        extra={
          detail?.stackTrace ? (
            <Card size="small" title={t('logging.colStackTrace')}>
              <JsonCodeBlock value={detail.stackTrace} maxHeight={360} />
            </Card>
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
