import { PageContainer } from '@ant-design/pro-components/layout';
import { ProDescriptions } from '@ant-design/pro-components/descriptions';
import { ProTable, type ProColumns } from '@ant-design/pro-components/table';
import type { ProFormInstance } from '@ant-design/pro-components/form';
import React, { useMemo, useRef, useState } from 'react';
import {
  Alert,
  Button,
  Drawer,
  Empty,
  Tag,
} from 'antd';
import { EyeOutlined, ReloadOutlined } from '@ant-design/icons';
import { useQuery } from '@tanstack/react-query';
import dayjs, { type Dayjs } from 'dayjs';
import { auditApi } from './api';
import type { AuditEventDto } from './types';
import { useDisplayFormat } from '@/app/UserPreferencesContext';
import { formatApiErrorDescription } from '@/shared/formErrors';
import { useI18n } from '@/shared/i18n';
import { auditKeys } from './queryKeys';

interface AuditSearchValues {
  action?: string;
  traceId?: string;
  timeRange?: [Dayjs | string | null, Dayjs | string | null] | null;
}

function toUtcIso(value: Dayjs | string | null | undefined): string | undefined {
  if (!value) return undefined;
  const parsed = dayjs.isDayjs(value) ? value : dayjs(value);
  return parsed.isValid() ? parsed.toISOString() : undefined;
}

export const AuditLogPage: React.FC = () => {
  const { t } = useI18n();
  const { formatDateTime } = useDisplayFormat();
  const formRef = useRef<ProFormInstance<AuditSearchValues> | undefined>(undefined);
  const [page, setPage] = useState(1);
  const [pageSize, setPageSize] = useState(20);
  const [appliedFilters, setAppliedFilters] = useState<{
    action?: string;
    traceId?: string;
    fromUtc?: string;
    toUtc?: string;
  }>({});
  const [selectedEvent, setSelectedEvent] = useState<AuditEventDto | null>(null);

  const auditParams = useMemo(
    () => ({
      page,
      pageSize,
      action: appliedFilters.action,
      traceId: appliedFilters.traceId,
      fromUtc: appliedFilters.fromUtc,
      toUtc: appliedFilters.toUtc,
    }),
    [page, pageSize, appliedFilters],
  );

  const query = useQuery({
    queryKey: auditKeys.list(auditParams),
    queryFn: ({ signal }) => auditApi.list(auditParams, signal),
  });

  const columns = useMemo<ProColumns<AuditEventDto>[]>(
    () => [
      {
        title: t('audit.colTime'),
        dataIndex: 'createdAtUtc',
        key: 'createdAtUtc',
        width: 180,
        search: false,
        render: (_, record) => formatDateTime(record.createdAtUtc),
      },
      {
        title: t('audit.colActor'),
        dataIndex: 'actorName',
        key: 'actorName',
        width: 130,
        search: false,
        render: (_, record) => record.actorName || t('audit.actorSystem'),
      },
      {
        title: t('audit.colAction'),
        dataIndex: 'action',
        key: 'action',
        width: 180,
        fieldProps: {
          placeholder: t('audit.actionPlaceholder'),
          allowClear: true,
        },
      },
      {
        title: t('audit.colResource'),
        key: 'resource',
        width: 180,
        search: false,
        render: (_, r) => `${r.resourceType}${r.resourceId ? ` #${r.resourceId.slice(0, 8)}` : ''}`,
      },
      {
        title: t('audit.colOutcome'),
        dataIndex: 'outcome',
        key: 'outcome',
        width: 100,
        search: false,
        render: (_, { outcome: res }) => (
          <Tag color={res === 'Success' || res === 'Succeeded' ? 'success' : 'error'}>{res}</Tag>
        ),
      },
      {
        title: 'TraceId',
        dataIndex: 'traceId',
        key: 'traceId',
        ellipsis: true,
        fieldProps: {
          placeholder: t('audit.tracePlaceholder'),
          allowClear: true,
        },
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
      {
        title: t('common.actions'),
        key: 'actions',
        width: 90,
        fixed: 'right',
        search: false,
        render: (_, record) => (
          <Button type="link" size="small" icon={<EyeOutlined />} onClick={() => setSelectedEvent(record)}>
            {t('common.detail')}
          </Button>
        ),
      },
    ],
    [formatDateTime, t],
  );

  return (
    <PageContainer
      title={<h1>{t('audit.title')}</h1>}
      content={t('audit.subtitle')}
      extra={
        <Button icon={<ReloadOutlined />} onClick={() => void query.refetch()} loading={query.isFetching}>
          {t('common.refresh')}
        </Button>
      }
    >
      <div className="page-stack">
        {query.isError && (
          <Alert
            type="error"
            showIcon
            title={t('audit.loadError')}
            description={formatApiErrorDescription(query.error)}
            action={
              <Button size="small" onClick={() => void query.refetch()}>
                {t('common.retry')}
              </Button>
            }
          />
        )}

        <ProTable<AuditEventDto, AuditSearchValues>
          headerTitle={t('audit.tableTitle')}
          formRef={formRef}
          dateFormatter={false}
          search={{
            labelWidth: 'auto',
            defaultCollapsed: false,
          }}
          options={{
            reload: () => void query.refetch(),
            density: true,
            setting: true,
          }}
          onSubmit={(values) => {
            const nextAction = typeof values.action === 'string' ? values.action.trim() : '';
            const nextTraceId = typeof values.traceId === 'string' ? values.traceId.trim() : '';
            const range = Array.isArray(values.timeRange) ? values.timeRange : null;
            setAppliedFilters({
              action: nextAction || undefined,
              traceId: nextTraceId || undefined,
              fromUtc: toUtcIso(range?.[0]),
              toUtc: toUtcIso(range?.[1]),
            });
            setPage(1);
          }}
          onReset={() => {
            setAppliedFilters({});
            setPage(1);
          }}
          rowKey="id"
          columns={columns}
          dataSource={query.data?.items ?? []}
          loading={query.isLoading || query.isFetching}
          scroll={{ x: 1000 }}
          locale={{ emptyText: <Empty description={t('audit.empty')} /> }}
          pagination={{
            current: page,
            pageSize,
            total: query.data?.total ?? 0,
            showSizeChanger: true,
            pageSizeOptions: ['10', '20', '50', '100'],
            showTotal: (tot) => t('audit.total', { total: tot }),
            onChange: (p, ps) => {
              setPage(p);
              setPageSize(ps);
            },
          }}
        />

        <Drawer
          title={t('audit.detailTitle')}
          size={600}
          open={Boolean(selectedEvent)}
          onClose={() => setSelectedEvent(null)}
        >
          {selectedEvent && (
            <ProDescriptions
              dataSource={selectedEvent}
              bordered
              column={1}
              size="small"
              columns={[
                { title: t('audit.detailId'), dataIndex: 'id' },
                { title: t('audit.colTime'), render: () => formatDateTime(selectedEvent.createdAtUtc) },
                { title: t('audit.detailRawUtc'), dataIndex: 'createdAtUtc' },
                {
                  title: t('audit.colActor'),
                  render: () => <>{selectedEvent.actorName || t('audit.actorSystemShort')} ({selectedEvent.actorId || '-'})</>,
                },
                { title: t('audit.colAction'), dataIndex: 'action' },
                { title: t('audit.detailResourceType'), dataIndex: 'resourceType' },
                { title: t('audit.detailResourceId'), dataIndex: 'resourceId' },
                { title: t('audit.colOutcome'), dataIndex: 'outcome' },
                { title: 'TraceId', dataIndex: 'traceId' },
                {
                  title: t('audit.detailMetadata'),
                  render: () => (
                    <pre style={{ margin: 0, whiteSpace: 'pre-wrap', wordBreak: 'break-all' }}>
                      {selectedEvent.metadataJson || '{}'}
                    </pre>
                  ),
                },
              ]}
            />
          )}
        </Drawer>
      </div>
    </PageContainer>
  );
};
