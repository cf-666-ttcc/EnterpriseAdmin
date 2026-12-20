import React, { useMemo, useState } from 'react';
import {
  Alert,
  App as AntdApp,
  Button,
  Drawer,
  Empty,
  Input,
  Popconfirm,
  Select,
  Space,
  Table,
  Tag,
} from 'antd';
import type { ColumnsType } from 'antd/es/table';
import { DeleteOutlined, UserAddOutlined } from '@ant-design/icons';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useI18n } from '@/shared/i18n';
import { formatApiErrorDescription } from '@/shared/utils/formErrors';
import { useAuth } from '@/app/providers/AuthContext';
import { organizationDirectoryApi } from '@/api/organization';
import { permissionsApi } from '../api';
import { rolesKeys } from '../api/queryKeys';
import type { RoleDto, RoleMemberDto } from '../types';

export interface RoleMembersDrawerProps {
  role: RoleDto | null;
  canManageMembers: boolean;
  onClose: () => void;
}

export const RoleMembersDrawer: React.FC<RoleMembersDrawerProps> = ({
  role,
  canManageMembers,
  onClose,
}) => {
  const { t } = useI18n();
  const { message } = AntdApp.useApp();
  const { user: currentUser } = useAuth();
  const qc = useQueryClient();

  const [page, setPage] = useState(1);
  const [pageSize, setPageSize] = useState(10);
  const [keyword, setKeyword] = useState('');
  const [userSearch, setUserSearch] = useState('');
  const [selectedUserIds, setSelectedUserIds] = useState<string[]>([]);

  const membersQuery = useQuery({
    queryKey: role ? rolesKeys.members(role.id, { page, pageSize, keyword }) : ['roles', 'none'],
    enabled: Boolean(role),
    queryFn: ({ signal }) =>
      permissionsApi.listRoleMembers(
        role!.id,
        { page, pageSize, keyword: keyword.trim() || undefined },
        signal,
      ),
  });

  const candidateUsersQuery = useQuery({
    queryKey: ['roles', 'member-candidates', userSearch],
    enabled: Boolean(role) && canManageMembers,
    queryFn: ({ signal }) =>
      organizationDirectoryApi.listUsers(
        { page: 1, pageSize: 30, keyword: userSearch.trim() || undefined, isActive: true },
        signal,
      ),
  });

  const addMutation = useMutation({
    mutationFn: (userIds: string[]) => permissionsApi.addRoleMembers(role!.id, { userIds }),
    onSuccess: async (res) => {
      message.success(
        t('permissions.membersAdded', { added: res.addedCount, skipped: res.skippedCount }),
      );
      setSelectedUserIds([]);
      await Promise.all([
        qc.invalidateQueries({ queryKey: rolesKeys.all }),
        qc.invalidateQueries({ queryKey: ['roles', role!.id, 'members'] }),
      ]);
    },
    onError: (err) => {
      message.error(formatApiErrorDescription(err, t('permissions.membersAddFailed')));
    },
  });

  const removeMutation = useMutation({
    mutationFn: (userId: string) => permissionsApi.removeRoleMember(role!.id, userId),
    onSuccess: async () => {
      message.success(t('permissions.removeMemberSuccess'));
      await Promise.all([
        qc.invalidateQueries({ queryKey: rolesKeys.all }),
        qc.invalidateQueries({ queryKey: ['roles', role!.id, 'members'] }),
      ]);
    },
    onError: (err) => {
      message.error(formatApiErrorDescription(err, t('permissions.removeMemberFailed')));
    },
  });

  const userOptions = useMemo(
    () =>
      (candidateUsersQuery.data?.items ?? [])
        .filter((u) => u.id !== currentUser?.id)
        .map((u) => ({
          value: u.id,
          label: `${u.displayName} (${u.userName})${u.departmentName ? ` · ${u.departmentName}` : ''}`,
        })),
    [candidateUsersQuery.data, currentUser?.id],
  );

  const columns = useMemo<ColumnsType<RoleMemberDto>>(
    () => [
      {
        title: t('permissions.userName'),
        key: 'userName',
        render: (_, record) => (
          <div>
            <div>{record.displayName}</div>
            <div style={{ fontSize: 12, opacity: 0.65 }}>{record.userName}</div>
          </div>
        ),
      },
      {
        title: t('permissions.department'),
        dataIndex: 'departmentName',
        key: 'departmentName',
        render: (val: string | null | undefined) => val || t('common.none'),
      },
      {
        title: t('permissions.position'),
        dataIndex: 'positionName',
        key: 'positionName',
        render: (val: string | null | undefined) => val || t('common.none'),
      },
      {
        title: t('permissions.status'),
        dataIndex: 'isActive',
        key: 'isActive',
        width: 90,
        render: (active: boolean) => (
          <Tag color={active ? 'success' : 'default'}>
            {active ? t('permissions.activeStatus') : t('permissions.inactiveStatus')}
          </Tag>
        ),
      },
      ...(canManageMembers
        ? [
            {
              title: t('common.actions'),
              key: 'actions',
              width: 100,
              render: (_: unknown, record: RoleMemberDto) => (
                <Popconfirm
                  title={t('permissions.removeMemberTitle', { name: record.displayName })}
                  okText={t('common.confirm')}
                  cancelText={t('common.cancel')}
                  disabled={record.userId === currentUser?.id}
                  onConfirm={() => removeMutation.mutate(record.userId)}
                >
                  <Button
                    type="link"
                    danger
                    size="small"
                    icon={<DeleteOutlined />}
                    disabled={record.userId === currentUser?.id}
                    loading={removeMutation.isPending && removeMutation.variables === record.userId}
                  >
                    {t('permissions.removeMember')}
                  </Button>
                </Popconfirm>
              ),
            },
          ]
        : []),
    ],
    [canManageMembers, currentUser?.id, removeMutation, t],
  );

  const data = membersQuery.data;

  return (
    <Drawer
      title={role ? t('permissions.membersTitle', { name: role.name }) : ''}
      open={Boolean(role)}
      size="large"
      destroyOnHidden
      onClose={() => {
        setKeyword('');
        setPage(1);
        setSelectedUserIds([]);
        onClose();
      }}
    >
      <Space orientation="vertical" size="middle" style={{ width: '100%' }}>
        {data && (
          <Alert
            type="info"
            showIcon
            title={t('permissions.membersTotalHint', {
              inScope: data.totalInScope,
              total: data.totalAllMembers,
            })}
          />
        )}

        {canManageMembers && (
          <Space.Compact style={{ width: '100%' }}>
            <Select
              mode="multiple"
              showSearch
              filterOption={false}
              style={{ flex: 1 }}
              placeholder={t('permissions.selectUsersToAdd')}
              value={selectedUserIds}
              onSearch={setUserSearch}
              onChange={setSelectedUserIds}
              loading={candidateUsersQuery.isFetching}
              options={userOptions}
              maxTagCount="responsive"
            />
            <Button
              type="primary"
              icon={<UserAddOutlined />}
              disabled={selectedUserIds.length === 0}
              loading={addMutation.isPending}
              onClick={() => addMutation.mutate(selectedUserIds)}
            >
              {t('permissions.addMembers')}
            </Button>
          </Space.Compact>
        )}

        <Input.Search
          allowClear
          placeholder={t('permissions.searchMembersPlaceholder')}
          onSearch={(val) => {
            setKeyword(val);
            setPage(1);
          }}
        />

        <Table<RoleMemberDto>
          rowKey="userId"
          size="small"
          columns={columns}
          dataSource={data?.items ?? []}
          loading={membersQuery.isLoading}
          locale={{ emptyText: <Empty description={t('permissions.noMembers')} /> }}
          pagination={{
            current: page,
            pageSize,
            total: data?.totalInScope ?? 0,
            showSizeChanger: true,
            onChange: (nextPage, nextSize) => {
              setPage(nextPage);
              setPageSize(nextSize);
            },
          }}
        />
      </Space>
    </Drawer>
  );
};
