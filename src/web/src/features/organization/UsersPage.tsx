import { PageContainer } from '@ant-design/pro-components/layout';
import React, { useCallback, useEffect, useMemo, useState } from 'react';
import {
  App as AntdApp,
  Button,
  Form,
  Input,
  Popconfirm,
  Select,
  Space,
  Tag,
  Typography,
  type TableColumnsType,
} from 'antd';
import {
  CheckCircleOutlined,
  EditOutlined,
  EyeOutlined,
  PlusOutlined,
  SafetyOutlined,
  StopOutlined,
} from '@ant-design/icons';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useSearchParams } from 'react-router-dom';
import { organizationApi } from './api';
import type { UserSummaryDto } from './types';
import { useAuth } from '@/app/AuthContext';
import { useDisplayFormat } from '@/app/UserPreferencesContext';
import { BUTTON_CODES } from './buttonCodes';
import { positionsKeys, usersKeys } from './queryKeys';
import { AdminTable } from '@/shared/components/AdminTable';
import { DepartmentTreeSelect, PositionSelect } from '@/shared/components/OrgSelectors';
import { SearchForm } from '@/shared/components/SearchForm';
import { UserDetailDrawer } from './UserDetailDrawer';
import { UserEditDrawer } from './UserEditDrawer';
import { UserRolesModal } from './UserRolesModal';
import { UserBatchModal } from './UserBatchModal';

interface UserSearchValues {
  keyword?: string;
  departmentId?: string;
  positionId?: string;
  isActive?: 'true' | 'false';
}

export const UsersPage: React.FC = () => {
  const { message } = AntdApp.useApp();
  const { user: currentUser, hasPermission, hasButton, refreshUser } = useAuth();
  const { formatDateTime } = useDisplayFormat();
  const canManage = hasPermission('users.manage');
  const canCreate = canManage && hasButton(BUTTON_CODES.USERS_CREATE);
  const canEdit = canManage && hasButton(BUTTON_CODES.USERS_EDIT);
  const canAssignRoles = canManage && hasButton(BUTTON_CODES.USERS_ASSIGN_ROLES);
  const canToggle = canManage && hasButton(BUTTON_CODES.USERS_TOGGLE);
  const canReadRoles = hasPermission('roles.read');
  const qc = useQueryClient();
  const [searchParams, setSearchParams] = useSearchParams();

  const rawPage = Number(searchParams.get('page') ?? '1');
  const rawPageSize = Number(searchParams.get('pageSize') ?? '20');
  const page = Number.isFinite(rawPage) ? Math.max(1, Math.trunc(rawPage)) : 1;
  const pageSize = Number.isFinite(rawPageSize) ? Math.min(100, Math.max(10, Math.trunc(rawPageSize))) : 20;
  const keyword = searchParams.get('keyword') ?? '';
  const departmentId = searchParams.get('departmentId') ?? undefined;
  const positionId = searchParams.get('positionId') ?? undefined;
  const isActiveParam = searchParams.get('isActive');
  const isActive = isActiveParam === 'true' ? true : isActiveParam === 'false' ? false : undefined;

  const [searchForm] = Form.useForm<UserSearchValues>();
  const searchParamsKey = searchParams.toString();
  const [selectionState, setSelectionState] = useState<{ key: string; ids: React.Key[] }>({
    key: searchParamsKey,
    ids: [],
  });
  const selectedRowKeys = selectionState.key === searchParamsKey ? selectionState.ids : [];
  const setSelectedRowKeys = useCallback(
    (ids: React.Key[]) => setSelectionState({ key: searchParamsKey, ids }),
    [searchParamsKey],
  );

  const [userDrawerOpen, setUserDrawerOpen] = useState(false);
  const [editingUserId, setEditingUserId] = useState<string | null>(null);
  const [editingFallback, setEditingFallback] = useState<UserSummaryDto | null>(null);
  const [detailUserId, setDetailUserId] = useState<string | null>(null);
  const [rolesModalUser, setRolesModalUser] = useState<UserSummaryDto | null>(null);

  useEffect(() => {
    searchForm.setFieldsValue({
      keyword: keyword || undefined,
      departmentId,
      positionId,
      isActive: isActiveParam === 'true' || isActiveParam === 'false' ? isActiveParam : undefined,
    });
  }, [departmentId, isActiveParam, keyword, positionId, searchForm]);

  const listParams = useMemo(
    () => ({
      page,
      pageSize,
      keyword: keyword || undefined,
      departmentId,
      positionId,
      isActive,
    }),
    [departmentId, isActive, keyword, page, pageSize, positionId],
  );

  const usersQuery = useQuery({
    queryKey: usersKeys.list(listParams),
    queryFn: ({ signal }) => organizationApi.listUsers(listParams, signal),
  });

  const updateUrl = useCallback(
    (next: {
      page?: number;
      pageSize?: number;
      keyword?: string;
      departmentId?: string;
      positionId?: string;
      isActive?: string;
    }) => {
      const params = new URLSearchParams();
      if (next.page && next.page > 1) params.set('page', String(next.page));
      if (next.pageSize && next.pageSize !== 20) params.set('pageSize', String(next.pageSize));
      if (next.keyword?.trim()) params.set('keyword', next.keyword.trim());
      if (next.departmentId) params.set('departmentId', next.departmentId);
      if (next.positionId) params.set('positionId', next.positionId);
      if (next.isActive) params.set('isActive', next.isActive);
      setSearchParams(params);
    },
    [setSearchParams],
  );

  const closeUserDrawer = useCallback(() => {
    setUserDrawerOpen(false);
    setEditingUserId(null);
    setEditingFallback(null);
  }, []);

  const toggleStatusMutation = useMutation({
    mutationFn: (u: UserSummaryDto) =>
      u.isActive ? organizationApi.disableUser(u.id) : organizationApi.enableUser(u.id),
    onSuccess: async (_, u) => {
      message.success(u.isActive ? '账号已禁用并撤销旧会话' : '账号已启用');
      await Promise.all([
        qc.invalidateQueries({ queryKey: usersKeys.all }),
        qc.invalidateQueries({ queryKey: positionsKeys.all }),
      ]);
    },
  });

  const openCreate = useCallback(() => {
    setEditingUserId(null);
    setEditingFallback(null);
    setUserDrawerOpen(true);
  }, []);

  const openEdit = useCallback((u: UserSummaryDto) => {
    setEditingUserId(u.id);
    setEditingFallback(u);
    setUserDrawerOpen(true);
  }, []);

  const openDetail = useCallback((u: UserSummaryDto) => {
    setDetailUserId(u.id);
  }, []);

  const openRolesModal = useCallback((u: UserSummaryDto) => {
    setRolesModalUser(u);
  }, []);

  const columns = useMemo<TableColumnsType<UserSummaryDto>>(
    () => [
      { title: '用户名', dataIndex: 'userName', key: 'userName', width: 140 },
      { title: '姓名', dataIndex: 'displayName', key: 'displayName', width: 130 },
      { title: '邮箱', dataIndex: 'email', key: 'email', width: 200, ellipsis: true },
      {
        title: '所属部门',
        dataIndex: 'departmentName',
        key: 'departmentName',
        width: 150,
        render: (val?: string | null) => val || '-',
      },
      {
        title: '主岗位',
        dataIndex: 'positionName',
        key: 'positionName',
        width: 150,
        render: (val?: string | null) => val || '-',
      },
      {
        title: '角色',
        dataIndex: 'roles',
        key: 'roles',
        render: (roles: string[]) =>
          roles.length ? (
            <Space size={4} wrap>
              {roles.map((r) => (
                <Tag key={r} color="blue">
                  {r}
                </Tag>
              ))}
            </Space>
          ) : (
            <Typography.Text type="secondary">未分配</Typography.Text>
          ),
      },
      {
        title: '状态',
        dataIndex: 'isActive',
        key: 'isActive',
        width: 90,
        render: (active: boolean) => (
          <Tag color={active ? 'success' : 'error'}>{active ? '启用' : '禁用'}</Tag>
        ),
      },
      {
        title: '创建时间',
        dataIndex: 'createdAtUtc',
        key: 'createdAtUtc',
        width: 170,
        render: (v: string) => formatDateTime(v),
      },
      {
        title: '操作',
        key: 'actions',
        width: 280,
        fixed: 'right',
        render: (_, record) => (
          <Space size="small">
            <Button type="link" size="small" icon={<EyeOutlined />} onClick={() => openDetail(record)}>
              详情
            </Button>
            {canEdit && (
              <Button type="link" size="small" icon={<EditOutlined />} onClick={() => openEdit(record)}>
                编辑
              </Button>
            )}
            {canAssignRoles && (
              <Button
                type="link"
                size="small"
                icon={<SafetyOutlined />}
                disabled={!canReadRoles || record.id === currentUser?.id}
                onClick={() => openRolesModal(record)}
              >
                角色
              </Button>
            )}
            {canToggle && (
              <Popconfirm
                title={record.isActive ? `确认禁用账号「${record.userName}」？` : `确认启用账号「${record.userName}」？`}
                description={
                  record.isActive
                    ? '禁用后将立即撤销该用户所有活动会话，历史单据保留不变。最后一名有效系统管理员不可禁用。'
                    : '启用后该用户可重新登录系统。'
                }
                onConfirm={() => toggleStatusMutation.mutate(record)}
                okText="确认"
                cancelText="取消"
              >
                <Button
                  type="link"
                  size="small"
                  danger={record.isActive}
                  icon={record.isActive ? <StopOutlined /> : <CheckCircleOutlined />}
                >
                  {record.isActive ? '禁用' : '启用'}
                </Button>
              </Popconfirm>
            )}
          </Space>
        ),
      },
    ],
    [canAssignRoles, canEdit, canReadRoles, canToggle, currentUser?.id, formatDateTime, openDetail, openEdit, openRolesModal, toggleStatusMutation],
  );

  return (
    <PageContainer
      title={<h1>用户管理</h1>}
      extra={<Space wrap>
        {(canEdit || canToggle) && <UserBatchModal ids={selectedRowKeys.map(String)} edit={canEdit} toggle={canToggle}
          refresh={() => {
            setSelectedRowKeys([]);
            void qc.invalidateQueries({ queryKey: usersKeys.all });
            void qc.invalidateQueries({ queryKey: positionsKeys.all });
            void refreshUser();
          }} />}
        {canCreate && (
          <Button type="primary" icon={<PlusOutlined />} onClick={openCreate}>
            新建用户
          </Button>
        )}
      </Space>}
    >
      <div className="page-stack">
        <SearchForm<UserSearchValues>
          form={searchForm}
          loading={usersQuery.isFetching}
          defaultExpanded={Boolean(positionId || isActiveParam)}
          onSearch={(values) => {
            setSelectedRowKeys([]);
            updateUrl({
              page: 1,
              pageSize,
              keyword: values.keyword,
              departmentId: values.departmentId,
              positionId: values.positionId,
              isActive: values.isActive,
            });
          }}
          onReset={() => {
            setSelectedRowKeys([]);
            updateUrl({ page: 1, pageSize });
          }}
          primaryFields={
            <>
              <Form.Item name="keyword" label="关键字" style={{ marginBottom: 12 }}>
                <Input allowClear placeholder="搜索用户名 / 姓名" style={{ width: 200 }} />
              </Form.Item>
              <Form.Item name="departmentId" label="所属部门" style={{ marginBottom: 12 }}>
                <DepartmentTreeSelect placeholder="按部门筛选" style={{ width: 220 }} />
              </Form.Item>
            </>
          }
          advancedFields={
            <>
              <Form.Item name="positionId" label="主岗位" style={{ marginBottom: 12 }}>
                <PositionSelect activeOnly={false} placeholder="按岗位筛选" style={{ width: 220 }} />
              </Form.Item>
              <Form.Item name="isActive" label="状态" style={{ marginBottom: 12 }}>
                <Select
                  allowClear
                  placeholder="全部状态"
                  style={{ width: 140 }}
                  options={[
                    { value: 'true', label: '启用' },
                    { value: 'false', label: '禁用' },
                  ]}
                />
              </Form.Item>
            </>
          }
        />

        <AdminTable<UserSummaryDto>
          tableKey="organization.users"
          rowKey="id"
          title="用户列表"
          columns={columns}
          dataSource={usersQuery.data?.items ?? []}
          loading={usersQuery.isLoading || usersQuery.isFetching}
          error={usersQuery.isError ? usersQuery.error : undefined}
          onRetry={() => void usersQuery.refetch()}
          onRefresh={() => void usersQuery.refetch()}
          total={usersQuery.data?.total ?? 0}
          page={page}
          pageSize={pageSize}
          onPageChange={(p, ps) => {
            setSelectedRowKeys([]);
            updateUrl({
              page: p,
              pageSize: ps,
              keyword,
              departmentId,
              positionId,
              isActive: isActiveParam ?? undefined,
            });
          }}
          selection={{
            selectedRowKeys,
            onChange: setSelectedRowKeys,
          }}
          emptyDescription="暂无用户数据"
        />

        <UserEditDrawer
          open={userDrawerOpen}
          editingUserId={editingUserId}
          editingFallback={editingFallback}
          currentUserId={currentUser?.id}
          onClose={closeUserDrawer}
          onRefreshCurrentUser={refreshUser}
        />

        <UserDetailDrawer
          userId={detailUserId}
          onClose={() => setDetailUserId(null)}
        />

        <UserRolesModal
          user={rolesModalUser}
          canManage={canManage}
          canAssignRoles={canAssignRoles}
          canReadRoles={canReadRoles}
          onClose={() => setRolesModalUser(null)}
        />
      </div>
    </PageContainer>
  );
};
