import React, { useCallback, useEffect, useMemo, useState } from 'react';
import {
  Alert,
  App as AntdApp,
  Button,
  Empty,
  Form,
  Input,
  Modal,
  Popconfirm,
  Select,
  Space,
  Table,
  Tag,
  Typography,
} from 'antd';
import type { ColumnsType } from 'antd/es/table';
import {
  CheckCircleOutlined,
  EditOutlined,
  PlusOutlined,
  ReloadOutlined,
  SafetyOutlined,
  StopOutlined,
} from '@ant-design/icons';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { organizationApi } from './api';
import { permissionsApi } from '@/features/permissions/api';
import type { UserSummaryDto } from './types';
import { useAuth } from '@/app/AuthContext';
import { BUTTON_CODES } from './buttonCodes';
import { flattenDepartments } from './departmentUtils';
import { formatDateTime, validatePasswordComplexity } from '@/shared/format';
import { usersKeys, departmentsKeys } from './queryKeys';
import { rolesKeys } from '@/features/permissions/queryKeys';

interface UserFormValues {
  userName: string;
  displayName: string;
  email: string;
  departmentId?: string | null;
  initialPassword?: string;
}

export const UsersPage: React.FC = () => {
  const { message } = AntdApp.useApp();
  const { user: currentUser, hasPermission, hasButton, refreshUser } = useAuth();
  const canManage = hasPermission('users.manage');
  const canCreate = canManage && hasButton(BUTTON_CODES.USERS_CREATE);
  const canEdit = canManage && hasButton(BUTTON_CODES.USERS_EDIT);
  const canAssignRoles = canManage && hasButton(BUTTON_CODES.USERS_ASSIGN_ROLES);
  const canToggle = canManage && hasButton(BUTTON_CODES.USERS_TOGGLE);
  const canReadRoles = hasPermission('roles.read');
  const hasRowActions = canEdit || canAssignRoles || canToggle;
  const qc = useQueryClient();

  const [page, setPage] = useState(1);
  const [pageSize, setPageSize] = useState(20);
  const [keyword, setKeyword] = useState('');
  const [departmentId, setDepartmentId] = useState<string | undefined>();

  const [userModalOpen, setUserModalOpen] = useState(false);
  const [editingUser, setEditingUser] = useState<UserSummaryDto | null>(null);
  const [userForm] = Form.useForm<UserFormValues>();

  const [rolesModalUser, setRolesModalUser] = useState<UserSummaryDto | null>(null);
  const [draftRoleIds, setDraftRoleIds] = useState<string[] | null>(null);

  const listParams = useMemo(
    () => ({ page, pageSize, keyword: keyword || undefined, departmentId }),
    [page, pageSize, keyword, departmentId],
  );

  const usersQuery = useQuery({
    queryKey: usersKeys.list(listParams),
    queryFn: ({ signal }) => organizationApi.listUsers(listParams, signal),
  });

  const deptQuery = useQuery({
    queryKey: departmentsKeys.tree,
    queryFn: ({ signal }) => organizationApi.getDepartmentTree(signal),
    enabled: hasPermission('departments.read'),
  });

  // Load roles on demand when role-assignment modal is open
  const rolesQuery = useQuery({
    queryKey: rolesKeys.all,
    queryFn: ({ signal }) => permissionsApi.listRoles(signal),
    enabled: Boolean(rolesModalUser) && canManage && canReadRoles,
  });

  // Safely initialize userForm only after Modal mounts the Form instance
  useEffect(() => {
    if (!userModalOpen) return;
    if (editingUser) {
      userForm.setFieldsValue({
        userName: editingUser.userName,
        displayName: editingUser.displayName,
        email: editingUser.email ?? '',
        departmentId: editingUser.departmentId ?? null,
      });
    } else {
      userForm.resetFields();
    }
  }, [userModalOpen, editingUser, userForm]);

  // Derive role selection from loaded catalog until user edits it (avoids effect-setState and async race)
  const rolesReady = Boolean(rolesModalUser && rolesQuery.data);
  const effectiveRoleIds = useMemo(() => {
    if (draftRoleIds !== null) return draftRoleIds;
    if (!rolesModalUser || !rolesQuery.data) return [];
    return rolesQuery.data
      .filter((r) => rolesModalUser.roles.includes(r.name))
      .map((r) => r.id);
  }, [draftRoleIds, rolesModalUser, rolesQuery.data]);

  const deptOptions = useMemo(
    () => flattenDepartments(deptQuery.data ?? []).map((opt) => ({ label: opt.label, value: opt.value })),
    [deptQuery.data],
  );

  const saveUserMutation = useMutation({
    mutationFn: async ({ values, editingId }: { values: UserFormValues; editingId?: string }) => {
      if (editingId) {
        return organizationApi.updateUser(editingId, {
          displayName: values.displayName.trim(),
          email: values.email.trim(),
          departmentId: values.departmentId ?? null,
        });
      }
      return organizationApi.createUser({
        userName: values.userName.trim(),
        displayName: values.displayName.trim(),
        email: values.email.trim(),
        departmentId: values.departmentId ?? null,
        initialPassword: values.initialPassword ?? '',
      });
    },
    onSuccess: async (_, variables) => {
      message.success(variables.editingId ? '用户信息已更新' : '用户已创建');
      setUserModalOpen(false);
      setEditingUser(null);
      userForm.resetFields();
      await qc.invalidateQueries({ queryKey: usersKeys.all });
      if (variables.editingId && variables.editingId === currentUser?.id) {
        await refreshUser();
      }
    },
  });

  const toggleStatusMutation = useMutation({
    mutationFn: (u: UserSummaryDto) =>
      u.isActive ? organizationApi.disableUser(u.id) : organizationApi.enableUser(u.id),
    onSuccess: async (_, u) => {
      message.success(u.isActive ? '账号已禁用并撤销旧会话' : '账号已启用');
      await qc.invalidateQueries({ queryKey: usersKeys.all });
    },
  });

  const assignRolesMutation = useMutation({
    mutationFn: ({ userId, roleIds }: { userId: string; roleIds: string[] }) =>
      organizationApi.updateUserRoles(userId, { roleIds }),
    onSuccess: async () => {
      message.success('用户角色已更新');
      setRolesModalUser(null);
      setDraftRoleIds(null);
      await qc.invalidateQueries({ queryKey: usersKeys.all });
    },
  });

  const openCreate = useCallback(() => {
    setEditingUser(null);
    setUserModalOpen(true);
  }, []);

  const openEdit = useCallback((u: UserSummaryDto) => {
    setEditingUser(u);
    setUserModalOpen(true);
  }, []);

  const openRolesModal = useCallback((u: UserSummaryDto) => {
    setRolesModalUser(u);
    setDraftRoleIds(null);
  }, []);

  const handleSaveUser = async () => {
    try {
      const vals = await userForm.validateFields();
      saveUserMutation.mutate({ values: vals, editingId: editingUser?.id });
    } catch {
      // Validation errors rendered inline by Form
    }
  };

  const columns = useMemo<ColumnsType<UserSummaryDto>>(
    () => [
      { title: '用户名', dataIndex: 'userName', key: 'userName', width: 140 },
      { title: '姓名', dataIndex: 'displayName', key: 'displayName', width: 130 },
      { title: '邮箱', dataIndex: 'email', key: 'email', width: 200, ellipsis: true, render: (v) => v || '-' },
      { title: '所属部门', dataIndex: 'departmentName', key: 'departmentName', width: 140, render: (v) => v || '-' },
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
      ...(hasRowActions
        ? [
            {
              title: '操作',
              key: 'actions',
              width: 240,
              fixed: 'right' as const,
              render: (_: unknown, record: UserSummaryDto) => (
                <Space size="small">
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
          ]
        : []),
    ],
    [canAssignRoles, canEdit, canReadRoles, canToggle, currentUser?.id, hasRowActions, openEdit, openRolesModal, toggleStatusMutation],
  );

  return (
    <Space direction="vertical" size="middle" style={{ width: '100%' }}>
      <div
        style={{
          display: 'flex',
          justifyContent: 'space-between',
          alignItems: 'center',
          flexWrap: 'wrap',
          gap: 12,
        }}
      >
        <Typography.Title level={4} style={{ margin: 0 }}>
          用户管理
        </Typography.Title>
        <Space>
          <Button
            icon={<ReloadOutlined />}
            onClick={() => void usersQuery.refetch()}
            loading={usersQuery.isFetching}
          >
            刷新
          </Button>
          {canCreate && (
            <Button type="primary" icon={<PlusOutlined />} onClick={openCreate}>
              新建用户
            </Button>
          )}
        </Space>
      </div>

      <Space wrap>
        <Input.Search
          allowClear
          placeholder="搜索用户名 / 姓名"
          style={{ width: 260 }}
          onSearch={(val) => {
            setKeyword(val.trim());
            setPage(1);
          }}
        />
        <Select
          allowClear
          placeholder="按部门筛选"
          style={{ width: 200 }}
          value={departmentId}
          options={deptOptions}
          onChange={(val) => {
            setDepartmentId(val);
            setPage(1);
          }}
        />
      </Space>

      {usersQuery.isError && (
        <Alert
          type="error"
          showIcon
          message="用户列表加载失败"
          description={usersQuery.error instanceof Error ? usersQuery.error.message : '请稍后重试'}
        />
      )}

      <Table<UserSummaryDto>
        rowKey="id"
        columns={columns}
        dataSource={usersQuery.data?.items ?? []}
        loading={usersQuery.isLoading}
        scroll={{ x: 1050 }}
        locale={{ emptyText: <Empty description="暂无用户数据" /> }}
        pagination={{
          current: page,
          pageSize,
          total: usersQuery.data?.total ?? 0,
          showSizeChanger: true,
          showTotal: (t) => `共 ${t} 位用户`,
          onChange: (p, ps) => {
            setPage(p);
            setPageSize(ps);
          },
        }}
      />

      <Modal
        title={editingUser ? '编辑用户' : '新建用户'}
        open={userModalOpen}
        onOk={() => void handleSaveUser()}
        onCancel={() => {
          setUserModalOpen(false);
          setEditingUser(null);
        }}
        confirmLoading={saveUserMutation.isPending}
        okText="保存"
        cancelText="取消"
        destroyOnHidden
      >
        <Form form={userForm} layout="vertical">
          <Form.Item
            label="用户名"
            name="userName"
            rules={[{ required: true, message: '请输入用户名' }]}
          >
            <Input disabled={Boolean(editingUser)} placeholder="例如：zhangsan" />
          </Form.Item>
          <Form.Item
            label="显示姓名"
            name="displayName"
            rules={[{ required: true, message: '请输入姓名' }]}
          >
            <Input placeholder="例如：张三" />
          </Form.Item>
          <Form.Item
            label="邮箱"
            name="email"
            rules={[
              { required: true, message: '请输入邮箱地址' },
              { type: 'email', message: '请输入有效的邮箱格式' },
            ]}
          >
            <Input placeholder="例如：zhangsan@company.local" />
          </Form.Item>
          <Form.Item label="主部门" name="departmentId">
            <Select allowClear placeholder="选择主部门" options={deptOptions} />
          </Form.Item>
          {!editingUser && (
            <Form.Item
              label="初始密码"
              name="initialPassword"
              extra="至少 8 位，需同时包含大写字母、小写字母与数字"
              rules={[
                { required: true, message: '请设置初始密码' },
                { validator: (_, value: string | undefined) => validatePasswordComplexity(value) },
              ]}
            >
              <Input.Password placeholder="至少 8 位，包含大小写字母与数字" />
            </Form.Item>
          )}
        </Form>
      </Modal>

      <Modal
        title={`分配角色：${rolesModalUser?.displayName ?? ''}`}
        open={Boolean(rolesModalUser)}
        onOk={() => {
          if (rolesModalUser && rolesReady) {
            assignRolesMutation.mutate({ userId: rolesModalUser.id, roleIds: effectiveRoleIds });
          }
        }}
        onCancel={() => {
          setRolesModalUser(null);
          setDraftRoleIds(null);
        }}
        confirmLoading={assignRolesMutation.isPending}
        okButtonProps={{ disabled: !rolesReady || rolesQuery.isLoading || rolesQuery.isError }}
        okText="保存角色"
        cancelText="取消"
        destroyOnHidden
      >
        <Alert
          type="info"
          showIcon
          style={{ marginBottom: 16 }}
          message="角色变更将记录审计日志并实时失效权限缓存；不可修改本人角色或移除最后一名有效系统管理员。"
        />
        {rolesQuery.isError && (
          <Alert
            type="error"
            showIcon
            style={{ marginBottom: 12 }}
            message="角色列表加载失败，暂不可保存"
          />
        )}
        <Select
          mode="multiple"
          style={{ width: '100%' }}
          placeholder="选择要分配的角色"
          loading={rolesQuery.isLoading}
          disabled={!rolesReady}
          value={effectiveRoleIds}
          onChange={setDraftRoleIds}
          options={(rolesQuery.data ?? []).map((r) => ({
            label: `${r.name}${r.description ? ` (${r.description})` : ''}`,
            value: r.id,
          }))}
        />
      </Modal>
    </Space>
  );
};
