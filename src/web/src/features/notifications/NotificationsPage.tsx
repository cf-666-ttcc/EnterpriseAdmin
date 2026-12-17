import { PageContainer } from '@ant-design/pro-components/layout';
import { ProList } from '@ant-design/pro-components/list';
import React, { useState } from 'react';
import { Alert, Button, Empty, Modal, Segmented, Space, Tag, Typography } from 'antd';
import { CheckOutlined, DownloadOutlined, ReloadOutlined } from '@ant-design/icons';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useNavigate, useSearchParams } from 'react-router-dom';
import { downloadProtectedFile } from '@/api/client';
import { useDisplayFormat } from '@/app/UserPreferencesContext';
import { formatApiErrorDescription } from '@/shared/formErrors';
import { useI18n } from '@/shared/i18n';
import { isSafeInternalPath } from '@/shared/navigation';
import { notificationsApi } from './api';
import { notificationTitle } from './notificationTitle';
import { announcementsKeys, notificationsKeys } from './queryKeys';
import type { NotificationDto } from './types';

export const NotificationsPage: React.FC = () => {
  const { t } = useI18n();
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
    queryKey: notificationsKeys.personal(id),
    enabled: !!id,
    retry: false,
    gcTime: 0,
    queryFn: ({ signal }) => notificationsApi.personal(id!, signal),
  });
  const ack = useMutation({
    mutationFn: (version: string) => notificationsApi.acknowledge(id!, version),
    onSuccess: () =>
      Promise.all([
        refresh(),
        qc.invalidateQueries({ queryKey: announcementsKeys.all }),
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
    mutationFn: (itemId: string) => notificationsApi.markRead(itemId),
    onSuccess: async () => {
      await qc.invalidateQueries({ queryKey: notificationsKeys.all });
    },
  });

  return (
    <PageContainer
      title={<h1>{t('notifications.pageTitle')}</h1>}
      extra={
        <Space wrap>
          <Button
            icon={<CheckOutlined />}
            loading={markAll.isPending}
            onClick={() => markAll.mutate()}
          >
            {t('notifications.markAllRead')}
          </Button>
          <Button
            icon={<ReloadOutlined />}
            onClick={() => void query.refetch()}
            loading={query.isFetching}
          >
            {t('common.refresh')}
          </Button>
        </Space>
      }
    >
      <Segmented
        value={filter}
        onChange={(value) => {
          setFilter(String(value));
          setPage(1);
        }}
        options={[
          { label: t('notifications.filterAll'), value: 'all' },
          { label: t('notifications.filterUnread'), value: 'unread' },
          { label: t('notifications.filterRead'), value: 'read' },
          { label: t('notifications.filterPending'), value: 'pending' },
        ]}
      />
      <Modal
        title={detail.data?.title ?? t('notifications.announcementDetailTitle')}
        open={!!id}
        destroyOnHidden
        onCancel={() => {
          setParams({});
          void refresh();
        }}
        loading={detail.isLoading}
        footer={null}
      >
        {detail.isError ? (
          <Alert type="warning" title={formatApiErrorDescription(detail.error)} />
        ) : (
          detail.data && (
            <>
              <p style={{ whiteSpace: 'pre-wrap', overflowWrap: 'anywhere' }}>{detail.data.body}</p>
              <Space orientation="vertical">
                {detail.data.files.map((file) => (
                  <Button
                    key={file.id}
                    icon={<DownloadOutlined />}
                    onClick={() =>
                      void downloadProtectedFile(
                        notificationsApi.attachmentUrl(id!, file.id),
                        file.name,
                      )
                    }
                  >
                    {file.name}
                  </Button>
                ))}
                {detail.data.requireAcknowledgement &&
                  (detail.data.acknowledgedAtUtc ? (
                    <Tag color="success">
                      {t('notifications.acknowledgedAt', {
                        time: formatDateTime(detail.data.acknowledgedAtUtc),
                      })}
                    </Tag>
                  ) : (
                    <Button
                      type="primary"
                      loading={ack.isPending}
                      onClick={() => ack.mutate(detail.data.version)}
                    >
                      {t('notifications.acknowledgeBtn')}
                    </Button>
                  ))}
              </Space>
            </>
          )
        )}
      </Modal>
      {query.isError && (
        <Alert
          type="error"
          showIcon
          title={t('notifications.loadError')}
          description={formatApiErrorDescription(query.error, t('notifications.loadErrorFallback'))}
          action={
            <Button size="small" onClick={() => void query.refetch()}>
              {t('common.retry')}
            </Button>
          }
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
        locale={{ emptyText: <Empty description={t('notifications.empty')} /> }}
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
                {!item.isRead && <Tag color="processing">{t('notifications.unreadTag')}</Tag>}
                {item.pendingAcknowledgement && (
                  <Tag color="gold">{t('notifications.pendingTag')}</Tag>
                )}
                <Typography.Text strong={!item.isRead}>{notificationTitle(item)}</Typography.Text>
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
            render: (_, { id: itemId, linkUrl, isRead }) => [
              isSafeInternalPath(linkUrl) && (
                <Button
                  key="open"
                  type="link"
                  size="small"
                  onClick={() => {
                    if (!isRead) markReadMutation.mutate(itemId);
                    navigate(linkUrl);
                  }}
                >
                  {t('notifications.viewDetail')}
                </Button>
              ),
              isRead ? (
                <Tag key="done">{t('notifications.readTag')}</Tag>
              ) : (
                <Button
                  key="read"
                  type="link"
                  size="small"
                  icon={<CheckOutlined />}
                  loading={markReadMutation.isPending && markReadMutation.variables === itemId}
                  onClick={() => markReadMutation.mutate(itemId)}
                >
                  {t('notifications.markRead')}
                </Button>
              ),
            ],
          },
        ]}
      />
    </PageContainer>
  );
};
