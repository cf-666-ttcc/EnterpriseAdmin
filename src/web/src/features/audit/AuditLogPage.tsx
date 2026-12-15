import { PageContainer } from '@ant-design/pro-components/layout';
import { ProDescriptions } from '@ant-design/pro-components/descriptions';
import { ProTable, type ProColumns } from '@ant-design/pro-components/table';
import React, { useMemo, useState } from 'react';
import {
  Alert,
  Button,
  DatePicker,
  Drawer,
  Empty,
  Input,
  Space,
  Tag,
} from 'antd';
import { EyeOutlined, ReloadOutlined } from '@ant-design/icons';
import { useQuery } from '@tanstack/react-query';
import type { Dayjs } from 'dayjs';
import { auditApi } from './api';
import type { AuditEventDto } from './types';
import { formatDateTime } from '@/shared/format';
import { auditKeys } from './queryKeys';

const { RangePicker } = DatePicker;

export const AuditLogPage: React.FC = () => {
  const [page, setPage] = useState(1);
  const [pageSize, setPageSize] = useState(20);
  const [action, setAction] = useState('');
  const [traceId, setTraceId] = useState('');
  const [dateRange, setDateRange] = useState<[Dayjs | null, Dayjs | null] | null>(null);
  const [selectedEvent, setSelectedEvent] = useState<AuditEventDto | null>(null);

  const auditParams = useMemo(
    () => ({
      page,
      pageSize,
      action: action || undefined,
      traceId: traceId || undefined,
      fromUtc: dateRange?.[0]?.toISOString(),
      toUtc: dateRange?.[1]?.toISOString(),
    }),
    [page, pageSize, action, traceId, dateRange],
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
        render: (_, record) => formatDateTime(record.createdAtUtc),
      },
      {
        title: '操作者',
        dataIndex: 'actorName',
        key: 'actorName',
        width: 130,
        render: (_, record) => record.actorName || '系统/匿名',
      },
      { title: '动作', dataIndex: 'action', key: 'action', width: 180 },
      {
        title: '对象',
        key: 'resource',
        width: 180,
        render: (_, r) => `${r.resourceType}${r.resourceId ? ` #${r.resourceId.slice(0, 8)}` : ''}`,
      },
      {
        title: '结果',
        dataIndex: 'outcome',
        key: 'outcome',
        width: 100,
        render: (_, { outcome: res }) => (
          <Tag color={res === 'Success' || res === 'Succeeded' ? 'success' : 'error'}>{res}</Tag>
        ),
      },
      {
        title: 'TraceId',
        dataIndex: 'traceId',
        key: 'traceId',
        ellipsis: true,
      },
      {
        title: '操作',
        key: 'actions',
        width: 90,
        fixed: 'right',
        render: (_, record) => (
          <Button type="link" size="small" icon={<EyeOutlined />} onClick={() => setSelectedEvent(record)}>
            详情
          </Button>
        ),
      },
    ],
    [],
  );

  return (
    <PageContainer
      title={<h1>审计日志（只读）</h1>}
      content="记录关键安全与业务流转事件，单次查询时间跨度上限为 90 天"
      extra={
        <Button icon={<ReloadOutlined />} onClick={() => void query.refetch()} loading={query.isFetching}>
          刷新
        </Button>
      }
    >
      <div className="page-stack">
        <Space wrap className="filter-bar">
          <Input.Search
            allowClear
            placeholder="按动作过滤（如 expenses.approve）"
            style={{ width: 240 }}
            onSearch={(val) => {
              setAction(val.trim());
              setPage(1);
            }}
          />
          <Input.Search
            allowClear
            placeholder="按 TraceId 精准检索"
            style={{ width: 240 }}
            onSearch={(val) => {
              setTraceId(val.trim());
              setPage(1);
            }}
          />
          <RangePicker
            showTime
            value={dateRange}
            onChange={(vals) => {
              setDateRange(vals);
              setPage(1);
            }}
          />
        </Space>

        {query.isError && (
          <Alert
            type="error"
            showIcon
            title="审计日志加载失败"
            description={query.error instanceof Error ? query.error.message : '请稍后重试'}
          />
        )}

        <ProTable<AuditEventDto>
          headerTitle="审计记录"
          search={false}
          options={{ reload: false }}
          rowKey="id"
          columns={columns}
          dataSource={query.data?.items ?? []}
          loading={query.isLoading}
          scroll={{ x: 1000 }}
          locale={{ emptyText: <Empty description="暂无审计记录" /> }}
          pagination={{
            current: page,
            pageSize,
            total: query.data?.total ?? 0,
            showSizeChanger: true,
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
