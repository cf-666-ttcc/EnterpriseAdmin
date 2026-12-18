import React, { useMemo } from 'react';
import { ProCard } from '@ant-design/pro-components/card';
import { App as AntdApp, Button, Empty, Popconfirm, Space, Table, Tag, Typography, type TableColumnsType } from 'antd';
import { DisconnectOutlined, LaptopOutlined, ReloadOutlined } from '@ant-design/icons';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { systemApi } from '@/features/system/api';
import { sessionsKeys } from '@/features/system/api/queryKeys';
import type { UserSessionDto } from '@/features/system/types';
import { useDisplayFormat } from '@/app/providers/UserPreferencesContext';
import { useI18n } from '@/shared/i18n';

export const ProfileSessionsPanel: React.FC = () => {
  const { t } = useI18n();
  const { message } = AntdApp.useApp();
  const { formatDateTime } = useDisplayFormat();
  const qc = useQueryClient();

  const mySessionsQuery = useQuery({
    queryKey: sessionsKeys.mine,
    queryFn: ({ signal }) => systemApi.listMySessions(signal),
  });

  const revokeOneMutation = useMutation({
    mutationFn: (id: string) => systemApi.revokeMySession(id),
    onSuccess: async () => {
      message.success(t('profile.sessionsRevokeSuccess'));
      await qc.invalidateQueries({ queryKey: sessionsKeys.mine });
    },
  });

  const revokeOthersMutation = useMutation({
    mutationFn: () => systemApi.revokeMyOtherSessions(),
    onSuccess: async (res) => {
      message.success(t('profile.sessionsRevokeOthersSuccess', { count: res.revokedCount }));
      await qc.invalidateQueries({ queryKey: sessionsKeys.mine });
    },
  });

  const otherCount = useMemo(
    () => (mySessionsQuery.data ?? []).filter((s) => !s.isCurrent).length,
    [mySessionsQuery.data],
  );

  const columns = useMemo<TableColumnsType<UserSessionDto>>(
    () => [
      {
        title: t('profile.sessionsDevice'),
        dataIndex: 'deviceSummary',
        key: 'deviceSummary',
        render: (value: string, record) => (
          <Space size={6}>
            <LaptopOutlined />
            <span>{value}</span>
            {record.isCurrent && <Tag color="blue">{t('profile.sessionsCurrentDevice')}</Tag>}
          </Space>
        ),
      },
      {
        title: t('profile.sessionsLoginIp'),
        key: 'ip',
        width: 170,
        render: (_, record) =>
          record.lastSeenIp && record.lastSeenIp !== record.clientIp
            ? `${record.clientIp || '-'} → ${record.lastSeenIp}`
            : record.clientIp || '-',
      },
      {
        title: t('profile.sessionsLastActive'),
        dataIndex: 'lastSeenAtUtc',
        key: 'lastSeenAtUtc',
        width: 165,
        render: (v: string) => formatDateTime(v),
      },
      {
        title: t('profile.sessionsExpiresAt'),
        dataIndex: 'expiresAtUtc',
        key: 'expiresAtUtc',
        width: 165,
        render: (v: string) => formatDateTime(v),
      },
      {
        title: t('common.actions'),
        key: 'actions',
        width: 120,
        render: (_, record) =>
          record.isCurrent ? (
            <Typography.Text type="secondary">-</Typography.Text>
          ) : (
            <Popconfirm
              title={t('profile.sessionsRevokeConfirm')}
              onConfirm={() => revokeOneMutation.mutate(record.id)}
              okText={t('common.confirm')}
              cancelText={t('common.cancel')}
            >
              <Button type="link" size="small" danger icon={<DisconnectOutlined />}>
                {t('profile.sessionsRevoke')}
              </Button>
            </Popconfirm>
          ),
      },
    ],
    [formatDateTime, revokeOneMutation, t],
  );

  return (
    <ProCard
      title={t('profile.sessionsTitle')}
      subTitle={t('profile.sessionsSubtitle')}
      extra={
        <Space>
          <Popconfirm
            title={t('profile.sessionsRevokeOthersConfirm')}
            onConfirm={() => revokeOthersMutation.mutate()}
            okText={t('common.confirm')}
            cancelText={t('common.cancel')}
            disabled={otherCount === 0}
          >
            <Button
              danger
              size="small"
              icon={<DisconnectOutlined />}
              disabled={otherCount === 0}
              loading={revokeOthersMutation.isPending}
            >
              {t('profile.sessionsRevokeOthers')}
            </Button>
          </Popconfirm>
          <Button
            size="small"
            icon={<ReloadOutlined />}
            loading={mySessionsQuery.isFetching}
            onClick={() => void mySessionsQuery.refetch()}
          >
            {t('common.refresh')}
          </Button>
        </Space>
      }
    >
      <Table<UserSessionDto>
        rowKey="id"
        size="small"
        columns={columns}
        dataSource={mySessionsQuery.data ?? []}
        loading={mySessionsQuery.isLoading || mySessionsQuery.isFetching}
        pagination={false}
        locale={{
          emptyText: <Empty image={Empty.PRESENTED_IMAGE_SIMPLE} description={t('profile.sessionsEmpty')} />,
        }}
      />
    </ProCard>
  );
};
