import { PageContainer } from '@ant-design/pro-components/layout';
import { ProList } from '@ant-design/pro-components/list';
import React, { useState } from 'react';
import { Alert, Button, Empty, Modal, Segmented, Space, Tag, Typography } from 'antd';
import { CheckOutlined, DownloadOutlined, ReloadOutlined } from '@ant-design/icons';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useNavigate, useSearchParams } from 'react-router-dom';
import { downloadProtectedFile } from '@/api/client';
import { notificationsApi } from './api';
import type { NotificationDto } from './types';
import { useDisplayFormat } from '@/app/UserPreferencesContext';
import { isSafeInternalPath } from '@/shared/navigation';
import { announcementsKeys, notificationsKeys } from './queryKeys';

export const NotificationsPage: React.FC = () => {
  const { formatDateTime } = useDisplayFormat();
  const [page, setPage] = useState(1);
  const [pageSize, setPageSize] = useState(20);
  const navigate = useNavigate();
  const qc = useQueryClient();
  const [params, setParams] = useSearchParams();
  const id = params.get('announcement');
  const [filter, setFilter] = useState('all');
  const refresh = () => qc.invalidateQueries({ queryKey: notificationsKeys.all });
  const detail = useQuery({
    queryKey: notificationsKeys.personal(id), enabled: !!id, retry: false, gcTime: 0,
    queryFn: ({ signal }) => notificationsApi.personal(id!, signal),
  });
  const ack = useMutation({
    mutationFn: (version: string) => notificationsApi.acknowledge(id!, version),
    onSuccess: () => Promise.all([
      refresh(), qc.invalidateQueries({ queryKey: announcementsKeys.all }),
    ]),
  });
  const markAll = useMutation({
    mutationFn: () => notificationsApi.markAllRead(new Date().toISOString()),
    onSuccess: refresh,
  });

  const query = useQuery({
    queryKey: notificationsKeys.list(page, pageSize, filter),
    queryFn: ({ signal }) => notificationsApi.list(page, pageSize, signal, filter),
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
      extra={<Space wrap>
        <Button icon={<CheckOutlined />} loading={markAll.isPending} onClick={() => markAll.mutate()}>全部已读</Button>
        <Button icon={<ReloadOutlined />} onClick={() => void query.refetch()} loading={query.isFetching}>
          刷新
        </Button>
      </Space>}
    >
      <Segmented value={filter} onChange={value => { setFilter(value); setPage(1); }} options={[
        { label: '全部', value: 'all' }, { label: '未读', value: 'unread' },
        { label: '已读', value: 'read' }, { label: '待确认', value: 'pending' },
      ]} />
      <Modal title={detail.data?.title ?? '公告详情'} open={!!id} onCancel={() => { setParams({}); void refresh(); }}
        loading={detail.isLoading} footer={null}>
        {detail.isError ? <Alert type="warning" title={detail.error.message} /> : detail.data && <>
          <p style={{ whiteSpace: 'pre-wrap', overflowWrap: 'anywhere' }}>{detail.data.body}</p>
          <Space orientation="vertical">
            {detail.data.files.map(file => <Button key={file.id} icon={<DownloadOutlined />}
              onClick={() => void downloadProtectedFile(notificationsApi.attachmentUrl(id!, file.id), file.name)}>{file.name}</Button>)}
            {detail.data.requireAcknowledgement && (detail.data.acknowledgedAtUtc
              ? <Tag color="success">已确认 · {formatDateTime(detail.data.acknowledgedAtUtc)}</Tag>
              : <Button type="primary" loading={ack.isPending} onClick={() => ack.mutate(detail.data.version)}>我已知悉</Button>)}
          </Space>
        </>}
      </Modal>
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
                {item.pendingAcknowledgement && <Tag color="gold">待确认</Tag>}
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
