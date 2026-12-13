import React, { useState } from 'react';
import { Badge, Button, Empty, List, Popover, Space, Typography } from 'antd';
import { BellOutlined, CheckOutlined } from '@ant-design/icons';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useNavigate } from 'react-router-dom';
import { notificationsApi } from '@/api/endpoints';
import type { NotificationDto } from '@/api/types';
import { formatDateTime } from '@/shared/format';
import { isSafeInternalPath } from '@/shared/navigation';
import { queryKeys } from '@/shared/queryKeys';

export const NotificationsPopover: React.FC = () => {
  const [open, setOpen] = useState(false);
  const navigate = useNavigate();
  const qc = useQueryClient();

  const unreadQuery = useQuery({
    queryKey: queryKeys.notifications.unreadCount,
    queryFn: ({ signal }) => notificationsApi.getUnreadCount(signal),
    refetchInterval: 30_000,
    refetchIntervalInBackground: false,
  });

  const listQuery = useQuery({
    queryKey: queryKeys.notifications.popover,
    queryFn: ({ signal }) => notificationsApi.list(1, 5, signal),
    enabled: open,
    // Always fetch fresh items when user opens the popover
    staleTime: 0,
  });

  const markReadMutation = useMutation({
    mutationFn: (id: string) => notificationsApi.markRead(id),
    onSuccess: async () => {
      await qc.invalidateQueries({ queryKey: queryKeys.notifications.all });
    },
  });

  const handleItemClick = (item: NotificationDto) => {
    if (!item.isRead) {
      markReadMutation.mutate(item.id);
    }
    setOpen(false);
    if (isSafeInternalPath(item.linkUrl)) {
      navigate(item.linkUrl);
    }
  };

  const content = (
    <div style={{ width: 340 }}>
      <div
        style={{
          display: 'flex',
          justifyContent: 'space-between',
          alignItems: 'center',
          marginBottom: 8,
        }}
      >
        <Typography.Text strong>站内通知</Typography.Text>
        <Button
          type="link"
          size="small"
          onClick={() => {
            setOpen(false);
            navigate('/notifications');
          }}
        >
          查看全部
        </Button>
      </div>

      <List
        size="small"
        loading={listQuery.isLoading}
        dataSource={listQuery.data?.items ?? []}
        locale={{ emptyText: <Empty image={Empty.PRESENTED_IMAGE_SIMPLE} description="暂无通知" /> }}
        renderItem={(item) => (
          <List.Item
            style={{
              cursor: 'pointer',
              background: item.isRead ? undefined : '#f0f5ff',
              padding: '8px 10px',
              borderRadius: 6,
              marginBottom: 4,
            }}
            onClick={() => handleItemClick(item)}
            actions={
              !item.isRead
                ? [
                    <Button
                      key="read"
                      type="text"
                      size="small"
                      icon={<CheckOutlined />}
                      onClick={(e) => {
                        e.stopPropagation();
                        markReadMutation.mutate(item.id);
                      }}
                    />,
                  ]
                : undefined
            }
          >
            <Space direction="vertical" size={2} style={{ width: '100%' }}>
              <Typography.Text strong={!item.isRead}>{item.title}</Typography.Text>
              <Typography.Text type="secondary" style={{ fontSize: 12 }}>
                {formatDateTime(item.createdAtUtc)}
              </Typography.Text>
            </Space>
          </List.Item>
        )}
      />
    </div>
  );

  return (
    <Popover
      content={content}
      trigger="click"
      placement="bottomRight"
      open={open}
      onOpenChange={setOpen}
    >
      <Button type="text" aria-label="站内通知" style={{ height: 40 }}>
        <Badge count={unreadQuery.data?.count ?? 0} size="small">
          <BellOutlined style={{ fontSize: 18 }} />
        </Badge>
      </Button>
    </Popover>
  );
};
