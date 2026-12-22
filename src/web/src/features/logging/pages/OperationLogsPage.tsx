import React, { useMemo, useState } from 'react';
import { PageContainer } from '@ant-design/pro-components/layout';
import {
  App as AntdApp,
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
import { DownloadOutlined, RobotOutlined } from '@ant-design/icons';
import { keepPreviousData, useMutation, useQuery } from '@tanstack/react-query';
import { Link } from 'react-router-dom';
import { useAuthAccess } from '@/app/providers/AuthContext';
import { useDisplayFormat } from '@/app/providers/UserPreferencesContext';
import { useAgentCopilot, useRegisterAgentContext } from '@/shared/agent/context';
import { AdminTable } from '@/shared/components/AdminTable';
import { SearchForm } from '@/shared/components/SearchForm';
import { useI18n } from '@/shared/i18n';
import { loggingApi } from '../api';
import { loggingKeys } from '../api/queryKeys';
import {
  ClientEndpointCell,
  HttpMethodTag,
  HttpStatusTag,
  JsonCodeBlock,
  TraceLink,
} from '../components/LogBadges';
import { resolveOperationTitle } from '../utils/operationTitle';
import { LogDetailDrawer } from '../components/LogDetailDrawer';
import { TraceCorrelationDrawer } from '../components/TraceCorrelationDrawer';
import type { CorrelationTarget, OperationLogDto, OperationLogListParams } from '../types';
import { cleanText, toIsoRange, type DateRangeValue } from '../utils/filterUtils';

interface OperationSearchValues {
  traceId?: string;
  action?: string;
  moduleKey?: string;
  resourceType?: string;
  outcome?: string;
  actorName?: string;
  clientIp?: string;
  range?: DateRangeValue;
}

const EMPTY_ROWS: OperationLogDto[] = [];

export const OperationLogsPage: React.FC = () => {
  const { t } = useI18n();
  const { notification } = AntdApp.useApp();
  const { hasPermission, hasButton } = useAuthAccess();
  const { formatDateTime } = useDisplayFormat();
  const copilot = useAgentCopilot();
  const [form] = Form.useForm<OperationSearchValues>();
  const [page, setPage] = useState(1);
  const [pageSize, setPageSize] = useState(20);
  const [filters, setFilters] = useState<Omit<OperationLogListParams, 'page' | 'pageSize'>>({});
  const [detail, setDetail] = useState<OperationLogDto | null>(null);
  const [corrTarget, setCorrTarget] = useState<CorrelationTarget | null>(null);

  useRegisterAgentContext(
    useMemo(
      () =>
        detail
          ? {
              moduleKey: 'logging',
              routePath: '/logging/operations',
              entityType: 'OperationLog',
              entityId: detail.id,
              title: resolveOperationTitle(t, detail.titleKey, detail.localizedTitle),
            }
          : {
              moduleKey: 'logging',
              routePath: '/logging/operations',
              title: t('logging.operationsTitle'),
            },
      [detail, t],
    ),
  );

  const canExport = hasPermission('logging.export') && hasButton('btn.logging.operations.export');

  const listParams = useMemo<OperationLogListParams>(
    () => ({ ...filters, page, pageSize }),
    [filters, page, pageSize],
  );

  const query = useQuery({
    queryKey: loggingKeys.operations(listParams),
    queryFn: ({ signal }) => loggingApi.listOperations(listParams, signal),
    placeholderData: keepPreviousData,
  });

  const exportMutation = useMutation({
    mutationFn: () =>
      loggingApi.exportOperations({
        action: filters.action ?? null,
        moduleKey: filters.moduleKey ?? null,
        traceId: filters.traceId ?? null,
        actorId: filters.actorId ?? null,
        actorName: filters.actorName ?? null,
        resourceType: filters.resourceType ?? null,
        resourceId: filters.resourceId ?? null,
        outcome: filters.outcome ?? null,
        clientIp: filters.clientIp ?? null,
        fromUtc: filters.fromUtc ?? null,
        toUtc: filters.toUtc ?? null,
      }),
    onSuccess: () => {
      notification.success({
        title: t('logging.exportCsv'),
        description: (
          <Space direction="vertical" size={4}>
            <span>{t('logging.exportEnqueued')}</span>
            <Link to="/jobs">{t('logging.exportOpenJobs')}</Link>
          </Space>
        ),
      });
    },
  });

  const handleSearch = (values: OperationSearchValues) => {
    const { fromUtc, toUtc } = toIsoRange(values.range);
    setPage(1);
    setFilters({
      traceId: cleanText(values.traceId),
      action: cleanText(values.action),
      moduleKey: cleanText(values.moduleKey),
      resourceType: cleanText(values.resourceType),
      outcome: values.outcome,
      actorName: cleanText(values.actorName),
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

  const columns = useMemo<TableColumnsType<OperationLogDto>>(
    () => [
      {
        title: t('logging.colTime'),
        dataIndex: 'createdAtUtc',
        key: 'createdAtUtc',
        width: 176,
        render: (v: string) => formatDateTime(v),
      },
      {
        title: t('logging.colLocalizedTitle'),
        dataIndex: 'localizedTitle',
        key: 'localizedTitle',
        width: 220,
        render: (v: string, row) => (
          <div>
            <Typography.Text strong>
              {resolveOperationTitle(t, row.titleKey, v)}
            </Typography.Text>
            <div>
              <Typography.Text type="secondary" style={{ fontSize: 12 }}>
                {row.moduleKey} · {row.action}
              </Typography.Text>
            </div>
          </div>
        ),
      },
      {
        title: t('logging.colResource'),
        key: 'resource',
        width: 170,
        render: (_, row) => (
          <span>
            {row.resourceType}
            {row.resourceId ? (
              <Typography.Text type="secondary" style={{ marginLeft: 4, fontSize: 12 }}>
                #{row.resourceId.slice(0, 8)}
              </Typography.Text>
            ) : null}
          </span>
        ),
      },
      {
        title: t('logging.colOutcome'),
        dataIndex: 'outcome',
        key: 'outcome',
        width: 125,
        render: (v: string, row) => {
          const isSuccess = v === 'Success' || v === 'Succeeded';
          const isDenied = v === 'Denied';
          return (
            <Space size={4}>
              <Tag color={isSuccess ? 'green' : isDenied ? 'orange' : 'red'}>
                {isSuccess
                  ? t('logging.outcomeSucceeded')
                  : isDenied
                    ? t('logging.outcomeDenied')
                    : t('logging.outcomeFailed')}
              </Tag>
              <HttpStatusTag statusCode={row.statusCode} />
            </Space>
          );
        },
      },
      {
        title: t('logging.colDuration'),
        dataIndex: 'durationMs',
        key: 'durationMs',
        width: 96,
        render: (v: number) => t('logging.durationMs', { ms: v }),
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
        width: 240,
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
    <PageContainer
      title={t('logging.operationsTitle')}
      subTitle={t('logging.operationsSubtitle')}
      extra={
        copilot ? (
          <Button
            icon={<RobotOutlined />}
            onClick={() =>
              copilot.openCopilot({
                agentSlug: 'log-analyst',
                prompt: detail
                  ? t('logging.aiAnalyzeOperationItemPrompt', {
                      id: detail.id,
                      traceId: detail.traceId,
                      action: detail.action,
                    })
                  : t('logging.aiLogHealthTriagePrompt'),
                autoSend: true,
              })
            }
          >
            {t('logging.aiLogHealthTriage')}
          </Button>
        ) : null
      }
    >
      <div style={{ display: 'flex', flexDirection: 'column', gap: 16 }}>
        <SearchForm<OperationSearchValues>
          form={form}
          onSearch={handleSearch}
          onReset={handleReset}
          loading={query.isFetching}
          primaryFields={
            <>
              <Form.Item name="action" label={t('logging.colAction')}>
                <Input allowClear />
              </Form.Item>
              <Form.Item name="moduleKey" label={t('logging.colModule')}>
                <Input allowClear />
              </Form.Item>
              <Form.Item name="outcome" label={t('logging.colOutcome')}>
                <Select
                  allowClear
                  options={[
                    { label: t('logging.outcomeSucceeded'), value: 'Success' },
                    { label: t('logging.outcomeDenied'), value: 'Denied' },
                    { label: t('logging.outcomeFailed'), value: 'Failure' },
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
              <Form.Item name="resourceType" label={t('logging.colResource')}>
                <Input allowClear />
              </Form.Item>
              <Form.Item name="actorName" label={t('logging.colActor')}>
                <Input allowClear />
              </Form.Item>
              <Form.Item name="clientIp" label={t('logging.colClientIp')}>
                <Input allowClear />
              </Form.Item>
              <Form.Item name="range" label={t('logging.filterTimeRange')}>
                <DatePicker.RangePicker showTime style={{ width: '100%' }} />
              </Form.Item>
            </>
          }
        />

        <AdminTable<OperationLogDto>
          tableKey="logging-operations"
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
          scrollX={1420}
          toolbarExtra={
            canExport ? (
              <Button
                icon={<DownloadOutlined />}
                loading={exportMutation.isPending}
                onClick={() => exportMutation.mutate()}
              >
                {t('logging.exportCsv')}
              </Button>
            ) : null
          }
        />
      </div>

      <LogDetailDrawer
        open={Boolean(detail)}
        title={
          detail
            ? resolveOperationTitle(t, detail.titleKey, detail.localizedTitle)
            : t('logging.operationsDetailTitle')
        }
        traceId={detail?.traceId}
        onClose={() => setDetail(null)}
        onCorrelate={setCorrTarget}
        fields={
          detail
            ? [
                { key: 'time', label: t('logging.colTime'), value: formatDateTime(detail.createdAtUtc) },
                { key: 'outcome', label: t('logging.colOutcome'), value: `${detail.outcome} (${detail.statusCode})` },
                { key: 'action', label: t('logging.colAction'), value: detail.action },
                { key: 'titleKey', label: t('logging.colTitleKey'), value: detail.titleKey },
                { key: 'module', label: t('logging.colModule'), value: detail.moduleKey },
                { key: 'resource', label: t('logging.colResource'), value: `${detail.resourceType}${detail.resourceId ? ` / ${detail.resourceId}` : ''}` },
                { key: 'http', label: t('logging.colHttpRequest'), value: <><HttpMethodTag method={detail.httpMethod} /> {detail.requestPath}</>, span: 2 },
                { key: 'duration', label: t('logging.colDuration'), value: `${detail.durationMs} ms` },
                { key: 'failure', label: t('logging.colFailureCode'), value: detail.failureCode },
                { key: 'actor', label: t('logging.colActor'), value: detail.actorName },
                { key: 'ip', label: t('logging.colClientIp'), value: `${detail.clientIp ?? '-'} ${detail.ipLocation ? `(${detail.ipLocation})` : ''}` },
                { key: 'device', label: t('logging.colDevice'), value: [detail.browser, detail.operatingSystem, detail.deviceType].filter(Boolean).join(' · ') || '-', span: 2 },
              ]
            : []
        }
        extra={
          detail?.requestSummary ? (
            <Card size="small" title={t('logging.colRequestSummary')}>
              <JsonCodeBlock value={detail.requestSummary} />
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
