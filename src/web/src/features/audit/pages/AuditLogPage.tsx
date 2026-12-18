import { PageContainer } from '@ant-design/pro-components/layout';
import { ProTable, type ProColumns } from '@ant-design/pro-components/table';
import type { ProFormInstance } from '@ant-design/pro-components/form';
import React, { useMemo, useRef, useState } from 'react';
import { Button, Empty, Tag } from 'antd';
import { EyeOutlined, ReloadOutlined } from '@ant-design/icons';
import { keepPreviousData, useQuery } from '@tanstack/react-query';
import { useSearchParams } from 'react-router-dom';
import dayjs, { type Dayjs } from 'dayjs';
import { auditApi } from '../api';
import { auditKeys } from '../api/queryKeys';
import { AuditDetailDrawer, type AuditDetailTarget } from '../components/AuditDetailDrawer';
import { isAuditReferenceType, type AuditEventDto } from '../types';
import { useDisplayFormat } from '@/app/providers/UserPreferencesContext';
import { useI18n } from '@/shared/i18n';
import { useResizableColumns } from '@/shared/hooks/useResizableColumns';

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

const GUID_REGEX = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;

function resolveUrlTarget(searchParams: URLSearchParams): AuditDetailTarget | null {
  const eventId = searchParams.get('eventId')?.trim();
  if (eventId) {
    return GUID_REGEX.test(eventId)
      ? { kind: 'event', eventId }
      : { kind: 'invalid' };
  }

  const refType = searchParams.get('refType')?.trim();
  const refId = searchParams.get('refId')?.trim();
  if (refType || refId) {
    if (!isAuditReferenceType(refType) || !refId || refId.length > 128) {
      return { kind: 'invalid' };
    }
    return { kind: 'lookup', refType, refId };
  }

  return null;
}

export const AuditLogPage: React.FC = () => {
  const { t } = useI18n();
  const { formatDateTime } = useDisplayFormat();
  const [searchParams, setSearchParams] = useSearchParams();
  const formRef = useRef<ProFormInstance<AuditSearchValues> | undefined>(undefined);
  const [page, setPage] = useState(1);
  const [pageSize, setPageSize] = useState(20);
  const [appliedFilters, setAppliedFilters] = useState<{
    action?: string;
    traceId?: string;
    fromUtc?: string;
    toUtc?: string;
  }>({});
  const [selectedEvent, setSelectedEvent] = useState<AuditDetailTarget | null>(null);

  const urlTarget = useMemo(() => resolveUrlTarget(searchParams), [searchParams]);
  const activeDetailTarget = selectedEvent ?? urlTarget;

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
    placeholderData: keepPreviousData,
  });

  const handleCloseDetail = () => {
    setSelectedEvent(null);
    if (searchParams.has('eventId') || searchParams.has('refType') || searchParams.has('refId')) {
      const next = new URLSearchParams(searchParams);
      next.delete('eventId');
      next.delete('refType');
      next.delete('refId');
      setSearchParams(next, { replace: true });
    }
  };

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
          <Button
            type="link"
            size="small"
            icon={<EyeOutlined />}
            onClick={() => setSelectedEvent({ kind: 'event', eventId: record.id, seed: record })}
          >
            {t('common.detail')}
          </Button>
        ),
      },
    ],
    [formatDateTime, t],
  );

  const { columns: resizableColumns, components: tableComponents } = useResizableColumns(columns, {
    tableKey: 'audit.logs',
  });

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
          columns={resizableColumns}
          components={tableComponents}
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

        <AuditDetailDrawer
          target={activeDetailTarget}
          onClose={handleCloseDetail}
          onSelectEventId={(eventId) => setSelectedEvent({ kind: 'event', eventId })}
        />
      </div>
    </PageContainer>
  );
};
