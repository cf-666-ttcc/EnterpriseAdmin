import React, { useMemo, useState } from 'react';
import {
  Alert,
  Button,
  DatePicker,
  Descriptions,
  Drawer,
  Empty,
  Input,
  Space,
  Table,
  Tag,
  Typography,
} from 'antd';
import type { ColumnsType } from 'antd/es/table';
import { EyeOutlined, ReloadOutlined } from '@ant-design/icons';
import { useQuery } from '@tanstack/react-query';
import type { Dayjs } from 'dayjs';
import { auditApi } from '@/api/endpoints';
import type { AuditEventDto } from '@/api/types';
import { formatDateTime } from '@/shared/format';
import { queryKeys } from '@/shared/queryKeys';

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
    queryKey: queryKeys.audit.list(auditParams),
    queryFn: ({ signal }) => auditApi.list(auditParams, signal),
  });

  const columns = useMemo<ColumnsType<AuditEventDto>>(
    () => [
      {
        title: '发生时间',
        dataIndex: 'createdAtUtc',
        key: 'createdAtUtc',
        width: 180,
        render: (v: string) => formatDateTime(v),
      },
      {
        title: '操作者',
        dataIndex: 'actorName',
        key: 'actorName',
        width: 130,
        render: (v) => v || '系统/匿名',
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
        render: (res: string) => (
          <Tag color={res === 'Success' || res === 'Succeeded' ? 'success' : 'error'}>{res}</Tag>
        ),
      },
      {
        title: 'TraceId',
        dataIndex: 'traceId',
        key: 'traceId',
        ellipsis: true,
        render: (v) => v || '-',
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
    <Space direction="vertical" size="middle" style={{ width: '100%' }}>
      <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', flexWrap: 'wrap', gap: 12 }}>
        <div>
          <Typography.Title level={4} style={{ margin: 0 }}>
            审计日志（只读）
          </Typography.Title>
          <Typography.Text type="secondary">
            记录关键安全与业务流转事件，单次查询时间跨度上限为 90 天
          </Typography.Text>
        </div>
        <Button icon={<ReloadOutlined />} onClick={() => void query.refetch()} loading={query.isFetching}>
          刷新
        </Button>
      </div>

      <Space wrap>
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
          message="审计日志加载失败"
          description={query.error instanceof Error ? query.error.message : '请稍后重试'}
        />
      )}

      <Table<AuditEventDto>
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
        width={600}
        open={Boolean(selectedEvent)}
        onClose={() => setSelectedEvent(null)}
      >
        {selectedEvent && (
          <Descriptions bordered column={1} size="small">
            <Descriptions.Item label="事件 ID">{selectedEvent.id}</Descriptions.Item>
            <Descriptions.Item label="发生时间">
              {formatDateTime(selectedEvent.createdAtUtc)}
            </Descriptions.Item>
            <Descriptions.Item label="操作者">
              {selectedEvent.actorName || '系统'} ({selectedEvent.actorId || '-'})
            </Descriptions.Item>
            <Descriptions.Item label="动作">{selectedEvent.action}</Descriptions.Item>
            <Descriptions.Item label="资源类型">{selectedEvent.resourceType}</Descriptions.Item>
            <Descriptions.Item label="资源 ID">{selectedEvent.resourceId || '-'}</Descriptions.Item>
            <Descriptions.Item label="结果">{selectedEvent.outcome}</Descriptions.Item>
            <Descriptions.Item label="TraceId">{selectedEvent.traceId || '-'}</Descriptions.Item>
            <Descriptions.Item label="脱敏变更详情">
              <pre style={{ margin: 0, whiteSpace: 'pre-wrap', wordBreak: 'break-all' }}>
                {selectedEvent.metadataJson || '{}'}
              </pre>
            </Descriptions.Item>
          </Descriptions>
        )}
      </Drawer>
    </Space>
  );
};
