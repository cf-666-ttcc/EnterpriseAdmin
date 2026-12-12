import React, { useMemo, useState } from 'react';
import {
  Alert,
  App as AntdApp,
  Button,
  Checkbox,
  Drawer,
  Empty,
  Form,
  Input,
  Modal,
  Select,
  Space,
  Table,
  Tag,
  Typography,
} from 'antd';
import type { ColumnsType } from 'antd/es/table';
import { EditOutlined, PlusOutlined, ReloadOutlined, SafetyCertificateOutlined } from '@ant-design/icons';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { organizationApi, permissionsApi } from '@/api/endpoints';
import type {
  DataScopeType,
  DepartmentNode,
  PermissionCatalogItem,
  RoleDto,
  RolePermissionGrantDto,
} from '@/api/types';

const SCOPE_OPTIONS: { label: string; value: DataScopeType }[] = [
  { label: '仅本人 (Self)', value: 'Self' },
  { label: '本部门 (Department)', value: 'Department' },
  { label: '指定部门 (Specific)', value: 'SpecificDepartments' },
  { label: '全公司 (Company)', value: 'Company' },
];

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

export const RolesPage: React.FC = () => {
  const { message } = AntdApp.useApp();
  const qc = useQueryClient();

  const [roleModalOpen, setRoleModalOpen] = useState(false);
  const [editingRole, setEditingRole] = useState<RoleDto | null>(null);
  const [roleForm] = Form.useForm<{ name: string; description?: string }>();

  const [grantRole, setGrantRole] = useState<RoleDto | null>(null);
  const [draftGrants, setDraftGrants] = useState<Record<string, RolePermissionGrantDto>>({});

  const rolesQuery = useQuery({
    queryKey: ['roles'],
    queryFn: ({ signal }) => permissionsApi.listRoles(signal),
  });

  const catalogQuery = useQuery({
    queryKey: ['permissions', 'catalog'],
    queryFn: ({ signal }) => permissionsApi.getCatalog(signal),
  });

  const deptQuery = useQuery({
    queryKey: ['departments', 'tree'],
    queryFn: ({ signal }) => organizationApi.getDepartmentTree(signal),
  });

  const deptOptions = useMemo(() => flattenDepts(deptQuery.data ?? []), [deptQuery.data]);

  const saveRoleMutation = useMutation({
    mutationFn: (values: { name: string; description?: string }) =>
      editingRole
        ? permissionsApi.updateRole(editingRole.id, values)
        : permissionsApi.createRole(values),
    onSuccess: async () => {
      message.success(editingRole ? '角色已更新' : '角色已创建');
      setRoleModalOpen(false);
      setEditingRole(null);
      roleForm.resetFields();
      await qc.invalidateQueries({ queryKey: ['roles'] });
    },
  });

  const saveGrantsMutation = useMutation({
    mutationFn: ({ roleId, rowVersion, grants }: { roleId: string; rowVersion: string; grants: RolePermissionGrantDto[] }) =>
      permissionsApi.updateRoleGrants(roleId, { rowVersion, grants }),
    onSuccess: async () => {
      message.success('权限与数据范围配置已保存');
      setGrantRole(null);
      await qc.invalidateQueries({ queryKey: ['roles'] });
    },
  });

  const openGrantDrawer = (role: RoleDto) => {
    setGrantRole(role);
    const map: Record<string, RolePermissionGrantDto> = {};
    for (const g of role.grants ?? []) {
      map[g.permissionCode] = { ...g };
    }
    setDraftGrants(map);
  };

  const diffSummary = useMemo(() => {
    if (!grantRole) return [];
    const origMap = new Map((grantRole.grants ?? []).map((g) => [g.permissionCode, g]));
    const diffs: string[] = [];
    for (const [code, next] of Object.entries(draftGrants)) {
      const prev = origMap.get(code);
      if (!prev) {
        diffs.push(`+ 新增权限 ${code} (${next.scopeType})`);
      } else if (
        prev.scopeType !== next.scopeType ||
        prev.includeSubDepartments !== next.includeSubDepartments ||
        prev.specificDepartmentIds.join(',') !== next.specificDepartmentIds.join(',')
      ) {
        diffs.push(`~ 变更范围 ${code}: ${prev.scopeType} → ${next.scopeType}`);
      }
    }
    for (const prev of grantRole.grants ?? []) {
      if (!draftGrants[prev.permissionCode]) {
        diffs.push(`- 移除权限 ${prev.permissionCode}`);
      }
    }
    return diffs;
  }, [grantRole, draftGrants]);

  const roleColumns: ColumnsType<RoleDto> = [
    { title: '角色名称', dataIndex: 'name', key: 'name', width: 180 },
    { title: '描述', dataIndex: 'description', key: 'description', render: (v) => v || '-' },
    {
      title: '类型',
      dataIndex: 'isSystem',
      key: 'isSystem',
      width: 110,
      render: (isSys: boolean) => (
        <Tag color={isSys ? 'purple' : 'default'}>{isSys ? '系统角色' : '自定义'}</Tag>
      ),
    },
    {
      title: '已授权限数',
      key: 'grantCount',
      width: 120,
      render: (_, r) => `${r.grants?.length ?? 0} 项`,
    },
    {
      title: '操作',
      key: 'actions',
      width: 220,
      render: (_, record) => (
        <Space size="small">
          <Button
            type="link"
            size="small"
            icon={<EditOutlined />}
            disabled={record.isSystem}
            onClick={() => {
              setEditingRole(record);
              roleForm.setFieldsValue({ name: record.name, description: record.description ?? '' });
              setRoleModalOpen(true);
            }}
          >
            编辑
          </Button>
          <Button
            type="link"
            size="small"
            icon={<SafetyCertificateOutlined />}
            onClick={() => openGrantDrawer(record)}
          >
            配置权限与范围
          </Button>
        </Space>
      ),
    },
  ];

  const catalogColumns: ColumnsType<PermissionCatalogItem> = [
    {
      title: '启用',
      key: 'enabled',
      width: 70,
      render: (_, item) => (
        <Checkbox
          checked={Boolean(draftGrants[item.code])}
          disabled={grantRole?.isSystem}
          onChange={(e) => {
            setDraftGrants((prev) => {
              const next = { ...prev };
              if (e.target.checked) {
                next[item.code] = {
                  permissionCode: item.code,
                  scopeType: 'Self',
                  includeSubDepartments: false,
                  specificDepartmentIds: [],
                };
              } else {
                delete next[item.code];
              }
              return next;
            });
          }}
        />
      ),
    },
    { title: '权限码', dataIndex: 'code', key: 'code', width: 180 },
    { title: '名称', dataIndex: 'displayName', key: 'displayName', width: 150 },
    {
      title: '数据范围',
      key: 'scope',
      width: 200,
      render: (_, item) => {
        const g = draftGrants[item.code];
        if (!g || !item.supportsDataScope) return <Typography.Text type="secondary">-</Typography.Text>;
        return (
          <Select
            size="small"
            style={{ width: 180 }}
            value={g.scopeType}
            disabled={grantRole?.isSystem}
            options={SCOPE_OPTIONS}
            onChange={(scopeType) =>
              setDraftGrants((prev) => ({
                ...prev,
                [item.code]: { ...g, scopeType },
              }))
            }
          />
        );
      },
    },
    {
      title: '含下级部门 / 指定部门',
      key: 'subAndSpecific',
      render: (_, item) => {
        const g = draftGrants[item.code];
        if (!g || !item.supportsDataScope) return null;
        return (
          <Space direction="vertical" size={4} style={{ width: '100%' }}>
            {(g.scopeType === 'Department' || g.scopeType === 'SpecificDepartments') && (
              <Checkbox
                checked={g.includeSubDepartments}
                disabled={grantRole?.isSystem}
                onChange={(e) =>
                  setDraftGrants((prev) => ({
                    ...prev,
                    [item.code]: { ...g, includeSubDepartments: e.target.checked },
                  }))
                }
              >
                包含下级部门
              </Checkbox>
            )}
            {g.scopeType === 'SpecificDepartments' && (
              <Select
                mode="multiple"
                size="small"
                style={{ width: '100%', minWidth: 200 }}
                placeholder="选择指定部门"
                disabled={grantRole?.isSystem}
                value={g.specificDepartmentIds}
                options={deptOptions}
                onChange={(ids) =>
                  setDraftGrants((prev) => ({
                    ...prev,
                    [item.code]: { ...g, specificDepartmentIds: ids },
                  }))
                }
              />
            )}
          </Space>
        );
      },
    },
  ];

  return (
    <Space direction="vertical" size="middle" style={{ width: '100%' }}>
      <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', flexWrap: 'wrap', gap: 12 }}>
        <Typography.Title level={4} style={{ margin: 0 }}>
          角色与权限管理
        </Typography.Title>
        <Space>
          <Button icon={<ReloadOutlined />} onClick={() => void rolesQuery.refetch()} loading={rolesQuery.isFetching}>
            刷新
          </Button>
          <Button
            type="primary"
            icon={<PlusOutlined />}
            onClick={() => {
              setEditingRole(null);
              roleForm.resetFields();
              setRoleModalOpen(true);
            }}
          >
            新建角色
          </Button>
        </Space>
      </div>

      {rolesQuery.isError && (
        <Alert type="error" showIcon message="角色列表加载失败" description={rolesQuery.error instanceof Error ? rolesQuery.error.message : '请稍后重试'} />
      )}

      <Table<RoleDto>
        rowKey="id"
        columns={roleColumns}
        dataSource={rolesQuery.data ?? []}
        loading={rolesQuery.isLoading}
        locale={{ emptyText: <Empty description="暂无角色" /> }}
        pagination={false}
      />

      <Modal
        title={editingRole ? '编辑角色' : '新建角色'}
        open={roleModalOpen}
        onOk={async () => {
          const vals = await roleForm.validateFields();
          saveRoleMutation.mutate(vals);
        }}
        onCancel={() => {
          setRoleModalOpen(false);
          setEditingRole(null);
        }}
        confirmLoading={saveRoleMutation.isPending}
        okText="保存"
        cancelText="取消"
        destroyOnClose
      >
        <Form form={roleForm} layout="vertical">
          <Form.Item label="角色名称" name="name" rules={[{ required: true, message: '请输入角色名称' }]}>
            <Input placeholder="例如：FinanceReviewer" />
          </Form.Item>
          <Form.Item label="角色描述" name="description">
            <Input.TextArea rows={3} placeholder="说明该角色的职责与适用范围" />
          </Form.Item>
        </Form>
      </Modal>

      <Drawer
        title={`权限与数据范围配置：${grantRole?.name ?? ''}`}
        width={900}
        open={Boolean(grantRole)}
        onClose={() => setGrantRole(null)}
        extra={
          <Space>
            <Button onClick={() => setGrantRole(null)}>取消</Button>
            <Button
              type="primary"
              disabled={grantRole?.isSystem || diffSummary.length === 0}
              loading={saveGrantsMutation.isPending}
              onClick={() => {
                if (grantRole) {
                  saveGrantsMutation.mutate({
                    roleId: grantRole.id,
                    rowVersion: grantRole.rowVersion,
                    grants: Object.values(draftGrants),
                  });
                }
              }}
            >
              保存授权变更
            </Button>
          </Space>
        }
      >
        {grantRole?.isSystem && (
          <Alert
            type="warning"
            showIcon
            style={{ marginBottom: 16 }}
            message="受保护的系统角色不可直接修改权限配置。"
          />
        )}

        {diffSummary.length > 0 && (
          <Alert
            type="info"
            showIcon
            style={{ marginBottom: 16 }}
            message={`待提交变更差异预览（共 ${diffSummary.length} 项）`}
            description={
              <ul style={{ margin: 0, paddingLeft: 18 }}>
                {diffSummary.map((line) => (
                  <li key={line}>{line}</li>
                ))}
              </ul>
            }
          />
        )}

        <Table<PermissionCatalogItem>
          rowKey="code"
          columns={catalogColumns}
          dataSource={catalogQuery.data ?? []}
          loading={catalogQuery.isLoading}
          pagination={false}
          size="small"
        />
      </Drawer>
    </Space>
  );
};
