import React, { useCallback, useMemo, useState } from 'react';
import { Alert, Button, Card, Descriptions, Space, Table, Tag, type TableColumnsType } from 'antd';
import { useQuery } from '@tanstack/react-query';
import { organizationApi } from './api';
import type { UserAssignmentHistoryDto } from './types';
import { usersKeys } from './queryKeys';
import { useDisplayFormat } from '@/app/UserPreferencesContext';
import { formatApiErrorDescription } from '@/shared/formErrors';
import { DetailDrawer } from '@/shared/components/EditDrawer';

export interface UserDetailDrawerProps {
  userId: string | null;
  onClose: () => void;
}

export const UserDetailDrawer: React.FC<UserDetailDrawerProps> = ({ userId, onClose }) => {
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
        title: '部门变更',
        key: 'dept',
        render: (_, h) => `${h.fromDepartmentName || '无'} → ${h.toDepartmentName || '无'}`,
      },
      {
        title: '岗位变更',
        key: 'pos',
        render: (_, h) => `${h.fromPositionName || '无'} → ${h.toPositionName || '无'}`,
      },
      {
        title: '原因',
        dataIndex: 'reason',
        key: 'reason',
        render: (v?: string | null) => v || '-',
      },
      { title: '操作人', dataIndex: 'operatorName', key: 'operatorName', width: 110 },
      {
        title: '时间',
        dataIndex: 'createdAtUtc',
        key: 'createdAtUtc',
        width: 165,
        render: (v: string) => formatDateTime(v),
      },
    ],
    [formatDateTime],
  );

  return (
    <DetailDrawer
      open={Boolean(userId)}
      title="用户详情与组织变更记录"
      width={720}
      loading={detailUserQuery.isLoading}
      error={detailUserQuery.isError ? detailUserQuery.error : undefined}
      onRetry={() => void detailUserQuery.refetch()}
      onClose={onClose}
    >
      {detailUserQuery.data && (
        <Space orientation="vertical" size={16} style={{ width: '100%' }}>
          <Descriptions bordered size="small" column={2}>
            <Descriptions.Item label="用户名">{detailUserQuery.data.userName}</Descriptions.Item>
            <Descriptions.Item label="姓名">{detailUserQuery.data.displayName}</Descriptions.Item>
            <Descriptions.Item label="邮箱">{detailUserQuery.data.email || '-'}</Descriptions.Item>
            <Descriptions.Item label="状态">
              <Tag color={detailUserQuery.data.isActive ? 'success' : 'error'}>
                {detailUserQuery.data.isActive ? '启用' : '禁用'}
              </Tag>
            </Descriptions.Item>
            <Descriptions.Item label="主部门">{detailUserQuery.data.departmentName || '-'}</Descriptions.Item>
            <Descriptions.Item label="主岗位">{detailUserQuery.data.positionName || '-'}</Descriptions.Item>
            <Descriptions.Item label="角色" span={2}>
              {detailUserQuery.data.roles.length > 0 ? (
                <Space size={4} wrap>
                  {detailUserQuery.data.roles.map((r) => (
                    <Tag key={r} color="blue">
                      {r}
                    </Tag>
                  ))}
                </Space>
              ) : (
                '未分配'
              )}
            </Descriptions.Item>
          </Descriptions>

          <Card size="small" title="组织变更记录">
            {historyQuery.isError ? (
              <Alert
                type="error"
                showIcon
                title="变更记录加载失败"
                description={formatApiErrorDescription(historyQuery.error)}
                action={
                  <Button size="small" onClick={() => void historyQuery.refetch()}>
                    重试
                  </Button>
                }
              />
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
};
