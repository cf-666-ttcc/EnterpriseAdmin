import React, { useMemo, useState } from 'react';
import { ProCard } from '@ant-design/pro-components/card';
import { Button, Empty, Table, Tag, type TableColumnsType } from 'antd';
import { ReloadOutlined } from '@ant-design/icons';
import { keepPreviousData, useQuery } from '@tanstack/react-query';
import { useDisplayFormat } from '@/app/providers/UserPreferencesContext';
import { useI18n } from '@/shared/i18n';
import { profileApi } from '../api';
import { profileKeys } from '../api/queryKeys';
import type { PersonalAuthHistoryItemDto } from '../types';

export const ProfileLoginHistoryPanel: React.FC = () => {
  const { t } = useI18n();
  const { formatDateTime } = useDisplayFormat();
  const [page, setPage] = useState(1);
  const pageSize = 10;

  const query = useQuery({
    queryKey: profileKeys.authHistory(page, pageSize),
    queryFn: ({ signal }) => profileApi.listMyAuthHistory({ page, pageSize }, signal),
    placeholderData: keepPreviousData,
  });

  const columns = useMemo<TableColumnsType<PersonalAuthHistoryItemDto>>(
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
        width: 150,
        render: (val: string, row) => (
          <Tag color={row.isSuccess ? 'success' : 'error'}>
            {val}
            {!row.isSuccess && row.failureCode ? ` (${row.failureCode})` : ''}
          </Tag>
        ),
      },
      {
        title: t('profile.loginHistoryIp'),
        dataIndex: 'clientIp',
        key: 'clientIp',
        width: 180,
        render: (v?: string | null, row?: PersonalAuthHistoryItemDto) =>
          v ? `${v}${row?.ipLocation ? ` (${row.ipLocation})` : ''}` : '-',
      },
      {
        title: t('profile.loginHistoryDevice'),
        key: 'device',
        render: (_, r) =>
          [r.browser, r.operatingSystem, r.deviceType].filter(Boolean).join(' / ') || '-',
      },
    ],
    [formatDateTime, t],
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
      <Table<PersonalAuthHistoryItemDto>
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
          emptyText: (
            <Empty image={Empty.PRESENTED_IMAGE_SIMPLE} description={t('profile.loginHistoryEmpty')} />
          ),
        }}
      />
    </ProCard>
  );
};
