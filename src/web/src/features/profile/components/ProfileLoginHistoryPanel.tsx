import React, { useMemo, useState } from 'react';
import { ProCard } from '@ant-design/pro-components/card';
import { Button, Empty, Table, Tag, type TableColumnsType } from 'antd';
import { ReloadOutlined } from '@ant-design/icons';
import { keepPreviousData, useQuery } from '@tanstack/react-query';
import { auditApi } from '@/features/audit/api';
import { loginLogsKeys } from '@/features/audit/api/queryKeys';
import type { LoginLogDto } from '@/features/audit/types';
import { useDisplayFormat } from '@/app/providers/UserPreferencesContext';
import { useI18n } from '@/shared/i18n';

export const ProfileLoginHistoryPanel: React.FC = () => {
  const { t } = useI18n();
  const { formatDateTime } = useDisplayFormat();
  const [page, setPage] = useState(1);
  const pageSize = 10;

  const query = useQuery({
    queryKey: loginLogsKeys.mine(page, pageSize),
    queryFn: ({ signal }) => auditApi.listMyLoginLogs({ page, pageSize }, signal),
    placeholderData: keepPreviousData,
  });

  const eventMeta = useMemo<Record<string, { label: string; color: string }>>(
    () => ({
      LoginSuccess: { label: t('audit.loginEventSuccess'), color: 'success' },
      LoginFailure: { label: t('audit.loginEventFailure'), color: 'error' },
      AccountLocked: { label: t('audit.loginEventLocked'), color: 'volcano' },
      Logout: { label: t('audit.loginEventLogout'), color: 'default' },
      SessionRevoked: { label: t('audit.loginEventRevoked'), color: 'warning' },
    }),
    [t],
  );

  const columns = useMemo<TableColumnsType<LoginLogDto>>(
    () => [
      {
        title: t('profile.loginHistoryTime'),
        dataIndex: 'createdAtUtc',
        key: 'createdAtUtc',
        width: 170,
        render: (v: string) => formatDateTime(v),
      },
      {
        title: t('profile.loginHistoryEvent'),
        dataIndex: 'eventType',
        key: 'eventType',
        width: 130,
        render: (val: string) => {
          const meta = eventMeta[val] ?? { label: val, color: 'default' };
          return <Tag color={meta.color}>{meta.label}</Tag>;
        },
      },
      {
        title: t('profile.loginHistoryIp'),
        dataIndex: 'clientIp',
        key: 'clientIp',
        width: 140,
        render: (v?: string | null) => v || '-',
      },
      {
        title: t('profile.loginHistoryDevice'),
        key: 'device',
        render: (_, r) => [r.browser, r.operatingSystem].filter(Boolean).join(' / ') || '-',
      },
    ],
    [eventMeta, formatDateTime, t],
  );

  return (
    <ProCard
      title={t('profile.loginHistoryTitle')}
      extra={
        <Button
          size="small"
          icon={<ReloadOutlined />}
          loading={query.isFetching}
          onClick={() => void query.refetch()}
        >
          {t('common.refresh')}
        </Button>
      }
    >
      <Table<LoginLogDto>
        rowKey="id"
        size="small"
        columns={columns}
        dataSource={query.data?.items ?? []}
        loading={query.isLoading || query.isFetching}
        pagination={{
          current: page,
          pageSize,
          total: query.data?.total ?? 0,
          onChange: setPage,
        }}
        locale={{
          emptyText: <Empty image={Empty.PRESENTED_IMAGE_SIMPLE} description={t('profile.loginHistoryEmpty')} />,
        }}
      />
    </ProCard>
  );
};
