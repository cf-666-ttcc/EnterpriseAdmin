import React, { useState } from 'react';
import { Alert, Button, Empty, List, Space, Tag, Typography } from 'antd';
import { CheckOutlined, ReloadOutlined } from '@ant-design/icons';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useNavigate } from 'react-router-dom';
import { notificationsApi } from '@/api/endpoints';
import type { NotificationDto } from '@/api/types';
import { formatDateTime } from '@/shared/format';
import { isSafeInternalPath } from '@/shared/navigation';
import { queryKeys } from '@/shared/queryKeys';

export const NotificationsPage: React.FC = () => {
  const [page, setPage] = useState(1);
  const [pageSize, setPageSize] = useState(20);
  const navigate = useNavigate();
  const qc = useQueryClient();

  const query = useQuery({
    queryKey: queryKeys.notifications.list(page, pageSize),
    queryFn: ({ signal }) => notificationsApi.list(page, pageSize, signal),
  });

  const markReadMutation = useMutation({
    mutationFn: (id: string) => notificationsApi.markRead(id),
    onSuccess: async () => {
      await qc.invalidateQueries({ queryKey: queryKeys.notifications.all });
    },
  });

  return (
    <Space direction="vertical" size="middle" style={{ width: '100%' }}>
      <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', flexWrap: 'wrap', gap: 12 }}>
        <Typography.Title level={4} style={{ margin: 0 }}>
          站内通知中心
        </Typography.Title>
        <Button icon={<ReloadOutlined />} onClick={() => void query.refetch()} loading={query.isFetching}>
          刷新
        </Button>
      </div>

      {query.isError && (
        <Alert
          type="error"
          showIcon
          message="通知加载失败"
          description={query.error instanceof Error ? query.error.message : '请稍后重试'}
        />
      )}

      <List<NotificationDto>
        bordered
        loading={query.isLoading}
        dataSource={query.data?.items ?? []}
        locale={{ emptyText: <Empty description="暂无站内通知" /> }}
        pagination={{
          current: page,
          pageSize,
          total: query.data?.total ?? 0,
          onChange: (p, ps) => {
            setPage(p);
            setPageSize(ps);
          },
        }}
        renderItem={(item) => (
          <List.Item
            style={{ background: item.isRead ? undefined : '#f6faff' }}
            actions={[
              isSafeInternalPath(item.linkUrl) ? (
                <Button
                  key="open"
                  type="link"
                  size="small"
                  onClick={() => {
                    if (!item.isRead) markReadMutation.mutate(item.id);
                    if (isSafeInternalPath(item.linkUrl)) {
                      navigate(item.linkUrl);
                    }
                  }}
                >
                  查看详情
                </Button>
              ) : null,
              !item.isRead ? (
                <Button
                  key="read"
                  type="link"
                  size="small"
                  icon={<CheckOutlined />}
                  loading={markReadMutation.isPending && markReadMutation.variables === item.id}
                  onClick={() => markReadMutation.mutate(item.id)}
                >
                  标记已读
                </Button>
              ) : (
                <Tag key="done" color="default">
                  已读
                </Tag>
              ),
            ].filter(Boolean)}
          >
            <List.Item.Meta
              title={
                <Space>
                  {!item.isRead && <Tag color="processing">未读</Tag>}
                  <Typography.Text strong={!item.isRead}>{item.title}</Typography.Text>
                </Space>
              }
              description={
                <Typography.Text type="secondary" style={{ fontSize: 12 }}>
                  {formatDateTime(item.createdAtUtc)}
                </Typography.Text>
              }
            />
          </List.Item>
        )}
      />
    </Space>
  );
};
