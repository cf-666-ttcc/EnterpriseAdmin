import { PageContainer } from '@ant-design/pro-components/layout';
import { ProTable, type ProColumns } from '@ant-design/pro-components/table';
import { ModalForm, ProFormSelect, type ProFormInstance } from '@ant-design/pro-components/form';
import React, { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import {
  Alert,
  App as AntdApp,
  Button,
  Empty,
  Form,
  Input,
  Popconfirm,
  Select,
  Space,
  Tag,
  Typography,
} from 'antd';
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
import { applyApiFormError, formatApiErrorDescription } from '@/shared/formErrors';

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

  const formRef = useRef<ProFormInstance<{ keyword?: string; departmentId?: string }> | undefined>(undefined);
  const [page, setPage] = useState(1);
  const [pageSize, setPageSize] = useState(20);
  const [keyword, setKeyword] = useState('');
  const [departmentId, setDepartmentId] = useState<string | undefined>();

  const [userModalOpen, setUserModalOpen] = useState(false);
  const [editingUser, setEditingUser] = useState<UserSummaryDto | null>(null);
  const [userFormError, setUserFormError] = useState<string | null>(null);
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
  const rolesReady = canAssignRoles && canReadRoles && rolesQuery.isSuccess && Boolean(rolesModalUser);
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
      setUserFormError(null);
      setUserModalOpen(false);
      setEditingUser(null);
      userForm.resetFields();
      await qc.invalidateQueries({ queryKey: usersKeys.all });
      if (variables.editingId && variables.editingId === currentUser?.id) {
        await refreshUser();
      }
    },
    onError: (err) => {
      const applied = applyApiFormError(userForm, err, {
        validFields: new Set(['userName', 'displayName', 'email', 'departmentId', 'initialPassword']),
        fieldAlias: { password: 'initialPassword' },
        fallbackMessage: '保存用户失败',
      });
      setUserFormError(applied.bannerMessage);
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
    setUserFormError(null);
    setEditingUser(null);
    setUserModalOpen(true);
  }, []);

  const openEdit = useCallback((u: UserSummaryDto) => {
    setUserFormError(null);
    setEditingUser(u);
    setUserModalOpen(true);
  }, []);

  const openRolesModal = useCallback((u: UserSummaryDto) => {
    setRolesModalUser(u);
    setDraftRoleIds(null);
  }, []);

  const columns = useMemo<ProColumns<UserSummaryDto>[]>(
    () => [
      {
        title: '关键字',
        dataIndex: 'keyword',
        key: 'keyword',
        hideInTable: true,
        fieldProps: {
          placeholder: '搜索用户名 / 姓名',
          allowClear: true,
        },
      },
      { title: '用户名', dataIndex: 'userName', key: 'userName', width: 140, search: false },
      { title: '姓名', dataIndex: 'displayName', key: 'displayName', width: 130, search: false },
      { title: '邮箱', dataIndex: 'email', key: 'email', width: 200, ellipsis: true, search: false },
      {
        title: '所属部门',
        dataIndex: 'departmentId',
        key: 'departmentName',
        width: 140,
        valueType: 'select',
        fieldProps: {
          placeholder: '按部门筛选',
          allowClear: true,
          options: deptOptions,
        },
        render: (_, record) => record.departmentName || '-',
      },
      {
        title: '角色',
        dataIndex: 'roles',
        key: 'roles',
        search: false,
        render: (_, { roles }) =>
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
        search: false,
        render: (_, { isActive: active }) => (
          <Tag color={active ? 'success' : 'error'}>{active ? '启用' : '禁用'}</Tag>
        ),
      },
      {
        title: '创建时间',
        dataIndex: 'createdAtUtc',
        key: 'createdAtUtc',
        width: 170,
        search: false,
        render: (_, record) => formatDateTime(record.createdAtUtc),
      },
      ...(hasRowActions
        ? [
            {
              title: '操作',
              key: 'actions',
              width: 240,
              fixed: 'right' as const,
              search: false as const,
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
    [canAssignRoles, canEdit, canReadRoles, canToggle, currentUser?.id, deptOptions, hasRowActions, openEdit, openRolesModal, toggleStatusMutation],
  );

  return (
    <PageContainer
      title={<h1>用户管理</h1>}
      extra={
        <Space wrap>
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
      }
    >
      <div className="page-stack">
        {usersQuery.isError && (
          <Alert
            type="error"
            showIcon
            title="用户列表加载失败"
            description={formatApiErrorDescription(usersQuery.error)}
            action={
              <Button size="small" onClick={() => void usersQuery.refetch()}>
                重试
              </Button>
            }
          />
        )}

        <ProTable<UserSummaryDto, { keyword?: string; departmentId?: string }>
          headerTitle="用户列表"
          formRef={formRef}
          search={{
            labelWidth: 'auto',
            defaultCollapsed: false,
          }}
          options={{
            reload: () => void usersQuery.refetch(),
            density: true,
            setting: true,
          }}
          onSubmit={(values) => {
            setKeyword(typeof values.keyword === 'string' ? values.keyword.trim() : '');
            setDepartmentId(typeof values.departmentId === 'string' ? values.departmentId : undefined);
            setPage(1);
          }}
          onReset={() => {
            setKeyword('');
            setDepartmentId(undefined);
            setPage(1);
          }}
          rowKey="id"
          columns={columns}
          dataSource={usersQuery.data?.items ?? []}
          loading={usersQuery.isLoading || usersQuery.isFetching}
          scroll={{ x: 1050 }}
          locale={{ emptyText: <Empty description="暂无用户数据" /> }}
          pagination={{
            current: page,
            pageSize,
            total: usersQuery.data?.total ?? 0,
            showSizeChanger: true,
            pageSizeOptions: ['10', '20', '50', '100'],
            showTotal: (t) => `共 ${t} 位用户`,
            onChange: (p, ps) => {
              setPage(p);
              setPageSize(ps);
            },
          }}
        />

        <ModalForm<UserFormValues>
          title={editingUser ? '编辑用户' : '新建用户'}
          open={userModalOpen}
          form={userForm}
          width={520}
          modalProps={{
            okText: '保存',
            destroyOnHidden: true,
            onCancel: () => {
              setUserModalOpen(false);
              setEditingUser(null);
            },
          }}
          submitter={{ submitButtonProps: { loading: saveUserMutation.isPending } }}
          onFinish={async (vals) => {
            setUserFormError(null);
            saveUserMutation.mutate({ values: vals, editingId: editingUser?.id });
          }}
        >
          {userFormError && (
            <Alert type="error" showIcon title={userFormError} style={{ marginBottom: 16 }} />
          )}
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
        </ModalForm>

        <ModalForm
          title={`分配角色：${rolesModalUser?.displayName ?? ''}`}
          open={Boolean(rolesModalUser)}
          width={520}
          onFinish={async () => {
            if (rolesModalUser && rolesReady) {
              assignRolesMutation.mutate({ userId: rolesModalUser.id, roleIds: effectiveRoleIds });
            }
          }}
          modalProps={{
            okText: '保存角色',
            destroyOnHidden: true,
            onCancel: () => {
              setRolesModalUser(null);
              setDraftRoleIds(null);
            },
          }}
          submitter={{
            submitButtonProps: { disabled: !rolesReady, loading: assignRolesMutation.isPending },
          }}
        >
          <Alert
            type="info"
            showIcon
            style={{ marginBottom: 16 }}
            title="角色变更将记录审计日志并实时失效权限缓存；不可修改本人角色或移除最后一名有效系统管理员。"
          />
          {rolesQuery.isError && (
            <Alert
              type="error"
              showIcon
              style={{ marginBottom: 12 }}
              title="角色列表加载失败，暂不可保存"
            />
          )}
          <ProFormSelect<string[]>
            label="用户角色"
            mode="multiple"
            placeholder="搜索角色名称或描述"
            disabled={!rolesReady}
            fieldProps={{
              value: effectiveRoleIds,
              onChange: setDraftRoleIds,
              loading: rolesQuery.isLoading,
              showSearch: { optionFilterProp: 'label' },
            }}
            options={(rolesQuery.data ?? []).map((r) => ({
              label: `${r.name}${r.description ? ` (${r.description})` : ''}`,
              value: r.id,
            }))}
          />
        </ModalForm>
      </div>
    </PageContainer>
  );
};
