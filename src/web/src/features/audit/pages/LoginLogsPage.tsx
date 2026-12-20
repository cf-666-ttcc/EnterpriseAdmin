import { PageContainer } from '@ant-design/pro-components/layout';
import { ProTable, type ProColumns } from '@ant-design/pro-components/table';
import React, { useMemo, useState } from 'react';
import { Alert, Button, Card, Col, Empty, Row, Space, Statistic, Tag, Typography } from 'antd';
import {
  CheckCircleOutlined,
  CloseCircleOutlined,
  GlobalOutlined,
  LockOutlined,
  ReloadOutlined,
} from '@ant-design/icons';
import { keepPreviousData, useQuery } from '@tanstack/react-query';
import { Link } from 'react-router-dom';
import dayjs, { type Dayjs } from 'dayjs';
import { auditApi } from '../api';
import { loginLogsKeys } from '../api/queryKeys';
import { TraceTimelineDrawer } from '../components/TraceTimelineDrawer';
import type { LoginLogDto } from '../types';
import { useDisplayFormat } from '@/app/providers/UserPreferencesContext';
import { useI18n } from '@/shared/i18n';

interface LoginLogSearchValues {
  userName?: string;
  eventType?: string;
  clientIp?: string;
  timeRange?: [Dayjs | string | null, Dayjs | string | null] | null;
}

function toUtcIso(value: Dayjs | string | null | undefined): string | undefined {
  if (!value) return undefined;
  const parsed = dayjs.isDayjs(value) ? value : dayjs(value);
  return parsed.isValid() ? parsed.toISOString() : undefined;
}

export const LoginLogsPage: React.FC = () => {
  const { t } = useI18n();
  const { formatDateTime } = useDisplayFormat();
  const [page, setPage] = useState(1);
  const [pageSize, setPageSize] = useState(20);
  const [filters, setFilters] = useState<{
    userName?: string;
    eventType?: string;
    clientIp?: string;
    fromUtc?: string;
    toUtc?: string;
  }>({});
  const [activeTraceId, setActiveTraceId] = useState<string | null>(null);

  const listParams = useMemo(
    () => ({
      page,
      pageSize,
      ...filters,
    }),
    [filters, page, pageSize],
  );

  const summaryQuery = useQuery({
    queryKey: loginLogsKeys.summary,
    queryFn: ({ signal }) => auditApi.getLoginLogSummary(signal),
  });

  const logsQuery = useQuery({
    queryKey: loginLogsKeys.list(listParams),
    queryFn: ({ signal }) => auditApi.listLoginLogs(listParams, signal),
    placeholderData: keepPreviousData,
  });

  const eventMeta = useMemo<Record<string, { label: string; color: string }>>(
    () => ({
      LoginSuccess: { label: t('audit.loginEventSuccess'), color: 'success' },
      LoginFailure: { label: t('audit.loginEventFailure'), color: 'error' },
      AccountLocked: { label: t('audit.loginEventLocked'), color: 'volcano' },
      Logout: { label: t('audit.loginEventLogout'), color: 'default' },
      SessionRevoked: { label: t('audit.loginEventRevoked'), color: 'warning' },
    }),
    [t],
  );

  const columns = useMemo<ProColumns<LoginLogDto>[]>(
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
        title: t('audit.loginColUser'),
        dataIndex: 'userName',
        key: 'userName',
        width: 180,
        fieldProps: {
          placeholder: t('audit.loginUserPlaceholder'),
          allowClear: true,
        },
        render: (_, r) => (
          <Space orientation="vertical" size={0}>
            <Typography.Text strong>{r.displayName || r.userName}</Typography.Text>
            {r.displayName && (
              <Typography.Text type="secondary" style={{ fontSize: 12 }}>
                {r.userName}
              </Typography.Text>
            )}
          </Space>
        ),
      },
      {
        title: t('audit.loginColEventType'),
        dataIndex: 'eventType',
        key: 'eventType',
        width: 130,
        valueType: 'select',
        valueEnum: {
          LoginSuccess: { text: t('audit.loginEventSuccess') },
          LoginFailure: { text: t('audit.loginEventFailure') },
          AccountLocked: { text: t('audit.loginEventLocked') },
          Logout: { text: t('audit.loginEventLogout') },
          SessionRevoked: { text: t('audit.loginEventRevoked') },
        },
        fieldProps: {
          placeholder: t('audit.loginEventTypePlaceholder'),
          allowClear: true,
        },
        render: (_, r) => {
          const meta = eventMeta[r.eventType] ?? { label: r.eventType, color: 'default' };
          return <Tag color={meta.color}>{meta.label}</Tag>;
        },
      },
      {
        title: t('audit.loginColFailureCode'),
        dataIndex: 'failureCode',
        key: 'failureCode',
        width: 170,
        search: false,
        render: (_, r) => (r.failureCode ? <Tag>{r.failureCode}</Tag> : '-'),
      },
      {
        title: t('audit.loginColClientIp'),
        dataIndex: 'clientIp',
        key: 'clientIp',
        width: 140,
        fieldProps: {
          placeholder: t('audit.clientIpPlaceholder'),
          allowClear: true,
        },
        render: (_, r) => r.clientIp || '-',
      },
      {
        title: t('audit.loginColDevice'),
        key: 'device',
        width: 190,
        search: false,
        render: (_, r) => [r.browser, r.operatingSystem].filter(Boolean).join(' / ') || '-',
      },
      {
        title: t('audit.detailTraceId'),
        dataIndex: 'traceId',
        key: 'traceId',
        width: 180,
        search: false,
        ellipsis: true,
        render: (_, r) =>
          r.traceId ? (
            <Space size={6}>
              <Typography.Link onClick={() => setActiveTraceId(r.traceId!)}>
                {r.traceId}
              </Typography.Link>
              <Link to={`/audit?traceId=${encodeURIComponent(r.traceId)}`}>
                {t('audit.loginOpenAuditTrace')}
              </Link>
            </Space>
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
        fieldProps: {
          showTime: true,
          placeholder: [t('audit.rangeStart'), t('audit.rangeEnd')],
        },
      },
    ],
    [eventMeta, formatDateTime, t],
  );

  const summary = summaryQuery.data;
  const highFailureItems = useMemo(() => {
    if (!summary?.topFailedIps?.length) return '';
    return summary.topFailedIps
      .filter((x) => x.count >= 3)
      .map((x) => `${x.key} (${x.count})`)
      .join(', ');
  }, [summary]);

  return (
    <PageContainer
      title={<h1>{t('audit.loginLogsTitle')}</h1>}
      content={t('audit.loginLogsSubtitle')}
      extra={
        <Button
          icon={<ReloadOutlined />}
          loading={logsQuery.isFetching || summaryQuery.isFetching}
          onClick={() => {
            void logsQuery.refetch();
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
                title={t('audit.loginSummarySuccess24h')}
                value={summary?.successCount ?? 0}
                prefix={<CheckCircleOutlined />}
                loading={summaryQuery.isLoading}
              />
            </Card>
          </Col>
          <Col xs={24} sm={12} md={6}>
            <Card>
              <Statistic
                title={t('audit.loginSummaryFailure24h')}
                value={summary?.failureCount ?? 0}
                prefix={<CloseCircleOutlined />}
                loading={summaryQuery.isLoading}
              />
            </Card>
          </Col>
          <Col xs={24} sm={12} md={6}>
            <Card>
              <Statistic
                title={t('audit.loginSummaryLocked24h')}
                value={summary?.lockedCount ?? 0}
                prefix={<LockOutlined />}
                loading={summaryQuery.isLoading}
              />
            </Card>
          </Col>
          <Col xs={24} sm={12} md={6}>
            <Card>
              <Statistic
                title={t('audit.loginSummaryFailedIps24h')}
                value={summary?.uniqueFailedIpCount ?? 0}
                prefix={<GlobalOutlined />}
                loading={summaryQuery.isLoading}
              />
            </Card>
          </Col>
        </Row>

        {highFailureItems && (
          <Alert
            type="warning"
            showIcon
            title={t('audit.loginAlertHighFailures', { items: highFailureItems })}
          />
        )}

        <ProTable<LoginLogDto, LoginLogSearchValues>
          headerTitle={t('audit.loginLogsTableTitle')}
          dateFormatter={false}
          search={{ labelWidth: 'auto', defaultCollapsed: false }}
          options={{
            reload: () => void logsQuery.refetch(),
            density: true,
            setting: true,
          }}
          onSubmit={(values) => {
            const range = Array.isArray(values.timeRange) ? values.timeRange : null;
            setFilters({
              userName: values.userName?.trim() || undefined,
              eventType: values.eventType || undefined,
              clientIp: values.clientIp?.trim() || undefined,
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
          columns={columns}
          dataSource={logsQuery.data?.items ?? []}
          loading={logsQuery.isLoading || logsQuery.isFetching}
          scroll={{ x: 1100 }}
          locale={{ emptyText: <Empty description={t('audit.loginLogsEmpty')} /> }}
          pagination={{
            current: page,
            pageSize,
            total: logsQuery.data?.total ?? 0,
            showSizeChanger: true,
            pageSizeOptions: ['10', '20', '50', '100'],
            showTotal: (tot) => t('audit.loginLogsTotal', { total: tot }),
            onChange: (p, ps) => {
              setPage(p);
              setPageSize(ps);
            },
          }}
        />
        <TraceTimelineDrawer traceId={activeTraceId} onClose={() => setActiveTraceId(null)} />
      </div>
    </PageContainer>
  );
};

export default LoginLogsPage;
