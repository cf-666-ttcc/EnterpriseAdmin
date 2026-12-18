import { useI18n } from '@/shared/i18n';
import React, { useCallback, useMemo, useState } from 'react';
import { Button, Card, Descriptions, Empty, Space, Table, Tag, Tooltip, type TableColumnsType } from 'antd';
import { useQuery } from '@tanstack/react-query';
import { organizationApi } from '../api';
import type { UserAssignmentHistoryDto } from '../types';
import { usersKeys } from '../api/queryKeys';
import { useDisplayFormat } from '@/app/providers/UserPreferencesContext';
import { DetailDrawer } from '@/shared/components/EditDrawer';

export interface UserDetailDrawerProps {
  userId: string | null;
  onClose: () => void;
}

export const UserDetailDrawer: React.FC<UserDetailDrawerProps> = React.memo(({ userId, onClose }) => {
  const { t } = useI18n();
  const { formatDateTime } = useDisplayFormat();
  const [historyState, setHistoryState] = useState<{ userId: string | null; page: number }>({
    userId,
    page: 1,
  });
  const historyPage = historyState.userId === userId ? historyState.page : 1;
  const setHistoryPage = useCallback(
    (page: number) => setHistoryState({ userId, page }),
    [userId],
  );

  const detailUserQuery = useQuery({
    queryKey: usersKeys.detail(userId ?? ''),
    queryFn: ({ signal }) => organizationApi.getUser(userId!, signal),
    enabled: Boolean(userId),
    staleTime: 0,
  });

  const historyQuery = useQuery({
    queryKey: usersKeys.history(userId ?? '', historyPage),
    queryFn: ({ signal }) =>
      organizationApi.getUserAssignmentHistory(userId!, { page: historyPage, pageSize: 10 }, signal),
    enabled: Boolean(userId),
    staleTime: 0,
  });

  const historyColumns = useMemo<TableColumnsType<UserAssignmentHistoryDto>>(
    () => [
      {
        title: t('organization.userDepartmentChange'),
        key: 'dept',
        render: (_, h) => `${h.fromDepartmentName || t('common.none')} → ${h.toDepartmentName || t('common.none')}`,
      },
      {
        title: t('organization.userPositionChange'),
        key: 'pos',
        render: (_, h) => `${h.fromPositionName || t('common.none')} → ${h.toPositionName || t('common.none')}`,
      },
      {
        title: t('organization.userReason'),
        dataIndex: 'reason',
        key: 'reason',
        render: (v?: string | null) => v || '-',
      },
      { title: t('organization.userOperator'), dataIndex: 'operatorName', key: 'operatorName', width: 110 },
      {
        title: t('organization.userTime'),
        dataIndex: 'createdAtUtc',
        key: 'createdAtUtc',
        width: 165,
        render: (v: string) => formatDateTime(v),
      },
    ],
    [formatDateTime, t],
  );

  return (
    <DetailDrawer
      open={Boolean(userId)}
      title={t('organization.userDetail')}
      width={720}
      loading={detailUserQuery.isLoading}
      error={detailUserQuery.isError ? detailUserQuery.error : undefined}
      onRetry={() => void detailUserQuery.refetch()}
      onClose={onClose}
    >
      {detailUserQuery.data && (
        <Space orientation="vertical" size={16} style={{ width: '100%' }}>
          <Descriptions bordered size="small" column={2}>
            <Descriptions.Item label={t('organization.userName')}>{detailUserQuery.data.userName}</Descriptions.Item>
            <Descriptions.Item label={t('organization.userDisplayName')}>{detailUserQuery.data.displayName}</Descriptions.Item>
            <Descriptions.Item label={t('organization.userEmail')}>{detailUserQuery.data.email || '-'}</Descriptions.Item>
            <Descriptions.Item label={t('common.status')}>
              <Space size={4} wrap>
                <Tag color={detailUserQuery.data.isActive ? 'success' : 'error'}>
                  {detailUserQuery.data.isActive ? t('common.enabled') : t('common.accountDisabled')}
                </Tag>
                {detailUserQuery.data.isLockedOut && (
                  <Tooltip
                    title={
                      detailUserQuery.data.lockoutEndUtc
                        ? t('organization.userLockedUntil', { time: formatDateTime(detailUserQuery.data.lockoutEndUtc) })
                        : t('organization.userLocked')
                    }
                  >
                    <Tag color="warning">{t('organization.userLocked')}</Tag>
                  </Tooltip>
                )}
                {detailUserQuery.data.mustChangePassword && (
                  <Tag color="processing">{t('organization.userMustChangePassword')}</Tag>
                )}
              </Space>
            </Descriptions.Item>
            <Descriptions.Item label={t('organization.userPrimaryDepartment')}>{detailUserQuery.data.departmentName || '-'}</Descriptions.Item>
            <Descriptions.Item label={t('organization.userPrimaryPosition')}>{detailUserQuery.data.positionName || '-'}</Descriptions.Item>
            <Descriptions.Item label={t('organization.userPasswordChangedAt')} span={2}>
              {detailUserQuery.data.passwordChangedAtUtc ? formatDateTime(detailUserQuery.data.passwordChangedAtUtc) : '-'}
            </Descriptions.Item>
            <Descriptions.Item label={t('organization.userRoles')} span={2}>
              {detailUserQuery.data.roles.length > 0 ? (
                <Space size={4} wrap>
                  {detailUserQuery.data.roles.map((r) => (
                    <Tag key={r} color="blue">
                      {r}
                    </Tag>
                  ))}
                </Space>
              ) : (
                t('organization.userUnassigned')
              )}
            </Descriptions.Item>
          </Descriptions>

          <Card size="small" title={t('organization.userHistory')}>
            {historyQuery.isError ? (
              <Empty
                image={Empty.PRESENTED_IMAGE_SIMPLE}
                description={t('organization.userHistoryFailed')}
              >
                <Button size="small" onClick={() => void historyQuery.refetch()}>
                  {t('common.retry')}
                </Button>
              </Empty>
            ) : (
              <Table<UserAssignmentHistoryDto>
                rowKey="id"
                size="small"
                columns={historyColumns}
                dataSource={historyQuery.data?.items ?? []}
                loading={historyQuery.isLoading || historyQuery.isFetching}
                pagination={{
                  current: historyPage,
                  pageSize: 10,
                  total: historyQuery.data?.total ?? 0,
                  onChange: setHistoryPage,
                }}
              />
            )}
          </Card>
        </Space>
      )}
    </DetailDrawer>
  );
});
