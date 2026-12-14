import React, { useCallback, useEffect, useMemo, useState } from 'react';
import {
  Alert,
  App as AntdApp,
  Button,
  Checkbox,
  Divider,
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
import {
  EditOutlined,
  PlusOutlined,
  ReloadOutlined,
  SafetyCertificateOutlined,
} from '@ant-design/icons';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { menusApi, permissionsApi } from './api';
import { organizationApi } from '@/features/organization/api';
import { useAuth } from '@/app/AuthContext';
import type {
  DataScopeType,
  MenuTreeNodeDto,
  PermissionCatalogItem,
  RoleDto,
  RolePermissionGrantDto,
} from './types';
import type { MenuNodeType } from '@/api/types';
import { BUTTON_CODES } from './buttonCodes';
import { flattenDepartments } from '@/features/organization/departmentUtils';
import { renderMenuIcon } from '@/shared/iconRegistry';
import {
  collectAllMenuIds,
  collectAncestorIds,
  collectSubtreeIds,
  indexMenuTree,
} from './menuTreeUtils';
import { rolesKeys, menusKeys } from './queryKeys';
import { departmentsKeys } from '@/features/organization/queryKeys';

const SCOPE_OPTIONS: { label: string; value: DataScopeType }[] = [
  { label: '仅本人 (Self)', value: 'Self' },
  { label: '本部门 (Department)', value: 'Department' },
  { label: '指定部门 (Specific)', value: 'SpecificDepartments' },
  { label: '全公司 (Company)', value: 'Company' },
];

const MENU_TYPE_TAG: Record<MenuNodeType, { label: string; color: string }> = {
  Directory: { label: '目录', color: 'blue' },
  Menu: { label: '菜单', color: 'green' },
  Button: { label: '按钮', color: 'orange' },
};

export const RolesPage: React.FC = () => {
  const { message } = AntdApp.useApp();
  const { user: currentUser, hasPermission, hasButton } = useAuth();
  const canManage = hasPermission('roles.manage');
  const canCreateRole = canManage && hasButton(BUTTON_CODES.ROLES_CREATE);
  const canEditRole = canManage && hasButton(BUTTON_CODES.ROLES_EDIT);
  const canGrantRole = canManage && hasButton(BUTTON_CODES.ROLES_GRANT);
  const qc = useQueryClient();

  const [roleModalOpen, setRoleModalOpen] = useState(false);
  const [editingRole, setEditingRole] = useState<RoleDto | null>(null);
  const [roleForm] = Form.useForm<{ name: string; description?: string }>();

  const [grantRole, setGrantRole] = useState<RoleDto | null>(null);
  const [draftGrants, setDraftGrants] = useState<Record<string, RolePermissionGrantDto>>({});
  const [draftMenuIds, setDraftMenuIds] = useState<Set<string>>(() => new Set());
  const [expandedMenuKeys, setExpandedMenuKeys] = useState<React.Key[] | null>(null);

  const rolesQuery = useQuery({
    queryKey: rolesKeys.all,
    queryFn: ({ signal }) => permissionsApi.listRoles(signal),
  });

  const catalogQuery = useQuery({
    queryKey: rolesKeys.catalog,
    queryFn: ({ signal }) => permissionsApi.getCatalog(signal),
    enabled: Boolean(grantRole),
    staleTime: Infinity,
  });

  const menuTreeQuery = useQuery({
    queryKey: menusKeys.tree,
    queryFn: ({ signal }) => menusApi.getTree(signal),
    enabled: Boolean(grantRole),
  });

  const deptQuery = useQuery({
    queryKey: departmentsKeys.tree,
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

  const menuTree = useMemo(() => menuTreeQuery.data ?? [], [menuTreeQuery.data]);
  const allMenuIds = useMemo(() => collectAllMenuIds(menuTree), [menuTree]);
  const menuById = useMemo(() => indexMenuTree(menuTree), [menuTree]);
  const subtreeIdsById = useMemo(() => {
    const map = new Map<string, string[]>();
    const walk = (nodes: readonly MenuTreeNodeDto[]) => {
      for (const n of nodes) {
        map.set(n.id, collectSubtreeIds(n));
        if (n.children.length > 0) walk(n.children);
      }
    };
    walk(menuTree);
    return map;
  }, [menuTree]);
  const catalogByCode = useMemo(
    () => new Map((catalogQuery.data ?? []).map((item) => [item.code, item])),
    [catalogQuery.data],
  );

  const effectiveExpandedMenuKeys = expandedMenuKeys ?? allMenuIds;

  const deptOptions = useMemo(
    () => flattenDepartments(deptQuery.data ?? []).map((opt) => ({ label: opt.label, value: opt.value })),
    [deptQuery.data],
  );

  const isEditingOwnRole = useMemo(
    () => Boolean(grantRole && currentUser?.roles.some((r) => r.toLowerCase() === grantRole.name.toLowerCase())),
    [currentUser?.roles, grantRole],
  );
  const isGrantReadOnly = !canGrantRole || Boolean(grantRole?.isSystemProtected) || isEditingOwnRole;

  /** Tracks which API permission codes are referenced by currently checked menu/button nodes. */
  const menuLinkedPermissionCodes = useMemo(() => {
    const linked = new Set<string>();
    for (const id of draftMenuIds) {
      const node = menuById.get(id);
      if (node?.permissionCode) {
        linked.add(node.permissionCode);
      }
    }
    return linked;
  }, [draftMenuIds, menuById]);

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
      await qc.invalidateQueries({ queryKey: rolesKeys.all });
    },
  });

  const saveGrantsMutation = useMutation({
    mutationFn: ({
      roleId,
      rowVersion,
      grants,
      menuIds,
    }: {
      roleId: string;
      rowVersion: string;
      grants: RolePermissionGrantDto[];
      menuIds: string[];
    }) => permissionsApi.updateRoleGrants(roleId, { rowVersion, grants, menuIds }),
    onSuccess: async () => {
      message.success('菜单按钮与权限范围配置已保存');
      setGrantRole(null);
      await qc.invalidateQueries({ queryKey: rolesKeys.all });
    },
  });

  const openGrantDrawer = useCallback((role: RoleDto) => {
    setGrantRole(role);
    const grantMap: Record<string, RolePermissionGrantDto> = {};
    for (const g of role.grants ?? []) {
      grantMap[g.permissionCode] = { ...g };
    }
    setDraftGrants(grantMap);
    setDraftMenuIds(new Set(role.menuIds ?? []));
    setExpandedMenuKeys(null);
  }, []);

  /**
   * Toggles a menu/button subtree and automatically synchronizes linked API permission grants.
   */
  const toggleMenuNode = useCallback(
    (node: MenuTreeNodeDto, checked: boolean) => {
      const subtreeIds = subtreeIdsById.get(node.id) ?? [node.id];
      const ancestors = collectAncestorIds(node.id, menuById);
      const nextMenuIds = new Set(draftMenuIds);

      if (checked) {
        for (const id of subtreeIds) {
          if (!menuById.get(id)?.isPublic) {
            nextMenuIds.add(id);
          }
        }
        for (const ancestorId of ancestors) {
          if (!menuById.get(ancestorId)?.isPublic) {
            nextMenuIds.add(ancestorId);
          }
        }
      } else {
        for (const id of subtreeIds) {
          nextMenuIds.delete(id);
        }
        // Auto-prune ancestor Directories that no longer have any checked descendant
        for (const ancestorId of ancestors) {
          const anc = menuById.get(ancestorId);
          if (anc?.type === 'Directory') {
            const descIds = (subtreeIdsById.get(ancestorId) ?? []).filter((id) => id !== ancestorId);
            if (!descIds.some((id) => nextMenuIds.has(id))) {
              nextMenuIds.delete(ancestorId);
            }
          }
        }
      }

      setDraftMenuIds(nextMenuIds);

      // Synchronize API grants for permission codes affected by this toggle
      const affectedCodes = new Set<string>();
      for (const id of subtreeIds) {
        const n = menuById.get(id);
        if (n?.permissionCode) affectedCodes.add(n.permissionCode);
      }
      for (const ancestorId of ancestors) {
        const anc = menuById.get(ancestorId);
        if (anc?.permissionCode) affectedCodes.add(anc.permissionCode);
      }

      if (affectedCodes.size === 0) return;

      const remainingLinkedCodes = new Set<string>();
      for (const id of nextMenuIds) {
        const n = menuById.get(id);
        if (n?.permissionCode) remainingLinkedCodes.add(n.permissionCode);
      }

      setDraftGrants((prev) => {
        const next = { ...prev };
        for (const code of affectedCodes) {
          if (remainingLinkedCodes.has(code)) {
            if (!next[code]) {
              const def = catalogByCode.get(code);
              next[code] = {
                permissionCode: code,
                scopeType: def?.supportsDataScope ? 'Self' : 'Company',
                includeSubDepartments: false,
                specificDepartmentIds: [],
              };
            }
          } else {
            delete next[code];
          }
        }
        return next;
      });
    },
    [catalogByCode, draftMenuIds, menuById, subtreeIdsById],
  );

  const handleSelectAllMenus = useCallback(
    (selectAll: boolean) => {
      if (!selectAll) {
        setDraftMenuIds(new Set());
        setDraftGrants({});
        return;
      }

      const assignableIds = allMenuIds.filter((id) => !menuById.get(id)?.isPublic);
      const nextMenus = new Set(assignableIds);
      setDraftMenuIds(nextMenus);
      setDraftGrants((prev) => {
        const next = { ...prev };
        for (const id of nextMenus) {
          const permCode = menuById.get(id)?.permissionCode;
          if (permCode && !next[permCode]) {
            const def = catalogByCode.get(permCode);
            next[permCode] = {
              permissionCode: permCode,
              scopeType: def?.supportsDataScope ? 'Self' : 'Company',
              includeSubDepartments: false,
              specificDepartmentIds: [],
            };
          }
        }
        return next;
      });
    },
    [allMenuIds, catalogByCode, menuById],
  );

  const diffSummary = useMemo(() => {
    if (!grantRole) return [];
    const diffs: string[] = [];

    const origMenus = new Set(grantRole.menuIds ?? []);
    for (const id of draftMenuIds) {
      if (!origMenus.has(id)) {
        const n = menuById.get(id);
        diffs.push(`+ 菜单/按钮：${n ? `${n.title} (${n.code})` : id}`);
      }
    }
    for (const id of origMenus) {
      if (!draftMenuIds.has(id)) {
        const n = menuById.get(id);
        diffs.push(`- 菜单/按钮：${n ? `${n.title} (${n.code})` : id}`);
      }
    }

    const origGrantMap = new Map((grantRole.grants ?? []).map((g) => [g.permissionCode, g]));
    for (const [code, next] of Object.entries(draftGrants)) {
      const prev = origGrantMap.get(code);
      if (!prev) {
        diffs.push(`+ 新增 API 权限 ${code} (${next.scopeType})`);
      } else if (
        prev.scopeType !== next.scopeType ||
        prev.includeSubDepartments !== next.includeSubDepartments ||
        prev.specificDepartmentIds.join(',') !== next.specificDepartmentIds.join(',')
      ) {
        diffs.push(`~ 变更数据范围 ${code}: ${prev.scopeType} → ${next.scopeType}`);
      }
    }
    for (const prev of grantRole.grants ?? []) {
      if (!draftGrants[prev.permissionCode]) {
        diffs.push(`- 移除 API 权限 ${prev.permissionCode}`);
      }
    }

    return diffs;
  }, [grantRole, draftGrants, draftMenuIds, menuById]);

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
      menuIds: Array.from(draftMenuIds),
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
        title: '已授菜单/按钮',
        key: 'menuCount',
        width: 130,
        render: (_, r) => `${r.menuIds?.length ?? 0} 项`,
      },
      {
        title: '已授 API 权限',
        key: 'grantCount',
        width: 130,
        render: (_, r) => `${r.grants?.length ?? 0} 项`,
      },
      {
        title: '操作',
        key: 'actions',
        width: 230,
        render: (_, record) => (
          <Space size="small">
            {canEditRole && (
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
              {canGrantRole ? '配置菜单与权限' : '查看菜单与权限'}
            </Button>
          </Space>
        ),
      },
    ],
    [canEditRole, canGrantRole, openGrantDrawer],
  );

  const menuTreeColumns = useMemo<ColumnsType<MenuTreeNodeDto>>(
    () => [
      {
        title: '菜单 / 按钮节点',
        dataIndex: 'title',
        key: 'title',
        render: (title: string, node) => {
          const subtreeIds = subtreeIdsById.get(node.id) ?? [node.id];
          const assignableDescIds = subtreeIds.filter(
            (id) => id !== node.id && !menuById.get(id)?.isPublic,
          );
          const checkedDescCount = assignableDescIds.filter((id) => draftMenuIds.has(id)).length;
          const isDirectory = node.type === 'Directory';
          const isChecked = isDirectory
            ? assignableDescIds.length > 0
              ? checkedDescCount === assignableDescIds.length
              : draftMenuIds.has(node.id)
            : draftMenuIds.has(node.id);
          const isIndeterminate = isDirectory
            ? checkedDescCount > 0 && checkedDescCount < assignableDescIds.length
            : !isChecked && checkedDescCount > 0;
          return (
            <Space size={8}>
              <Checkbox
                checked={node.isPublic || isChecked}
                indeterminate={!node.isPublic && isIndeterminate}
                disabled={isGrantReadOnly || node.isPublic}
                onChange={(e) => toggleMenuNode(node, e.target.checked)}
              />
              {renderMenuIcon(node.icon)}
              <span>{title}</span>
              <Tag color={MENU_TYPE_TAG[node.type].color}>{MENU_TYPE_TAG[node.type].label}</Tag>
              {node.isPublic && <Tag color="cyan">公共默认</Tag>}
              {!node.isVisible && node.type === 'Menu' && <Tag>隐藏路由</Tag>}
              {!node.isActive && <Tag color="error">已停用</Tag>}
            </Space>
          );
        },
      },
      {
        title: '资源编码',
        dataIndex: 'code',
        key: 'code',
        width: 190,
        render: (code: string) => <Typography.Text code>{code}</Typography.Text>,
      },
      {
        title: '关联 API 权限',
        dataIndex: 'permissionCode',
        key: 'permissionCode',
        width: 190,
        render: (perm: string | null | undefined, node) =>
          perm ? (
            <Space size={4}>
              <Tag>{perm}</Tag>
              {node.supportsDataScope && <Tag color="geekblue">数据范围</Tag>}
            </Space>
          ) : (
            <Typography.Text type="secondary">仅 UI 资源</Typography.Text>
          ),
      },
    ],
    [draftMenuIds, isGrantReadOnly, menuById, subtreeIdsById, toggleMenuNode],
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
      {
        title: '后端权限码',
        dataIndex: 'code',
        key: 'code',
        width: 210,
        render: (code: string) => (
          <Space size={4}>
            <Typography.Text code>{code}</Typography.Text>
            {menuLinkedPermissionCodes.has(code) && <Tag color="green">已联动</Tag>}
          </Space>
        ),
      },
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
    [deptOptions, draftGrants, isGrantReadOnly, menuLinkedPermissionCodes],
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
          {canCreateRole && (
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
        title={`菜单按钮与权限范围配置：${grantRole?.name ?? ''}`}
        width={980}
        open={Boolean(grantRole)}
        onClose={() => setGrantRole(null)}
        extra={
          <Space>
            <Button onClick={() => setGrantRole(null)}>取消</Button>
            {canGrantRole && (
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
              <ul style={{ margin: 0, paddingLeft: 18, maxHeight: 160, overflowY: 'auto' }}>
                {diffSummary.map((line) => (
                  <li key={line}>{line}</li>
                ))}
              </ul>
            }
          />
        )}

        <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', marginBottom: 8 }}>
          <Typography.Title level={5} style={{ margin: 0 }}>
            1. 菜单与按钮资源树（勾选自动联动下方 API 权限）
          </Typography.Title>
          <Space size="small">
            <Button
              size="small"
              onClick={() =>
                setExpandedMenuKeys(effectiveExpandedMenuKeys.length > 0 ? [] : allMenuIds)
              }
            >
              {effectiveExpandedMenuKeys.length > 0 ? '全部折叠' : '全部展开'}
            </Button>
            {!isGrantReadOnly && (
              <>
                <Button size="small" onClick={() => handleSelectAllMenus(true)}>
                  全选
                </Button>
                <Button size="small" onClick={() => handleSelectAllMenus(false)}>
                  清空
                </Button>
              </>
            )}
          </Space>
        </div>

        <Table<MenuTreeNodeDto>
          rowKey="id"
          columns={menuTreeColumns}
          dataSource={menuTree}
          loading={menuTreeQuery.isLoading}
          pagination={false}
          size="small"
          expandable={{
            expandedRowKeys: effectiveExpandedMenuKeys,
            onExpandedRowsChange: (keys) => setExpandedMenuKeys([...keys]),
          }}
          locale={{ emptyText: <Empty description="暂无菜单配置" /> }}
        />

        <Divider />

        <Typography.Title level={5} style={{ marginTop: 0, marginBottom: 8 }}>
          2. 后端 API 权限与行级数据范围配置
        </Typography.Title>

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
