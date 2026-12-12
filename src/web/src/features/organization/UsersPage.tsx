import React, { useMemo, useState } from 'react';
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
import { organizationApi, permissionsApi } from '@/api/endpoints';
import type { DepartmentNode, UserSummaryDto } from '@/api/types';
import { formatDateTime } from '@/shared/format';

function flattenDepts(nodes: DepartmentNode[], prefix = ''): { label: string; value: string }[] {
  const out: { label: string; value: string }[] = [];
  for (const n of nodes) {
    out.push({ label: `${prefix}${n.name}`, value: n.id });
    if (n.children?.length) {
      out.push(...flattenDepts(n.children, `${prefix}　`));
    }
  }
  return out;
}

export const UsersPage: React.FC = () => {
  const { message } = AntdApp.useApp();
  const qc = useQueryClient();

  const [page, setPage] = useState(1);
  const [pageSize, setPageSize] = useState(20);
  const [keyword, setKeyword] = useState('');
  const [departmentId, setDepartmentId] = useState<string | undefined>();

  const [userModalOpen, setUserModalOpen] = useState(false);
  const [editingUser, setEditingUser] = useState<UserSummaryDto | null>(null);
  const [userForm] = Form.useForm<{
    userName: string;
    displayName: string;
    email?: string;
    employeeCode?: string;
    departmentId?: string | null;
    initialPassword?: string;
  }>();

  const [rolesModalUser, setRolesModalUser] = useState<UserSummaryDto | null>(null);
  const [selectedRoleIds, setSelectedRoleIds] = useState<string[]>([]);

  const usersQuery = useQuery({
    queryKey: ['users', { page, pageSize, keyword, departmentId }],
    queryFn: ({ signal }) =>
      organizationApi.listUsers({ page, pageSize, keyword: keyword || undefined, departmentId }, signal),
  });

  const deptQuery = useQuery({
    queryKey: ['departments', 'tree'],
    queryFn: ({ signal }) => organizationApi.getDepartmentTree(signal),
  });

  const rolesQuery = useQuery({
    queryKey: ['roles'],
    queryFn: ({ signal }) => permissionsApi.listRoles(signal),
  });

  const deptOptions = useMemo(() => flattenDepts(deptQuery.data ?? []), [deptQuery.data]);

  const saveUserMutation = useMutation({
    mutationFn: async (values: {
      userName: string;
      displayName: string;
      email?: string;
      employeeCode?: string;
      departmentId?: string | null;
      initialPassword?: string;
    }) => {
      if (editingUser) {
        return organizationApi.updateUser(editingUser.id, {
          displayName: values.displayName.trim(),
          email: values.email?.trim() || undefined,
          employeeCode: values.employeeCode?.trim() || undefined,
          departmentId: values.departmentId ?? null,
        });
      }
      return organizationApi.createUser({
        userName: values.userName.trim(),
        displayName: values.displayName.trim(),
        email: values.email?.trim() || undefined,
        employeeCode: values.employeeCode?.trim() || undefined,
        departmentId: values.departmentId ?? null,
        initialPassword: values.initialPassword,
      });
    },
    onSuccess: async () => {
      message.success(editingUser ? '用户信息已更新' : '用户已创建');
      setUserModalOpen(false);
      setEditingUser(null);
      userForm.resetFields();
      await qc.invalidateQueries({ queryKey: ['users'] });
    },
  });

  const toggleStatusMutation = useMutation({
    mutationFn: (u: UserSummaryDto) =>
      u.isActive ? organizationApi.disableUser(u.id) : organizationApi.enableUser(u.id),
    onSuccess: async (_, u) => {
      message.success(u.isActive ? '账号已禁用并撤销旧会话' : '账号已启用');
      await qc.invalidateQueries({ queryKey: ['users'] });
    },
  });

  const assignRolesMutation = useMutation({
    mutationFn: ({ userId, roleIds }: { userId: string; roleIds: string[] }) =>
      organizationApi.updateUserRoles(userId, { roleIds }),
    onSuccess: async () => {
      message.success('用户角色已更新');
      setRolesModalUser(null);
      await qc.invalidateQueries({ queryKey: ['users'] });
    },
  });

  const openCreate = () => {
    setEditingUser(null);
    userForm.resetFields();
    setUserModalOpen(true);
  };

  const openEdit = (u: UserSummaryDto) => {
    setEditingUser(u);
    userForm.setFieldsValue({
      userName: u.userName,
      displayName: u.displayName,
      email: u.email ?? undefined,
      employeeCode: u.employeeCode ?? undefined,
      departmentId: u.departmentId ?? null,
    });
    setUserModalOpen(true);
  };

  const openRolesModal = (u: UserSummaryDto) => {
    setRolesModalUser(u);
    const currentIds = (rolesQuery.data ?? [])
      .filter((r) => u.roles.includes(r.name))
      .map((r) => r.id);
    setSelectedRoleIds(currentIds);
  };

  const columns: ColumnsType<UserSummaryDto> = [
    { title: '用户名', dataIndex: 'userName', key: 'userName', width: 140 },
    { title: '姓名', dataIndex: 'displayName', key: 'displayName', width: 130 },
    { title: '工号', dataIndex: 'employeeCode', key: 'employeeCode', width: 110, render: (v) => v || '-' },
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
    {
      title: '操作',
      key: 'actions',
      width: 240,
      fixed: 'right',
      render: (_, record) => (
        <Space size="small">
          <Button type="link" size="small" icon={<EditOutlined />} onClick={() => openEdit(record)}>
            编辑
          </Button>
          <Button
            type="link"
            size="small"
            icon={<SafetyOutlined />}
            onClick={() => openRolesModal(record)}
          >
            角色
          </Button>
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
        </Space>
      ),
    },
  ];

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
          <Button type="primary" icon={<PlusOutlined />} onClick={openCreate}>
            新建用户
          </Button>
        </Space>
      </div>

      <Space wrap>
        <Input.Search
          allowClear
          placeholder="搜索用户名 / 姓名 / 工号"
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
        onOk={async () => {
          const vals = await userForm.validateFields();
          saveUserMutation.mutate(vals);
        }}
        onCancel={() => {
          setUserModalOpen(false);
          setEditingUser(null);
        }}
        confirmLoading={saveUserMutation.isPending}
        okText="保存"
        cancelText="取消"
        destroyOnClose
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
          <Form.Item label="工号" name="employeeCode">
            <Input placeholder="例如：EMP-1001" />
          </Form.Item>
          <Form.Item label="邮箱" name="email">
            <Input placeholder="例如：zhangsan@company.local" />
          </Form.Item>
          <Form.Item label="主部门" name="departmentId">
            <Select allowClear placeholder="选择主部门" options={deptOptions} />
          </Form.Item>
          {!editingUser && (
            <Form.Item
              label="初始密码"
              name="initialPassword"
              rules={[
                { required: true, message: '请设置初始密码' },
                { min: 8, message: '密码至少 8 位' },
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
          if (rolesModalUser) {
            assignRolesMutation.mutate({ userId: rolesModalUser.id, roleIds: selectedRoleIds });
          }
        }}
        onCancel={() => setRolesModalUser(null)}
        confirmLoading={assignRolesMutation.isPending}
        okText="保存角色"
        cancelText="取消"
        destroyOnClose
      >
        <Alert
          type="info"
          showIcon
          style={{ marginBottom: 16 }}
          message="角色变更将记录审计日志并实时失效权限缓存；不可移除最后一名有效系统管理员。"
        />
        <Select
          mode="multiple"
          style={{ width: '100%' }}
          placeholder="选择要分配的角色"
          value={selectedRoleIds}
          onChange={setSelectedRoleIds}
          options={(rolesQuery.data ?? []).map((r) => ({
            label: `${r.name}${r.description ? ` (${r.description})` : ''}`,
            value: r.id,
          }))}
        />
      </Modal>
    </Space>
  );
};
