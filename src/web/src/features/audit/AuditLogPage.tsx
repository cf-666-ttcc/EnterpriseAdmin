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
        title: '发生时间',
        dataIndex: 'createdAtUtc',
        key: 'createdAtUtc',
        width: 180,
        search: false,
        render: (_, record) => formatDateTime(record.createdAtUtc),
      },
      {
        title: '操作者',
        dataIndex: 'actorName',
        key: 'actorName',
        width: 130,
        search: false,
        render: (_, record) => record.actorName || '系统/匿名',
      },
      {
        title: '动作',
        dataIndex: 'action',
        key: 'action',
        width: 180,
        fieldProps: {
          placeholder: '按动作过滤（如 users.update）',
          allowClear: true,
        },
      },
      {
        title: '对象',
        key: 'resource',
        width: 180,
        search: false,
        render: (_, r) => `${r.resourceType}${r.resourceId ? ` #${r.resourceId.slice(0, 8)}` : ''}`,
      },
      {
        title: '结果',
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
          placeholder: '按 TraceId 精准检索',
          allowClear: true,
        },
      },
      {
        title: '时间范围（UTC 精度）',
        dataIndex: 'timeRange',
        key: 'timeRange',
        hideInTable: true,
        valueType: 'dateTimeRange',
        fieldProps: {
          showTime: true,
          placeholder: ['开始时间', '结束时间'],
        },
      },
      {
        title: '操作',
        key: 'actions',
        width: 90,
        fixed: 'right',
        search: false,
        render: (_, record) => (
          <Button type="link" size="small" icon={<EyeOutlined />} onClick={() => setSelectedEvent(record)}>
            详情
          </Button>
        ),
      },
    ],
    [formatDateTime],
  );

  return (
    <PageContainer
      title={<h1>审计日志（只读）</h1>}
      content="记录关键安全与业务流转事件；支持动作包含匹配、TraceId 精确匹配及 UTC 时间范围查询（单次上限 90 天）"
      extra={
        <Button icon={<ReloadOutlined />} onClick={() => void query.refetch()} loading={query.isFetching}>
          刷新
        </Button>
      }
    >
      <div className="page-stack">
        {query.isError && (
          <Alert
            type="error"
            showIcon
            title="审计日志加载失败"
            description={formatApiErrorDescription(query.error)}
            action={
              <Button size="small" onClick={() => void query.refetch()}>
                重试
              </Button>
            }
          />
        )}

        <ProTable<AuditEventDto, AuditSearchValues>
          headerTitle="审计记录"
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
          locale={{ emptyText: <Empty description="暂无审计记录" /> }}
          pagination={{
            current: page,
            pageSize,
            total: query.data?.total ?? 0,
            showSizeChanger: true,
            pageSizeOptions: ['10', '20', '50', '100'],
            showTotal: (t) => `共 ${t} 条审计记录`,
            onChange: (p, ps) => {
              setPage(p);
              setPageSize(ps);
            },
          }}
        />

        <Drawer
          title="审计事件详情"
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
                { title: '事件 ID', dataIndex: 'id' },
                { title: '发生时间', render: () => formatDateTime(selectedEvent.createdAtUtc) },
                { title: 'UTC 原始时间', dataIndex: 'createdAtUtc' },
                {
                  title: '操作者',
                  render: () => <>{selectedEvent.actorName || '系统'} ({selectedEvent.actorId || '-'})</>,
                },
                { title: '动作', dataIndex: 'action' },
                { title: '资源类型', dataIndex: 'resourceType' },
                { title: '资源 ID', dataIndex: 'resourceId' },
                { title: '结果', dataIndex: 'outcome' },
                { title: 'TraceId', dataIndex: 'traceId' },
                {
                  title: '脱敏变更详情',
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
