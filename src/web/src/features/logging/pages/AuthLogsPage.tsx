import React, { useMemo, useState } from 'react';
import { PageContainer } from '@ant-design/pro-components/layout';
import {
  Button,
  DatePicker,
  Form,
  Input,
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
import { ClientEndpointCell, TraceLink } from '../components/LogBadges';
import { LogDetailDrawer } from '../components/LogDetailDrawer';
import { TraceCorrelationDrawer } from '../components/TraceCorrelationDrawer';
import type { AuthLogDto, AuthLogListParams, CorrelationTarget } from '../types';
import { cleanText, toIsoRange, type DateRangeValue } from '../utils/filterUtils';

interface AuthSearchValues {
  userName?: string;
  eventType?: string;
  isSuccess?: 'true' | 'false';
  clientIp?: string;
  traceId?: string;
  range?: DateRangeValue;
}

const EMPTY_ROWS: AuthLogDto[] = [];

export const AuthLogsPage: React.FC = () => {
  const { t } = useI18n();
  const { formatDateTime } = useDisplayFormat();
  const [form] = Form.useForm<AuthSearchValues>();
  const [page, setPage] = useState(1);
  const [pageSize, setPageSize] = useState(20);
  const [filters, setFilters] = useState<Omit<AuthLogListParams, 'page' | 'pageSize'>>({});
  const [detail, setDetail] = useState<AuthLogDto | null>(null);
  const [corrTarget, setCorrTarget] = useState<CorrelationTarget | null>(null);

  const listParams = useMemo<AuthLogListParams>(
    () => ({ ...filters, page, pageSize }),
    [filters, page, pageSize],
  );

  const query = useQuery({
    queryKey: loggingKeys.auth(listParams),
    queryFn: ({ signal }) => loggingApi.listAuth(listParams, signal),
    placeholderData: keepPreviousData,
  });

  const handleSearch = (values: AuthSearchValues) => {
    const { fromUtc, toUtc } = toIsoRange(values.range);
    setPage(1);
    setFilters({
      userName: cleanText(values.userName),
      eventType: values.eventType,
      isSuccess: values.isSuccess === undefined ? undefined : values.isSuccess === 'true',
      clientIp: cleanText(values.clientIp),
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

  const columns = useMemo<TableColumnsType<AuthLogDto>>(
    () => [
      {
        title: t('logging.colTime'),
        dataIndex: 'createdAtUtc',
        key: 'createdAtUtc',
        width: 176,
        render: (v: string) => formatDateTime(v),
      },
      {
        title: t('logging.colUser'),
        dataIndex: 'userName',
        key: 'userName',
        width: 160,
        render: (v: string, row) => (
          <div>
            <Typography.Text strong>{v}</Typography.Text>
            {row.displayName ? (
              <div>
                <Typography.Text type="secondary" style={{ fontSize: 12 }}>
                  {row.displayName}
                </Typography.Text>
              </div>
            ) : null}
          </div>
        ),
      },
      {
        title: t('logging.colEventType'),
        dataIndex: 'eventType',
        key: 'eventType',
        width: 150,
        render: (v: string) => <Tag color="purple">{v}</Tag>,
      },
      {
        title: t('logging.colResult'),
        dataIndex: 'isSuccess',
        key: 'isSuccess',
        width: 110,
        render: (ok: boolean, row) => (
          <Tag color={ok ? 'green' : 'red'}>
            {ok ? t('logging.resultSuccess') : row.failureCode || t('logging.resultFailed')}
          </Tag>
        ),
      },
      {
        title: t('logging.colReason'),
        dataIndex: 'reason',
        key: 'reason',
        width: 180,
        ellipsis: true,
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
    <PageContainer title={t('logging.authTitle')} subTitle={t('logging.authSubtitle')}>
      <div style={{ display: 'flex', flexDirection: 'column', gap: 16 }}>
        <SearchForm<AuthSearchValues>
          form={form}
          onSearch={handleSearch}
          onReset={handleReset}
          loading={query.isFetching}
          primaryFields={
            <>
              <Form.Item name="userName" label={t('logging.colUser')}>
                <Input allowClear />
              </Form.Item>
              <Form.Item name="eventType" label={t('logging.colEventType')}>
                <Select
                  allowClear
                  options={[
                    'Login',
                    'Logout',
                    'PasswordChanged',
                    'PasswordReset',
                    'SessionRevoked',
                    'AccountLocked',
                  ].map((v) => ({ label: v, value: v }))}
                />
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
              <Form.Item name="clientIp" label={t('logging.colClientIp')}>
                <Input allowClear />
              </Form.Item>
            </>
          }
          advancedFields={
            <>
              <Form.Item name="traceId" label={t('logging.colTraceId')}>
                <Input allowClear />
              </Form.Item>
              <Form.Item name="range" label={t('logging.filterTimeRange')}>
                <DatePicker.RangePicker showTime style={{ width: '100%' }} />
              </Form.Item>
            </>
          }
        />

        <AdminTable<AuthLogDto>
          tableKey="logging-auth"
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
        title={t('logging.authDetailTitle')}
        traceId={detail?.traceId}
        onClose={() => setDetail(null)}
        onCorrelate={setCorrTarget}
        fields={
          detail
            ? [
                { key: 'time', label: t('logging.colTime'), value: formatDateTime(detail.createdAtUtc) },
                { key: 'event', label: t('logging.colEventType'), value: detail.eventType },
                { key: 'user', label: t('logging.colUser'), value: `${detail.userName}${detail.displayName ? ` (${detail.displayName})` : ''}` },
                { key: 'result', label: t('logging.colResult'), value: detail.isSuccess ? t('logging.resultSuccess') : t('logging.resultFailed') },
                { key: 'failure', label: t('logging.colFailureCode'), value: detail.failureCode },
                { key: 'reason', label: t('logging.colReason'), value: detail.reason },
                { key: 'session', label: t('logging.filterSessionId'), value: detail.sessionId },
                { key: 'ip', label: t('logging.colClientIp'), value: `${detail.clientIp ?? '-'} ${detail.ipLocation ? `(${detail.ipLocation})` : ''}` },
                { key: 'device', label: t('logging.colDevice'), value: [detail.browser, detail.operatingSystem, detail.deviceType].filter(Boolean).join(' · ') || '-', span: 2 },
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
