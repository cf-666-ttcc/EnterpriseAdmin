import { PageContainer } from '@ant-design/pro-components/layout';
import { ProTable, type ProColumns } from '@ant-design/pro-components/table';
import React, { useMemo, useState } from 'react';
import { Button, Descriptions, Drawer, Empty, Space, Tag, Typography } from 'antd';
import { EyeOutlined, NodeIndexOutlined, ReloadOutlined } from '@ant-design/icons';
import { keepPreviousData, useQuery } from '@tanstack/react-query';
import type { Dayjs } from 'dayjs';
import { auditApi } from '../api';
import { structuredLogsKeys } from '../api/queryKeys';
import { TraceTimelineDrawer } from '../components/TraceTimelineDrawer';
import type { DataDiffLogDto } from '../types';
import { toUtcIso } from '../utils/logFormatters';
import { useDisplayFormat } from '@/app/providers/UserPreferencesContext';
import { ChangeDiff, type ChangeDiffItem } from '@/shared/components/ChangeDiff';
import { useI18n } from '@/shared/i18n';
import { useResizableColumns } from '@/shared/hooks/useResizableColumns';

interface DiffSearchValues {
  entityType?: string;
  entityId?: string;
  operation?: string;
  actorName?: string;
  traceId?: string;
  timeRange?: [Dayjs | string | null, Dayjs | string | null] | null;
}

interface RawDiffEntry {
  field?: string;
  Field?: string;
  before?: string | null;
  Before?: string | null;
  after?: string | null;
  After?: string | null;
}

function parseDiffItems(changesJson: string | null | undefined): ChangeDiffItem[] {
  if (!changesJson) return [];
  try {
    const parsed = JSON.parse(changesJson);
    if (!Array.isArray(parsed)) return [];
    return (parsed as RawDiffEntry[]).map((item, idx) => {
      const key = item.field ?? item.Field ?? `field_${idx}`;
      return {
        key,
        label: key,
        before: item.before ?? item.Before ?? null,
        after: item.after ?? item.After ?? null,
      };
    });
  } catch {
    return [];
  }
}

export const DiffLogsPage: React.FC = () => {
  const { t } = useI18n();
  const { formatDateTime } = useDisplayFormat();
  const [page, setPage] = useState(1);
  const [pageSize, setPageSize] = useState(20);
  const [filters, setFilters] = useState<{
    entityType?: string;
    entityId?: string;
    operation?: string;
    actorName?: string;
    traceId?: string;
    fromUtc?: string;
    toUtc?: string;
  }>({});
  const [selectedId, setSelectedId] = useState<string | null>(null);
  const [selectedSeed, setSelectedSeed] = useState<DataDiffLogDto | null>(null);
  const [activeTraceId, setActiveTraceId] = useState<string | null>(null);

  const listParams = useMemo(() => ({ page, pageSize, ...filters }), [page, pageSize, filters]);

  const listQuery = useQuery({
    queryKey: structuredLogsKeys.diffsList(listParams),
    queryFn: ({ signal }) => auditApi.listDiffLogs(listParams, signal),
    placeholderData: keepPreviousData,
  });

  const detailQuery = useQuery({
    queryKey: structuredLogsKeys.diffDetail(selectedId),
    queryFn: ({ signal }) => auditApi.getDiffLogDetail(selectedId!, signal),
    enabled: Boolean(selectedId),
  });

  const activeDetail = detailQuery.data ?? selectedSeed;
  const diffItems = useMemo(() => parseDiffItems(activeDetail?.changesJson), [activeDetail?.changesJson]);

  const operationMeta = useMemo<Record<string, { label: string; color: string }>>(
    () => ({
      Insert: { label: t('audit.logs.diffOpCreate'), color: 'success' },
      Update: { label: t('audit.logs.diffOpUpdate'), color: 'processing' },
      Delete: { label: t('audit.logs.diffOpDelete'), color: 'error' },
    }),
    [t],
  );

  const columns = useMemo<ProColumns<DataDiffLogDto>[]>(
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
        title: t('audit.logs.diffColEntityType'),
        dataIndex: 'entityType',
        key: 'entityType',
        width: 160,
        fieldProps: { placeholder: t('audit.logs.diffEntityTypePlaceholder'), allowClear: true },
        render: (_, r) => <Typography.Text strong>{r.entityType}</Typography.Text>,
      },
      {
        title: t('audit.logs.diffColTableName'),
        dataIndex: 'tableName',
        key: 'tableName',
        width: 150,
        search: false,
        render: (_, r) => <Typography.Text code>{r.tableName}</Typography.Text>,
      },
      {
        title: t('audit.logs.diffColEntityId'),
        dataIndex: 'entityId',
        key: 'entityId',
        width: 180,
        ellipsis: true,
        fieldProps: { placeholder: t('audit.logs.diffEntityIdPlaceholder'), allowClear: true },
        render: (_, r) => <Typography.Text code>{r.entityId}</Typography.Text>,
      },
      {
        title: t('audit.logs.diffColOperation'),
        dataIndex: 'operation',
        key: 'operation',
        width: 100,
        valueType: 'select',
        valueEnum: {
          Insert: { text: t('audit.logs.diffOpCreate') },
          Update: { text: t('audit.logs.diffOpUpdate') },
          Delete: { text: t('audit.logs.diffOpDelete') },
        },
        fieldProps: { placeholder: t('audit.logs.diffOperationPlaceholder'), allowClear: true },
        render: (_, r) => {
          const meta = operationMeta[r.operation] ?? { label: r.operation, color: 'default' };
          return <Tag color={meta.color}>{meta.label}</Tag>;
        },
      },
      {
        title: t('audit.logs.diffColChangedFields'),
        dataIndex: 'changedFieldCount',
        key: 'changedFieldCount',
        width: 110,
        search: false,
        render: (_, r) => <Tag>{r.changedFieldCount}</Tag>,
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
    [formatDateTime, operationMeta, t],
  );

  const { columns: resizableColumns, components: tableComponents } = useResizableColumns(columns, {
    tableKey: 'logs.diffs',
  });

  return (
    <PageContainer
      title={<h1>{t('audit.logs.diffTitle')}</h1>}
      content={t('audit.logs.diffSubtitle')}
      extra={
        <Button icon={<ReloadOutlined />} loading={listQuery.isFetching} onClick={() => void listQuery.refetch()}>
          {t('common.refresh')}
        </Button>
      }
    >
      <div className="page-stack">
        <ProTable<DataDiffLogDto, DiffSearchValues>
          headerTitle={t('audit.logs.diffTableTitle')}
          dateFormatter={false}
          search={{ labelWidth: 'auto', defaultCollapsed: false }}
          options={{ reload: () => void listQuery.refetch(), density: true, setting: true }}
          onSubmit={(values) => {
            const range = Array.isArray(values.timeRange) ? values.timeRange : null;
            setFilters({
              entityType: values.entityType?.trim() || undefined,
              entityId: values.entityId?.trim() || undefined,
              operation: values.operation || undefined,
              actorName: values.actorName?.trim() || undefined,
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
          locale={{ emptyText: <Empty description={t('audit.logs.diffEmpty')} /> }}
          pagination={{
            current: page,
            pageSize,
            total: listQuery.data?.total ?? 0,
            showSizeChanger: true,
            pageSizeOptions: ['10', '20', '50', '100'],
            showTotal: (tot) => t('audit.logs.diffTotal', { total: tot }),
            onChange: (p, ps) => {
              setPage(p);
              setPageSize(ps);
            },
          }}
        />

        <Drawer
          title={t('audit.logs.diffDetailTitle')}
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
                <Descriptions.Item label={t('audit.logs.diffColOperation')}>
                  <Tag color={operationMeta[activeDetail.operation]?.color ?? 'default'}>
                    {operationMeta[activeDetail.operation]?.label ?? activeDetail.operation}
                  </Tag>
                </Descriptions.Item>
                <Descriptions.Item label={t('audit.logs.diffColEntityType')}>
                  {activeDetail.entityType}
                </Descriptions.Item>
                <Descriptions.Item label={t('audit.logs.diffColTableName')}>
                  <Typography.Text code>{activeDetail.tableName}</Typography.Text>
                </Descriptions.Item>
                <Descriptions.Item label={t('audit.logs.diffColEntityId')} span={2}>
                  <Typography.Text code copyable>
                    {activeDetail.entityId}
                  </Typography.Text>
                </Descriptions.Item>
                <Descriptions.Item label={t('audit.colActor')}>
                  {activeDetail.actorName || t('audit.actorSystem')}
                </Descriptions.Item>
                <Descriptions.Item label={t('audit.colClientIp')}>
                  {activeDetail.clientIp || '-'}
                </Descriptions.Item>
                <Descriptions.Item label={t('audit.detailTraceId')} span={2}>
                  <Typography.Text code copyable>
                    {activeDetail.traceId}
                  </Typography.Text>
                </Descriptions.Item>
              </Descriptions>

              <div>
                <Typography.Title level={5}>{t('audit.logs.diffFieldsSection')}</Typography.Title>
                <ChangeDiff items={diffItems} />
              </div>
            </Space>
          )}
        </Drawer>

        <TraceTimelineDrawer traceId={activeTraceId} onClose={() => setActiveTraceId(null)} />
      </div>
    </PageContainer>
  );
};

export default DiffLogsPage;
