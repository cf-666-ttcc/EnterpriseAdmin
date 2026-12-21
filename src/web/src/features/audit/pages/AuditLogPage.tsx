import { PageContainer } from '@ant-design/pro-components/layout';
import { ProTable, type ProColumns } from '@ant-design/pro-components/table';
import type { ProFormInstance } from '@ant-design/pro-components/form';
import React, { useEffect, useMemo, useRef, useState } from 'react';
import { Alert, App as AntdApp, Button, Empty, Space, Tag, Typography } from 'antd';
import { DownloadOutlined, EyeOutlined, ReloadOutlined } from '@ant-design/icons';
import { keepPreviousData, useMutation, useQuery } from '@tanstack/react-query';
import { Link, useSearchParams } from 'react-router-dom';
import dayjs, { type Dayjs } from 'dayjs';
import { auditApi } from '../api';
import { auditKeys } from '../api/queryKeys';
import { AuditDetailDrawer, type AuditDetailTarget } from '../components/AuditDetailDrawer';
import { TraceTimelineDrawer } from '../components/TraceTimelineDrawer';
import { isAuditReferenceType, type AuditEventDto } from '../types';
import { useAuth } from '@/app/providers/AuthContext';
import { useDisplayFormat } from '@/app/providers/UserPreferencesContext';
import { useI18n } from '@/shared/i18n';
import { useResizableColumns } from '@/shared/hooks/useResizableColumns';
import { ApiError } from '@/api/client';

interface AuditSearchValues {
  action?: string;
  actorName?: string;
  resourceType?: string;
  resourceId?: string;
  outcome?: string;
  clientIp?: string;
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
  const { notification } = AntdApp.useApp();
  const { hasPermission, hasButton } = useAuth();
  const { formatDateTime } = useDisplayFormat();
  const canExport = hasPermission('audit.read') && hasButton('btn.audit.export');
  const [searchParams, setSearchParams] = useSearchParams();
  const formRef = useRef<ProFormInstance<AuditSearchValues> | undefined>(undefined);
  const initialTraceId = searchParams.get('traceId')?.trim() || undefined;
  const [page, setPage] = useState(1);
  const [pageSize, setPageSize] = useState(20);
  const [appliedFilters, setAppliedFilters] = useState<{
    action?: string;
    actorName?: string;
    resourceType?: string;
    resourceId?: string;
    outcome?: string;
    clientIp?: string;
    traceId?: string;
    fromUtc?: string;
    toUtc?: string;
  }>(() => (initialTraceId ? { traceId: initialTraceId } : {}));
  const [selectedEvent, setSelectedEvent] = useState<AuditDetailTarget | null>(null);
  const [activeTraceId, setActiveTraceId] = useState<string | null>(null);

  useEffect(() => {
    if (initialTraceId) {
      formRef.current?.setFieldValue('traceId', initialTraceId);
    }
  }, [initialTraceId]);

  const urlTarget = useMemo(() => resolveUrlTarget(searchParams), [searchParams]);
  const activeDetailTarget = selectedEvent ?? urlTarget;

  const auditParams = useMemo(
    () => ({
      page,
      pageSize,
      action: appliedFilters.action,
      actorName: appliedFilters.actorName,
      resourceType: appliedFilters.resourceType,
      resourceId: appliedFilters.resourceId,
      outcome: appliedFilters.outcome,
      clientIp: appliedFilters.clientIp,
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

  const exportMutation = useMutation({
    mutationFn: () =>
      auditApi.exportEvents({
        action: appliedFilters.action ?? null,
        actorName: appliedFilters.actorName ?? null,
        resourceType: appliedFilters.resourceType ?? null,
        resourceId: appliedFilters.resourceId ?? null,
        outcome: appliedFilters.outcome ?? null,
        clientIp: appliedFilters.clientIp ?? null,
        traceId: appliedFilters.traceId ?? null,
        fromUtc: appliedFilters.fromUtc ?? null,
        toUtc: appliedFilters.toUtc ?? null,
      }),
    onSuccess: () => {
      notification.success({
        title: t('audit.exportCsv'),
        description: (
          <Space orientation="vertical" size={4}>
            <span>{t('audit.exportEnqueued')}</span>
            <Link to="/jobs">{t('audit.exportOpenJobs')}</Link>
          </Space>
        ),
      });
    },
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
        fieldProps: {
          placeholder: t('audit.actorNamePlaceholder'),
          allowClear: true,
        },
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
        title: t('audit.detailResourceType'),
        dataIndex: 'resourceType',
        key: 'resourceType',
        hideInTable: true,
        fieldProps: {
          placeholder: t('audit.resourceTypePlaceholder'),
          allowClear: true,
        },
      },
      {
        title: t('audit.detailResourceId'),
        dataIndex: 'resourceId',
        key: 'resourceId',
        hideInTable: true,
        fieldProps: {
          placeholder: t('audit.resourceIdPlaceholder'),
          allowClear: true,
        },
      },
      {
        title: t('audit.colOutcome'),
        dataIndex: 'outcome',
        key: 'outcome',
        width: 100,
        valueType: 'select',
        valueEnum: {
          Success: { text: t('audit.outcomeSuccess') },
          Failure: { text: t('audit.outcomeFailure') },
          Denied: { text: t('audit.outcomeDenied') },
        },
        fieldProps: {
          placeholder: t('audit.outcomePlaceholder'),
          allowClear: true,
        },
        render: (_, { outcome: res }) => (
          <Tag color={res === 'Success' || res === 'Succeeded' ? 'success' : 'error'}>{res}</Tag>
        ),
      },
      {
        title: t('audit.colClientIp'),
        dataIndex: 'clientIp',
        key: 'clientIp',
        width: 135,
        fieldProps: {
          placeholder: t('audit.clientIpPlaceholder'),
          allowClear: true,
        },
        render: (_, record) => record.clientIp || '-',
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
        render: (_, record) =>
          record.traceId ? (
            <Typography.Link onClick={() => setActiveTraceId(record.traceId)}>
              {record.traceId}
            </Typography.Link>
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
      {
        title: t('common.actions'),
        key: 'actions',
        width: 110,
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
        <Space>
          {canExport && (
            <Button
              icon={<DownloadOutlined />}
              loading={exportMutation.isPending}
              onClick={() => exportMutation.mutate()}
            >
              {t('audit.exportCsv')}
            </Button>
          )}
          <Button icon={<ReloadOutlined />} onClick={() => void query.refetch()} loading={query.isFetching}>
            {t('common.refresh')}
          </Button>
        </Space>
      }
    >
      <div className="page-stack">
        {query.error instanceof ApiError && (
          <Alert
            type="error"
            showIcon
            message={query.error.localizedMessage}
            description={[
              query.error.code,
              query.error.traceId ? t('errors.traceLabel', { traceId: query.error.traceId }) : undefined,
            ].filter(Boolean).join(' · ') || undefined}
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
            const trimStr = (val: unknown) => (typeof val === 'string' ? val.trim() : '');
            const range = Array.isArray(values.timeRange) ? values.timeRange : null;
            setAppliedFilters({
              action: trimStr(values.action) || undefined,
              actorName: trimStr(values.actorName) || undefined,
              resourceType: trimStr(values.resourceType) || undefined,
              resourceId: trimStr(values.resourceId) || undefined,
              outcome: trimStr(values.outcome) || undefined,
              clientIp: trimStr(values.clientIp) || undefined,
              traceId: trimStr(values.traceId) || undefined,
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
        <TraceTimelineDrawer traceId={activeTraceId} onClose={() => setActiveTraceId(null)} />
      </div>
    </PageContainer>
  );
};
