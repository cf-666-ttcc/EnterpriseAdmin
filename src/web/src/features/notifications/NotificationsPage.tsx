import { PageContainer } from '@ant-design/pro-components/layout';
import { ProList } from '@ant-design/pro-components/list';
import React, { useState } from 'react';
import { Alert, Button, Empty, Space, Tag, Typography } from 'antd';
import { CheckOutlined, ReloadOutlined } from '@ant-design/icons';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useNavigate } from 'react-router-dom';
import { notificationsApi } from './api';
import type { NotificationDto } from './types';
import { useDisplayFormat } from '@/app/UserPreferencesContext';
import { isSafeInternalPath } from '@/shared/navigation';
import { notificationsKeys } from './queryKeys';

export const NotificationsPage: React.FC = () => {
  const { formatDateTime } = useDisplayFormat();
  const [page, setPage] = useState(1);
  const [pageSize, setPageSize] = useState(20);
  const navigate = useNavigate();
  const qc = useQueryClient();

  const query = useQuery({
    queryKey: notificationsKeys.list(page, pageSize),
    queryFn: ({ signal }) => notificationsApi.list(page, pageSize, signal),
  });

  const markReadMutation = useMutation({
    mutationFn: (id: string) => notificationsApi.markRead(id),
    onSuccess: async () => {
      await qc.invalidateQueries({ queryKey: notificationsKeys.all });
    },
  });

  return (
    <PageContainer
      title={<h1>站内通知中心</h1>}
      extra={
        <Button icon={<ReloadOutlined />} onClick={() => void query.refetch()} loading={query.isFetching}>
          刷新
        </Button>
      }
    >
      {query.isError && (
        <Alert
          type="error"
          showIcon
          title="通知加载失败"
          description={query.error instanceof Error ? query.error.message : '请稍后重试'}
        />
      )}

      <ProList<NotificationDto>
        className="notification-list"
        rowKey="id"
        split
        toolBarRender={false}
        loading={query.isLoading}
        dataSource={query.data?.items ?? []}
        onItem={(item) => ({ className: item.isRead ? undefined : 'notification-unread-item' })}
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
        columns={[
          {
            listSlot: 'title',
            dataIndex: 'title',
            render: (_, item) => (
              <Space>
                {!item.isRead && <Tag color="processing">未读</Tag>}
                <Typography.Text strong={!item.isRead}>{item.title}</Typography.Text>
              </Space>
            ),
          },
          {
            listSlot: 'description',
            dataIndex: 'createdAtUtc',
            render: (_, item) => formatDateTime(item.createdAtUtc),
          },
          {
            listSlot: 'actions',
            key: 'actions',
            render: (_, { id, linkUrl, isRead }) => [
              isSafeInternalPath(linkUrl) && (
                <Button
                  key="open"
                  type="link"
                  size="small"
                  onClick={() => {
                    if (!isRead) markReadMutation.mutate(id);
                    navigate(linkUrl);
                  }}
                >
                  查看详情
                </Button>
              ),
              isRead ? (
                <Tag key="done">已读</Tag>
              ) : (
                <Button
                  key="read"
                  type="link"
                  size="small"
                  icon={<CheckOutlined />}
                  loading={markReadMutation.isPending && markReadMutation.variables === id}
                  onClick={() => markReadMutation.mutate(id)}
                >
                  标记已读
                </Button>
              ),
            ],
          },
        ]}
      />
    </PageContainer>
  );
};
