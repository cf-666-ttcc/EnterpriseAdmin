import React, { useCallback, useEffect, useMemo, useState } from 'react';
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
import { useAuth } from '@/app/AuthContext';
import type {
  DataScopeType,
  PermissionCatalogItem,
  RoleDto,
  RolePermissionGrantDto,
} from '@/api/types';
import { flattenDepartments } from '@/shared/departmentUtils';
import { queryKeys } from '@/shared/queryKeys';

const SCOPE_OPTIONS: { label: string; value: DataScopeType }[] = [
  { label: '仅本人 (Self)', value: 'Self' },
  { label: '本部门 (Department)', value: 'Department' },
  { label: '指定部门 (Specific)', value: 'SpecificDepartments' },
  { label: '全公司 (Company)', value: 'Company' },
];

export const RolesPage: React.FC = () => {
  const { message } = AntdApp.useApp();
  const { user: currentUser, hasPermission } = useAuth();
  const canManage = hasPermission('roles.manage');
  const qc = useQueryClient();

  const [roleModalOpen, setRoleModalOpen] = useState(false);
  const [editingRole, setEditingRole] = useState<RoleDto | null>(null);
  const [roleForm] = Form.useForm<{ name: string; description?: string }>();

  const [grantRole, setGrantRole] = useState<RoleDto | null>(null);
  const [draftGrants, setDraftGrants] = useState<Record<string, RolePermissionGrantDto>>({});

  const rolesQuery = useQuery({
    queryKey: queryKeys.roles.all,
    queryFn: ({ signal }) => permissionsApi.listRoles(signal),
  });

  // Load static permission catalog and department tree on-demand when grant drawer opens
  const catalogQuery = useQuery({
    queryKey: queryKeys.roles.catalog,
    queryFn: ({ signal }) => permissionsApi.getCatalog(signal),
    enabled: Boolean(grantRole),
    staleTime: Infinity,
  });

  const deptQuery = useQuery({
    queryKey: queryKeys.departments.tree,
    queryFn: ({ signal }) => organizationApi.getDepartmentTree(signal),
    enabled: Boolean(grantRole) && hasPermission('departments.read'),
  });

  useEffect(() => {
    if (!roleModalOpen) return;
    if (editingRole) {
      roleForm.setFieldsValue({
        name: editingRole.name,
        description: editingRole.description ?? '',
      });
    } else {
      roleForm.resetFields();
    }
  }, [roleModalOpen, editingRole, roleForm]);

  const deptOptions = useMemo(
    () => flattenDepartments(deptQuery.data ?? []).map((opt) => ({ label: opt.label, value: opt.value })),
    [deptQuery.data],
  );

  const isEditingOwnRole = useMemo(
    () => Boolean(grantRole && currentUser?.roles.some((r) => r.toLowerCase() === grantRole.name.toLowerCase())),
    [currentUser?.roles, grantRole],
  );
  const isGrantReadOnly = !canManage || Boolean(grantRole?.isSystemProtected) || isEditingOwnRole;

  const saveRoleMutation = useMutation({
    mutationFn: ({
      values,
      targetRole,
    }: {
      values: { name: string; description?: string };
      targetRole: RoleDto | null;
    }) =>
      targetRole
        ? permissionsApi.updateRole(targetRole.id, {
            description: values.description,
            rowVersion: targetRole.rowVersion,
          })
        : permissionsApi.createRole(values),
    onSuccess: async (_, variables) => {
      message.success(variables.targetRole ? '角色已更新' : '角色已创建');
      setRoleModalOpen(false);
      setEditingRole(null);
      roleForm.resetFields();
      await qc.invalidateQueries({ queryKey: queryKeys.roles.all });
    },
  });

  const saveGrantsMutation = useMutation({
    mutationFn: ({
      roleId,
      rowVersion,
      grants,
    }: {
      roleId: string;
      rowVersion: string;
      grants: RolePermissionGrantDto[];
    }) => permissionsApi.updateRoleGrants(roleId, { rowVersion, grants }),
    onSuccess: async () => {
      message.success('权限与数据范围配置已保存');
      setGrantRole(null);
      await qc.invalidateQueries({ queryKey: queryKeys.roles.all });
    },
  });

  const openGrantDrawer = useCallback((role: RoleDto) => {
    setGrantRole(role);
    const map: Record<string, RolePermissionGrantDto> = {};
    for (const g of role.grants ?? []) {
      map[g.permissionCode] = { ...g };
    }
    setDraftGrants(map);
  }, []);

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

  const handleSaveRole = async () => {
    try {
      const vals = await roleForm.validateFields();
      saveRoleMutation.mutate({ values: vals, targetRole: editingRole });
    } catch {
      // Validation errors rendered inline by Form
    }
  };

  const handleSaveGrants = () => {
    if (!grantRole) return;
    const grantsList = Object.values(draftGrants);
    const invalidSpecific = grantsList.find(
      (g) => g.scopeType === 'SpecificDepartments' && g.specificDepartmentIds.length === 0,
    );
    if (invalidSpecific) {
      message.warning(`权限「${invalidSpecific.permissionCode}」选择指定部门范围时，请至少选择一个部门`);
      return;
    }
    saveGrantsMutation.mutate({
      roleId: grantRole.id,
      rowVersion: grantRole.rowVersion,
      grants: grantsList,
    });
  };

  const roleColumns = useMemo<ColumnsType<RoleDto>>(
    () => [
      { title: '角色名称', dataIndex: 'name', key: 'name', width: 180 },
      { title: '描述', dataIndex: 'description', key: 'description', render: (v) => v || '-' },
      {
        title: '类型',
        dataIndex: 'isSystemProtected',
        key: 'isSystemProtected',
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
            {canManage && (
              <Button
                type="link"
                size="small"
                icon={<EditOutlined />}
                disabled={record.isSystemProtected}
                onClick={() => {
                  setEditingRole(record);
                  setRoleModalOpen(true);
                }}
              >
                编辑
              </Button>
            )}
            <Button
              type="link"
              size="small"
              icon={<SafetyCertificateOutlined />}
              onClick={() => openGrantDrawer(record)}
            >
              {canManage ? '配置权限与范围' : '查看权限与范围'}
            </Button>
          </Space>
        ),
      },
    ],
    [canManage, openGrantDrawer],
  );

  const catalogColumns = useMemo<ColumnsType<PermissionCatalogItem>>(
    () => [
      {
        title: '启用',
        key: 'enabled',
        width: 70,
        render: (_, item) => (
          <Checkbox
            checked={Boolean(draftGrants[item.code])}
            disabled={isGrantReadOnly}
            onChange={(e) => {
              setDraftGrants((prev) => {
                const next = { ...prev };
                if (e.target.checked) {
                  next[item.code] = {
                    permissionCode: item.code,
                    // Non-scoped permissions (e.g. audit.read, roles.manage) only support Company scope
                    scopeType: item.supportsDataScope ? 'Self' : 'Company',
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
              disabled={isGrantReadOnly}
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
                  disabled={isGrantReadOnly}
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
                  disabled={isGrantReadOnly}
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
    ],
    [deptOptions, draftGrants, isGrantReadOnly],
  );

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
          {canManage && (
            <Button
              type="primary"
              icon={<PlusOutlined />}
              onClick={() => {
                setEditingRole(null);
                setRoleModalOpen(true);
              }}
            >
              新建角色
            </Button>
          )}
        </Space>
      </div>

      {rolesQuery.isError && (
        <Alert
          type="error"
          showIcon
          message="角色列表加载失败"
          description={rolesQuery.error instanceof Error ? rolesQuery.error.message : '请稍后重试'}
        />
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
        onOk={() => void handleSaveRole()}
        onCancel={() => {
          setRoleModalOpen(false);
          setEditingRole(null);
        }}
        confirmLoading={saveRoleMutation.isPending}
        okText="保存"
        cancelText="取消"
        destroyOnHidden
      >
        <Form form={roleForm} layout="vertical">
          <Form.Item label="角色名称" name="name" rules={[{ required: true, message: '请输入角色名称' }]}>
            <Input disabled={Boolean(editingRole)} placeholder="例如：FinanceReviewer" />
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
            {canManage && (
              <Button
                type="primary"
                disabled={isGrantReadOnly || diffSummary.length === 0}
                loading={saveGrantsMutation.isPending}
                onClick={handleSaveGrants}
              >
                保存授权变更
              </Button>
            )}
          </Space>
        }
      >
        {grantRole?.isSystemProtected && (
          <Alert
            type="warning"
            showIcon
            style={{ marginBottom: 16 }}
            message="受保护的系统角色不可直接修改权限配置。"
          />
        )}

        {!grantRole?.isSystemProtected && isEditingOwnRole && (
          <Alert
            type="warning"
            showIcon
            style={{ marginBottom: 16 }}
            message="基于职责分离安全策略，禁止修改当前登录账号自身所持有角色的权限配置。"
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
