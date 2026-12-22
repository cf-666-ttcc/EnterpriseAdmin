import React, { useMemo, useState } from 'react';
import { PageContainer } from '@ant-design/pro-components/layout';
import {
  Button,
  Card,
  DatePicker,
  Form,
  Input,
  Select,
  Space,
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
import { JsonCodeBlock, TraceLink } from '../components/LogBadges';
import { LogDetailDrawer } from '../components/LogDetailDrawer';
import { TraceCorrelationDrawer } from '../components/TraceCorrelationDrawer';
import type { CorrelationTarget, SystemEventLogDto, SystemEventLogListParams } from '../types';
import { cleanText, toIsoRange, type DateRangeValue } from '../utils/filterUtils';

interface SystemEventSearchValues {
  eventCategory?: string;
  eventName?: string;
  direction?: string;
  status?: string;
  keyword?: string;
  traceId?: string;
  range?: DateRangeValue;
}

const EMPTY_ROWS: SystemEventLogDto[] = [];

const EVENT_CATEGORY_COLORS: Record<string, string> = {
  BackgroundJob: 'blue',
  RecurringTask: 'cyan',
  IntegrationEvent: 'purple',
  RealtimePush: 'geekblue',
};

const DIRECTION_COLORS: Record<string, string> = {
  Executed: 'default',
  Published: 'green',
  Consumed: 'blue',
  Sent: 'cyan',
};

export const SystemEventLogsPage: React.FC = () => {
  const { t } = useI18n();
  const { formatDateTime } = useDisplayFormat();
  const copilot = useAgentCopilot();
  const [form] = Form.useForm<SystemEventSearchValues>();
  const [page, setPage] = useState(1);
  const [pageSize, setPageSize] = useState(20);
  const [filters, setFilters] = useState<Omit<SystemEventLogListParams, 'page' | 'pageSize'>>({});
  const [detail, setDetail] = useState<SystemEventLogDto | null>(null);
  const [corrTarget, setCorrTarget] = useState<CorrelationTarget | null>(null);

  useRegisterAgentContext(
    useMemo(
      () =>
        detail
          ? {
              moduleKey: 'logging',
              routePath: '/logging/system-events',
              entityType: 'SystemEventLog',
              entityId: detail.id,
              title: detail.eventName,
            }
          : {
              moduleKey: 'logging',
              routePath: '/logging/system-events',
              title: t('logging.systemEventsTitle'),
            },
      [detail, t],
    ),
  );

  const listParams = useMemo<SystemEventLogListParams>(
    () => ({ ...filters, page, pageSize }),
    [filters, page, pageSize],
  );

  const query = useQuery({
    queryKey: loggingKeys.systemEvents(listParams),
    queryFn: ({ signal }) => loggingApi.listSystemEvents(listParams, signal),
    placeholderData: keepPreviousData,
  });

  const handleSearch = (values: SystemEventSearchValues) => {
    const { fromUtc, toUtc } = toIsoRange(values.range);
    setPage(1);
    setFilters({
      eventCategory: values.eventCategory,
      eventName: cleanText(values.eventName),
      direction: values.direction,
      status: values.status,
      keyword: cleanText(values.keyword),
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

  const columns = useMemo<TableColumnsType<SystemEventLogDto>>(
    () => [
      {
        title: t('logging.colTime'),
        dataIndex: 'createdAtUtc',
        key: 'createdAtUtc',
        width: 176,
        render: (v: string) => formatDateTime(v),
      },
      {
        title: t('logging.colSystemEventCategory'),
        dataIndex: 'eventCategory',
        key: 'eventCategory',
        width: 145,
        render: (v: string) => {
          const key = `logging.sysEventCategory.${v}`;
          const label = t(key);
          return <Tag color={EVENT_CATEGORY_COLORS[v] ?? 'default'}>{label === key ? v : label}</Tag>;
        },
      },
      {
        title: t('logging.colSystemEventName'),
        dataIndex: 'eventName',
        key: 'eventName',
        width: 240,
        ellipsis: true,
        render: (v: string, row) => (
          <div>
            <Typography.Text code>{v}</Typography.Text>
            {row.target ? (
              <div>
                <Typography.Text type="secondary" style={{ fontSize: 12 }} ellipsis>
                  {row.target}
                </Typography.Text>
              </div>
            ) : null}
          </div>
        ),
      },
      {
        title: t('logging.colDirection'),
        dataIndex: 'direction',
        key: 'direction',
        width: 100,
        render: (v: string) => {
          const key = `logging.sysEventDirection.${v}`;
          const label = t(key);
          return <Tag color={DIRECTION_COLORS[v] ?? 'default'}>{label === key ? v : label}</Tag>;
        },
      },
      {
        title: t('logging.colResult'),
        dataIndex: 'status',
        key: 'status',
        width: 105,
        render: (v: string) => (
          <Tag color={v === 'Succeeded' ? 'green' : 'red'}>
            {v === 'Succeeded' ? t('logging.resultSuccess') : t('logging.resultFailed')}
          </Tag>
        ),
      },
      {
        title: t('logging.colDuration'),
        dataIndex: 'durationMs',
        key: 'durationMs',
        width: 96,
        render: (v: number | null) =>
          v !== null && v !== undefined ? t('logging.durationMs', { ms: v }) : '-',
      },
      {
        title: t('logging.colSummary'),
        dataIndex: 'summary',
        key: 'summary',
        width: 260,
        ellipsis: true,
        render: (v: string | null, row) => (
          <div>
            {v ? <Typography.Text ellipsis>{v}</Typography.Text> : '-'}
            {row.errorMessage ? (
              <div>
                <Typography.Text type="danger" style={{ fontSize: 12 }} ellipsis>
                  {row.errorCode ? `[${row.errorCode}] ` : ''}
                  {row.errorMessage}
                </Typography.Text>
              </div>
            ) : null}
          </div>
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
    <PageContainer
      title={t('logging.systemEventsTitle')}
      subTitle={t('logging.systemEventsSubtitle')}
      extra={
        copilot ? (
          <Button
            icon={<RobotOutlined />}
            onClick={() =>
              copilot.openCopilot({
                agentSlug: 'log-analyst',
                prompt: detail
                  ? t('logging.aiAnalyzeSystemEventItemPrompt', {
                      id: detail.id,
                      traceId: detail.traceId,
                      eventName: detail.eventName,
                    })
                  : t('logging.aiAnalyzeSystemEventsPrompt'),
                autoSend: true,
              })
            }
          >
            {t('logging.aiAnalyzeSystemEvents')}
          </Button>
        ) : null
      }
    >
      <div style={{ display: 'flex', flexDirection: 'column', gap: 16 }}>
        <SearchForm<SystemEventSearchValues>
          form={form}
          onSearch={handleSearch}
          onReset={handleReset}
          loading={query.isFetching}
          primaryFields={
            <>
              <Form.Item name="eventCategory" label={t('logging.colSystemEventCategory')}>
                <Select
                  allowClear
                  options={[
                    { label: t('logging.sysEventCategory.BackgroundJob'), value: 'BackgroundJob' },
                    { label: t('logging.sysEventCategory.RecurringTask'), value: 'RecurringTask' },
                    { label: t('logging.sysEventCategory.IntegrationEvent'), value: 'IntegrationEvent' },
                    { label: t('logging.sysEventCategory.RealtimePush'), value: 'RealtimePush' },
                  ]}
                />
              </Form.Item>
              <Form.Item name="eventName" label={t('logging.colSystemEventName')}>
                <Input allowClear />
              </Form.Item>
              <Form.Item name="status" label={t('logging.colResult')}>
                <Select
                  allowClear
                  options={[
                    { label: t('logging.resultSuccess'), value: 'Succeeded' },
                    { label: t('logging.resultFailed'), value: 'Failed' },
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
              <Form.Item name="direction" label={t('logging.colDirection')}>
                <Select
                  allowClear
                  options={[
                    { label: t('logging.sysEventDirection.Executed'), value: 'Executed' },
                    { label: t('logging.sysEventDirection.Published'), value: 'Published' },
                    { label: t('logging.sysEventDirection.Consumed'), value: 'Consumed' },
                    { label: t('logging.sysEventDirection.Sent'), value: 'Sent' },
                  ]}
                />
              </Form.Item>
              <Form.Item name="keyword" label={t('logging.colSummary')}>
                <Input allowClear />
              </Form.Item>
              <Form.Item name="range" label={t('logging.filterTimeRange')}>
                <DatePicker.RangePicker showTime style={{ width: '100%' }} />
              </Form.Item>
            </>
          }
        />

        <AdminTable<SystemEventLogDto>
          tableKey="logging-system-events"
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
        title={t('logging.systemEventsDetailTitle')}
        traceId={detail?.traceId}
        onClose={() => setDetail(null)}
        onCorrelate={setCorrTarget}
        fields={
          detail
            ? [
                { key: 'time', label: t('logging.colTime'), value: formatDateTime(detail.createdAtUtc) },
                { key: 'category', label: t('logging.colSystemEventCategory'), value: detail.eventCategory },
                { key: 'name', label: t('logging.colSystemEventName'), value: detail.eventName, span: 2 },
                { key: 'direction', label: t('logging.colDirection'), value: detail.direction },
                { key: 'status', label: t('logging.colResult'), value: detail.status },
                { key: 'duration', label: t('logging.colDuration'), value: detail.durationMs !== null && detail.durationMs !== undefined ? `${detail.durationMs} ms` : '-' },
                { key: 'target', label: t('logging.colTarget'), value: detail.target },
                { key: 'actor', label: t('logging.colActor'), value: detail.actorName },
                { key: 'ip', label: t('logging.colClientIp'), value: detail.clientIp },
                { key: 'errorCode', label: t('logging.colFailureCode'), value: detail.errorCode, span: 2 },
              ]
            : []
        }
        extra={
          detail ? (
            <Space direction="vertical" size={12} style={{ width: '100%' }}>
              {detail.summary ? (
                <Card size="small" title={t('logging.colSummary')}>
                  <JsonCodeBlock value={detail.summary} maxHeight={220} />
                </Card>
              ) : null}
              {detail.errorMessage ? (
                <Card size="small" title={t('logging.colMessage')}>
                  <JsonCodeBlock value={detail.errorMessage} maxHeight={220} />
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
