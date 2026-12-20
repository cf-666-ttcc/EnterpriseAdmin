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
  Statistic,
  Tag,
  Typography,
} from 'antd';
import {
  CheckCircleOutlined,
  CloseCircleOutlined,
  EyeOutlined,
  MailOutlined,
  NodeIndexOutlined,
  ReloadOutlined,
  StopOutlined,
} from '@ant-design/icons';
import { keepPreviousData, useQuery } from '@tanstack/react-query';
import type { Dayjs } from 'dayjs';
import { auditApi } from '../api';
import { structuredLogsKeys } from '../api/queryKeys';
import { TraceTimelineDrawer } from '../components/TraceTimelineDrawer';
import type { MessageLogDto } from '../types';
import { toUtcIso } from '../utils/logFormatters';
import { useDisplayFormat } from '@/app/providers/UserPreferencesContext';
import { useI18n } from '@/shared/i18n';
import { useResizableColumns } from '@/shared/hooks/useResizableColumns';

interface MessageSearchValues {
  channel?: string;
  category?: string;
  status?: string;
  recipientName?: string;
  traceId?: string;
  timeRange?: [Dayjs | string | null, Dayjs | string | null] | null;
}

const CHANNEL_COLORS: Record<string, string> = {
  InApp: 'blue',
  SignalR: 'cyan',
  Announcement: 'purple',
  Email: 'geekblue',
  Webhook: 'gold',
};

export const MessageLogsPage: React.FC = () => {
  const { t } = useI18n();
  const { formatDateTime } = useDisplayFormat();
  const [page, setPage] = useState(1);
  const [pageSize, setPageSize] = useState(20);
  const [filters, setFilters] = useState<{
    channel?: string;
    category?: string;
    status?: string;
    recipientName?: string;
    traceId?: string;
    fromUtc?: string;
    toUtc?: string;
  }>({});
  const [selected, setSelected] = useState<MessageLogDto | null>(null);
  const [activeTraceId, setActiveTraceId] = useState<string | null>(null);

  const listParams = useMemo(() => ({ page, pageSize, ...filters }), [page, pageSize, filters]);

  const summaryQuery = useQuery({
    queryKey: structuredLogsKeys.messagesSummary,
    queryFn: ({ signal }) => auditApi.getMessageLogSummary(signal),
  });

  const listQuery = useQuery({
    queryKey: structuredLogsKeys.messagesList(listParams),
    queryFn: ({ signal }) => auditApi.listMessageLogs(listParams, signal),
    placeholderData: keepPreviousData,
  });

  const statusMeta = useMemo<Record<string, { label: string; color: string }>>(
    () => ({
      Sent: { label: t('audit.logs.messageStatusSent'), color: 'success' },
      Failed: { label: t('audit.logs.messageStatusFailed'), color: 'error' },
      Withdrawn: { label: t('audit.logs.messageStatusWithdrawn'), color: 'warning' },
    }),
    [t],
  );

  const columns = useMemo<ProColumns<MessageLogDto>[]>(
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
        title: t('audit.logs.messageColChannel'),
        dataIndex: 'channel',
        key: 'channel',
        width: 120,
        valueType: 'select',
        valueEnum: {
          InApp: { text: 'InApp' },
          SignalR: { text: 'SignalR' },
          Announcement: { text: 'Announcement' },
          Email: { text: 'Email' },
          Webhook: { text: 'Webhook' },
        },
        fieldProps: { placeholder: t('audit.logs.messageChannelPlaceholder'), allowClear: true },
        render: (_, r) => <Tag color={CHANNEL_COLORS[r.channel] ?? 'default'}>{r.channel}</Tag>,
      },
      {
        title: t('audit.logs.messageColCategory'),
        dataIndex: 'category',
        key: 'category',
        width: 130,
        fieldProps: { placeholder: t('audit.logs.messageCategoryPlaceholder'), allowClear: true },
      },
      {
        title: t('audit.logs.messageColTitle'),
        dataIndex: 'title',
        key: 'title',
        width: 240,
        ellipsis: true,
        search: false,
      },
      {
        title: t('audit.logs.messageColRecipient'),
        dataIndex: 'recipientName',
        key: 'recipientName',
        width: 160,
        ellipsis: true,
        fieldProps: { placeholder: t('audit.logs.messageRecipientPlaceholder'), allowClear: true },
        render: (_, r) => r.recipientName || r.recipientTarget || '-',
      },
      {
        title: t('audit.logs.messageColStatus'),
        dataIndex: 'status',
        key: 'status',
        width: 110,
        valueType: 'select',
        valueEnum: {
          Sent: { text: t('audit.logs.messageStatusSent') },
          Failed: { text: t('audit.logs.messageStatusFailed') },
          Withdrawn: { text: t('audit.logs.messageStatusWithdrawn') },
        },
        fieldProps: { placeholder: t('audit.logs.messageStatusPlaceholder'), allowClear: true },
        render: (_, r) => {
          const meta = statusMeta[r.status] ?? { label: r.status, color: 'default' };
          return <Tag color={meta.color}>{meta.label}</Tag>;
        },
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
    [formatDateTime, statusMeta, t],
  );

  const { columns: resizableColumns, components: tableComponents } = useResizableColumns(columns, {
    tableKey: 'logs.messages',
  });

  const summary = summaryQuery.data;

  return (
    <PageContainer
      title={<h1>{t('audit.logs.messageTitle')}</h1>}
      content={t('audit.logs.messageSubtitle')}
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
                title={t('audit.logs.messageSummaryTotal24h')}
                value={summary?.total24h ?? 0}
                prefix={<MailOutlined />}
                loading={summaryQuery.isLoading}
              />
            </Card>
          </Col>
          <Col xs={24} sm={12} md={6}>
            <Card>
              <Statistic
                title={t('audit.logs.messageSummarySent')}
                value={summary?.sentCount ?? 0}
                prefix={<CheckCircleOutlined />}
                loading={summaryQuery.isLoading}
              />
            </Card>
          </Col>
          <Col xs={24} sm={12} md={6}>
            <Card>
              <Statistic
                title={t('audit.logs.messageSummaryFailed')}
                value={summary?.failedCount ?? 0}
                prefix={<CloseCircleOutlined />}
                loading={summaryQuery.isLoading}
              />
            </Card>
          </Col>
          <Col xs={24} sm={12} md={6}>
            <Card>
              <Statistic
                title={t('audit.logs.messageSummaryWithdrawn')}
                value={summary?.withdrawnCount ?? 0}
                prefix={<StopOutlined />}
                loading={summaryQuery.isLoading}
              />
            </Card>
          </Col>
        </Row>

        <ProTable<MessageLogDto, MessageSearchValues>
          headerTitle={t('audit.logs.messageTableTitle')}
          dateFormatter={false}
          search={{ labelWidth: 'auto', defaultCollapsed: false }}
          options={{ reload: () => void listQuery.refetch(), density: true, setting: true }}
          onSubmit={(values) => {
            const range = Array.isArray(values.timeRange) ? values.timeRange : null;
            setFilters({
              channel: values.channel || undefined,
              category: values.category?.trim() || undefined,
              status: values.status || undefined,
              recipientName: values.recipientName?.trim() || undefined,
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
          scroll={{ x: 1150 }}
          locale={{ emptyText: <Empty description={t('audit.logs.messageEmpty')} /> }}
          pagination={{
            current: page,
            pageSize,
            total: listQuery.data?.total ?? 0,
            showSizeChanger: true,
            pageSizeOptions: ['10', '20', '50', '100'],
            showTotal: (tot) => t('audit.logs.messageTotal', { total: tot }),
            onChange: (p, ps) => {
              setPage(p);
              setPageSize(ps);
            },
          }}
        />

        <Drawer
          title={t('audit.logs.messageDetailTitle')}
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
              <Descriptions.Item label={t('audit.logs.messageColStatus')}>
                <Tag color={statusMeta[selected.status]?.color ?? 'default'}>
                  {statusMeta[selected.status]?.label ?? selected.status}
                </Tag>
              </Descriptions.Item>
              <Descriptions.Item label={t('audit.logs.messageColChannel')}>
                <Tag color={CHANNEL_COLORS[selected.channel] ?? 'default'}>{selected.channel}</Tag>
              </Descriptions.Item>
              <Descriptions.Item label={t('audit.logs.messageColCategory')}>
                {selected.category}
              </Descriptions.Item>
              <Descriptions.Item label={t('audit.logs.messageColTitle')} span={2}>
                {selected.title}
              </Descriptions.Item>
              <Descriptions.Item label={t('audit.logs.messageColRecipient')} span={2}>
                {[selected.recipientName, selected.recipientTarget].filter(Boolean).join(' · ') || '-'}
              </Descriptions.Item>
              {selected.eventKey && (
                <Descriptions.Item label={t('audit.logs.messageColEventKey')} span={2}>
                  <Typography.Text code>{selected.eventKey}</Typography.Text>
                </Descriptions.Item>
              )}
              {(selected.referenceType || selected.referenceId) && (
                <Descriptions.Item label={t('audit.logs.messageColReference')} span={2}>
                  {[selected.referenceType, selected.referenceId].filter(Boolean).join(' #')}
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
          )}
        </Drawer>

        <TraceTimelineDrawer traceId={activeTraceId} onClose={() => setActiveTraceId(null)} />
      </div>
    </PageContainer>
  );
};

export default MessageLogsPage;
