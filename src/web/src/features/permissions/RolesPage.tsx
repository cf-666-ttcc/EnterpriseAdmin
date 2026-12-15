import { PageContainer } from '@ant-design/pro-components/layout';
import { ProTable, type ProColumns } from '@ant-design/pro-components/table';
import { ProCard } from '@ant-design/pro-components/card';
import { DrawerForm, ModalForm, ProFormSelect } from '@ant-design/pro-components/form';
import React, { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import {
  Alert,
  App as AntdApp,
  Button,
  Checkbox,
  Empty,
  Flex,
  Form,
  Input,
  Space,
  Tag,
  Typography,
} from 'antd';
import {
  EditOutlined,
  PlusOutlined,
  ReloadOutlined,
  SafetyCertificateOutlined,
  SearchOutlined,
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
  filterMenuTree,
  indexMenuTree,
} from './menuTreeUtils';
import { rolesKeys, menusKeys } from './queryKeys';
import { departmentsKeys } from '@/features/organization/queryKeys';
import { applyApiFormError, formatApiErrorDescription } from '@/shared/formErrors';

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

type MenuRow = Omit<MenuTreeNodeDto, 'children'> & { children?: MenuRow[] };

// ProTable treats even an empty children array as an expandable branch.
function toMenuRows(nodes: MenuTreeNodeDto[]): MenuRow[] {
  return nodes.map(({ children, ...row }) =>
    children.length ? { ...row, children: toMenuRows(children) } : row,
  );
}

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
  const [roleFormError, setRoleFormError] = useState<string | null>(null);
  const [roleForm] = Form.useForm<{ name: string; description?: string }>();

  const [grantRole, setGrantRole] = useState<RoleDto | null>(null);
  const [draftGrants, setDraftGrants] = useState<Record<string, RolePermissionGrantDto>>({});
  const [draftMenuIds, setDraftMenuIds] = useState<Set<string>>(() => new Set());
  const [expandedMenuKeys, setExpandedMenuKeys] = useState<React.Key[] | null>(null);
  const [menuKeyword, setMenuKeyword] = useState('');
  const [apiKeyword, setApiKeyword] = useState('');
  const previewRef = useRef<HTMLUListElement>(null);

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

  const filteringMenus = Boolean(menuKeyword.trim());
  const filteringCatalog = Boolean(apiKeyword.trim());
  const effectiveExpandedMenuKeys = filteringMenus ? allMenuIds : expandedMenuKeys ?? allMenuIds;
  const visibleMenus = useMemo(() => toMenuRows(filterMenuTree(menuTree, menuKeyword)), [menuTree, menuKeyword]);
  const visibleCatalog = useMemo(() => {
    const keyword = apiKeyword.trim().toLowerCase();
    return (catalogQuery.data ?? []).filter((item) =>
      [item.code, item.displayName, item.resource, item.operation].some((value) =>
        value.toLowerCase().includes(keyword),
      ),
    );
  }, [catalogQuery.data, apiKeyword]);

  const deptOptions = useMemo(
    () => flattenDepartments(deptQuery.data ?? [], { includeCode: true }).map(({ label, value }) => ({ label, value })),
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
      setRoleFormError(null);
      setRoleModalOpen(false);
      setEditingRole(null);
      roleForm.resetFields();
      await qc.invalidateQueries({ queryKey: rolesKeys.all });
    },
    onError: (err) => {
      const applied = applyApiFormError(roleForm, err, {
        validFields: new Set(['name', 'description']),
        fallbackMessage: '保存角色失败',
      });
      setRoleFormError(applied.bannerMessage);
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
    setMenuKeyword('');
    setApiKeyword('');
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
    (id: string, checked: boolean) => {
      const subtreeIds = subtreeIdsById.get(id) ?? [id];
      const ancestors = collectAncestorIds(id, menuById);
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

    const describeScope = (grant: RolePermissionGrantDto) => {
      const label = SCOPE_OPTIONS.find((option) => option.value === grant.scopeType)!.label;
      const sub = grant.includeSubDepartments ? '（含下级）' : '';
      if (grant.scopeType === 'Department') return label + sub;
      if (grant.scopeType !== 'SpecificDepartments') return label;
      const names = grant.specificDepartmentIds.map((id) =>
        deptOptions.find((option) => option.value === id)?.label.trim() ?? id,
      );
      return `${label}${sub} · ${names.join('、') || '未选择部门'}`;
    };
    const origGrantMap = new Map((grantRole.grants ?? []).map((g) => [g.permissionCode, g]));
    for (const [code, next] of Object.entries(draftGrants)) {
      const prev = origGrantMap.get(code);
      if (!prev) {
        diffs.push(`+ 新增 API 权限 ${code} · ${describeScope(next)}`);
      } else if (
        prev.scopeType !== next.scopeType ||
        prev.includeSubDepartments !== next.includeSubDepartments ||
        prev.specificDepartmentIds.length !== next.specificDepartmentIds.length ||
        prev.specificDepartmentIds.some((id) => !next.specificDepartmentIds.includes(id))
      ) {
        diffs.push(`~ 变更数据范围 ${code} · ${describeScope(prev)} → ${describeScope(next)}`);
      }
    }
    for (const prev of grantRole.grants ?? []) {
      if (!draftGrants[prev.permissionCode]) {
        diffs.push(`- 移除 API 权限 ${prev.permissionCode}`);
      }
    }

    return diffs;
  }, [grantRole, draftGrants, draftMenuIds, menuById, deptOptions]);

  const grantsDisabled = isGrantReadOnly || !menuTreeQuery.isSuccess || !catalogQuery.isSuccess || saveGrantsMutation.isPending;
  const canSaveGrants = !grantsDisabled && diffSummary.length > 0;
  const handleSaveGrants = async () => {
    if (!grantRole || !canSaveGrants) return false;
    const grantsList = Object.values(draftGrants);
    const invalidSpecific = grantsList.find(
      (g) => g.scopeType === 'SpecificDepartments' && g.specificDepartmentIds.length === 0,
    );
    if (invalidSpecific) {
      message.warning(`权限「${invalidSpecific.permissionCode}」选择指定部门范围时，请至少选择一个部门`);
      return false;
    }
    saveGrantsMutation.mutate({
      roleId: grantRole.id,
      rowVersion: grantRole.rowVersion,
      grants: grantsList,
      menuIds: Array.from(draftMenuIds),
    });
  };

  const roleColumns = useMemo<ProColumns<RoleDto>[]>(
    () => [
      { title: '角色名称', dataIndex: 'name', key: 'name', width: 180 },
      { title: '描述', dataIndex: 'description', key: 'description' },
      {
        title: '类型',
        dataIndex: 'isSystemProtected',
        key: 'isSystemProtected',
        width: 110,
        render: (_, { isSystemProtected: isSys }) => (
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
                  setRoleFormError(null);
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

  const menuTreeColumns = useMemo<ProColumns<MenuRow>[]>(
    () => [
      {
        title: '菜单 / 按钮节点',
        dataIndex: 'title',
        key: 'title',
        render: (_, node) => {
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
                aria-label={`选择资源 ${node.code}`}
                checked={node.isPublic || isChecked}
                indeterminate={!node.isPublic && isIndeterminate}
                disabled={grantsDisabled || node.isPublic || (filteringMenus && subtreeIds.length > 1)}
                onChange={(e) => toggleMenuNode(node.id, e.target.checked)}
              />
              {renderMenuIcon(node.icon)}
              <span>{node.title}</span>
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
        render: (_, node) => <Typography.Text code>{node.code}</Typography.Text>,
      },
      {
        title: '关联 API 权限',
        dataIndex: 'permissionCode',
        key: 'permissionCode',
        width: 245,
        render: (_, node) =>
          node.permissionCode ? (
            <Space size={4} wrap>
              <Tag>{node.permissionCode}</Tag>
              {node.supportsDataScope && <Tag color="geekblue">数据范围</Tag>}
            </Space>
          ) : (
            <Typography.Text type="secondary">仅 UI 资源</Typography.Text>
          ),
      },
    ],
    [draftMenuIds, filteringMenus, grantsDisabled, menuById, subtreeIdsById, toggleMenuNode],
  );

  const catalogColumns = useMemo<ProColumns<PermissionCatalogItem>[]>(
    () => [
      {
        title: '启用',
        key: 'enabled',
        width: 70,
        render: (_, item) => (
          <Checkbox
            aria-label={`启用权限 ${item.code}`}
            checked={Boolean(draftGrants[item.code])}
            disabled={grantsDisabled}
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
        render: (_, { code }) => (
          <Space size={4} wrap>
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
            <ProFormSelect<DataScopeType>
              noStyle
              disabled={grantsDisabled}
              options={SCOPE_OPTIONS}
              fieldProps={{
                'aria-label': `${item.code} 数据范围`,
                size: 'small',
                style: { width: '100%' },
                allowClear: false,
                value: g.scopeType,
                onChange: (scopeType) =>
                  setDraftGrants((prev) => ({
                    ...prev,
                    [item.code]: {
                      ...g,
                      scopeType,
                      includeSubDepartments:
                        (scopeType === 'Department' || scopeType === 'SpecificDepartments') && g.includeSubDepartments,
                      specificDepartmentIds: scopeType === 'SpecificDepartments' ? g.specificDepartmentIds : [],
                    },
                  })),
              }}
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
            <Space orientation="vertical" size={4} style={{ width: '100%' }}>
              {(g.scopeType === 'Department' || g.scopeType === 'SpecificDepartments') && (
                <Checkbox
                  checked={g.includeSubDepartments}
                  disabled={grantsDisabled}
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
                <ProFormSelect<string[]>
                  noStyle
                  mode="multiple"
                  placeholder="选择指定部门"
                  disabled={grantsDisabled || !deptQuery.isSuccess}
                  options={deptOptions}
                  fieldProps={{
                    'aria-label': `${item.code} 指定部门`,
                    size: 'small',
                    style: { width: '100%' },
                    loading: deptQuery.isLoading,
                    showSearch: { optionFilterProp: 'label' },
                    value: g.specificDepartmentIds,
                    onChange: (ids) =>
                      setDraftGrants((prev) => ({
                        ...prev,
                        [item.code]: { ...g, specificDepartmentIds: ids },
                      })),
                  }}
                />
              )}
            </Space>
          );
        },
      },
    ],
    [deptOptions, deptQuery.isLoading, deptQuery.isSuccess, draftGrants, grantsDisabled, menuLinkedPermissionCodes],
  );

  return (
    <PageContainer
      title={<h1>角色与权限管理</h1>}
      extra={
        <Space wrap>
          <Button icon={<ReloadOutlined />} onClick={() => void rolesQuery.refetch()} loading={rolesQuery.isFetching}>
            刷新
          </Button>
          {canCreateRole && (
            <Button
              type="primary"
              icon={<PlusOutlined />}
              onClick={() => {
                setRoleFormError(null);
                setEditingRole(null);
                setRoleModalOpen(true);
              }}
            >
              新建角色
            </Button>
          )}
        </Space>
      }
    >
      <div className="page-stack">
        {rolesQuery.isError && (
          <Alert
            type="error"
            showIcon
            title="角色列表加载失败"
            description={formatApiErrorDescription(rolesQuery.error)}
            action={
              <Button size="small" onClick={() => void rolesQuery.refetch()}>
                重试
              </Button>
            }
          />
        )}

        <ProTable<RoleDto>
          headerTitle="角色列表"
          search={false}
          options={{ reload: false }}
          rowKey="id"
          scroll={{ x: 920 }}
          columns={roleColumns}
          dataSource={rolesQuery.data ?? []}
          loading={rolesQuery.isLoading}
          locale={{ emptyText: <Empty description="暂无角色" /> }}
          pagination={false}
        />

        <ModalForm<{ name: string; description?: string }>
          title={editingRole ? '编辑角色' : '新建角色'}
          open={roleModalOpen}
          form={roleForm}
          width={520}
          modalProps={{
            okText: '保存',
            destroyOnHidden: true,
            onCancel: () => {
              setRoleModalOpen(false);
              setEditingRole(null);
            },
          }}
          submitter={{ submitButtonProps: { loading: saveRoleMutation.isPending } }}
          onFinish={async (vals) => {
            setRoleFormError(null);
            saveRoleMutation.mutate({ values: vals, targetRole: editingRole });
          }}
        >
          {roleFormError && (
            <Alert type="error" showIcon title={roleFormError} style={{ marginBottom: 16 }} />
          )}
          <Form.Item label="角色名称" name="name" rules={[{ required: true, message: '请输入角色名称' }]}>
            <Input disabled={Boolean(editingRole)} placeholder="例如：FinanceReviewer" />
          </Form.Item>
          <Form.Item label="角色描述" name="description">
            <Input.TextArea rows={3} placeholder="说明该角色的职责与适用范围" />
          </Form.Item>
        </ModalForm>

        <DrawerForm
          title={`菜单按钮与权限范围配置：${grantRole?.name ?? ''}`}
          size="min(1120px, 100vw)"
          open={Boolean(grantRole)}
          drawerProps={{
            destroyOnHidden: true,
            onClose: () => setGrantRole(null),
            styles: { body: { padding: 'clamp(12px, 2vw, 24px)' } },
          }}
          submitter={isGrantReadOnly ? false : {
            searchConfig: { submitText: '保存授权变更', resetText: '取消' },
            submitButtonProps: { disabled: !canSaveGrants, loading: saveGrantsMutation.isPending },
            render: (_, buttons) => (
              <Space wrap>
                {diffSummary.length > 0 && (
                  <Button type="link" size="small" onClick={() => previewRef.current?.focus()}>
                    预览 {diffSummary.length} 项变更
                  </Button>
                )}
                {buttons}
              </Space>
            ),
          }}
          onFinish={handleSaveGrants}
        >
          <div className="page-stack">
            {grantRole?.isSystemProtected && (
              <Alert type="warning" showIcon title="受保护的系统角色不可直接修改权限配置。" />
            )}
            {!grantRole?.isSystemProtected && isEditingOwnRole && (
              <Alert type="warning" showIcon title="基于职责分离安全策略，禁止修改当前登录账号自身所持有角色的权限配置。" />
            )}
            {(menuTreeQuery.isError || catalogQuery.isError) && (
              <Alert
                type="error"
                showIcon
                title="菜单或 API 权限加载失败，暂不可编辑"
                action={
                  <Button
                    size="small"
                    onClick={() => {
                      if (menuTreeQuery.isError) void menuTreeQuery.refetch();
                      if (catalogQuery.isError) void catalogQuery.refetch();
                    }}
                  >
                    重试
                  </Button>
                }
              />
            )}
            {diffSummary.length > 0 && (
              <Alert
                type="info"
                showIcon
                title={`待提交变更差异预览（共 ${diffSummary.length} 项）`}
                description={
                  <ul
                    ref={previewRef}
                    tabIndex={-1}
                    aria-label="授权变更明细"
                    style={{ margin: 0, paddingLeft: 18, maxHeight: 160, overflowY: 'auto', overflowWrap: 'anywhere' }}
                  >
                    {diffSummary.map((line) => <li key={line}>{line}</li>)}
                  </ul>
                }
              />
            )}

            <ProCard
              title="菜单与按钮资源"
              extra={<Tag color="blue">已选 {draftMenuIds.size} 项</Tag>}
              variant="outlined"
              size="small"
            >
              <Flex wrap gap={8} justify="space-between" align="center" style={{ marginBottom: 8 }}>
                <Input
                  aria-label="搜索菜单与按钮"
                  placeholder="搜索名称、编码、路径或权限码"
                  prefix={<SearchOutlined />}
                  allowClear
                  value={menuKeyword}
                  onChange={(event) => setMenuKeyword(event.target.value)}
                  onPressEnter={(event) => event.preventDefault()}
                  style={{ maxWidth: 360 }}
                />
                <Space wrap>
                  <Button
                    size="small"
                    disabled={filteringMenus}
                    onClick={() => setExpandedMenuKeys(effectiveExpandedMenuKeys.length ? [] : allMenuIds)}
                  >
                    {effectiveExpandedMenuKeys.length ? '全部折叠' : '全部展开'}
                  </Button>
                  {!isGrantReadOnly && (
                    <>
                      <Button
                        size="small"
                        disabled={grantsDisabled || filteringMenus || filteringCatalog}
                        onClick={() => handleSelectAllMenus(true)}
                      >
                        全选
                      </Button>
                      <Button
                        size="small"
                        danger
                        disabled={grantsDisabled || filteringMenus || filteringCatalog}
                        onClick={() => handleSelectAllMenus(false)}
                      >
                        清空
                      </Button>
                    </>
                  )}
                </Space>
              </Flex>
              {!isGrantReadOnly && (
                <Typography.Paragraph type="secondary">
                  勾选资源会自动联动 API 权限。{filteringMenus ? '搜索时仅可勾选末级资源。' : '清空会同时移除全部 API 权限。'}
                </Typography.Paragraph>
              )}
              <ProTable<MenuRow>
                rowKey="id"
                search={false}
                options={false}
                toolBarRender={false}
                cardProps={false}
                columns={menuTreeColumns}
                dataSource={visibleMenus}
                loading={menuTreeQuery.isLoading}
                pagination={false}
                size="small"
                scroll={{ x: 850 }}
                expandable={{
                  expandedRowKeys: effectiveExpandedMenuKeys,
                  showExpandColumn: !filteringMenus,
                  onExpandedRowsChange: (keys) => setExpandedMenuKeys([...keys]),
                }}
                locale={{ emptyText: <Empty description={filteringMenus ? '未找到匹配资源' : '暂无菜单配置'} /> }}
              />
            </ProCard>

            <ProCard
              title="API 权限与数据范围"
              extra={<Tag color="blue">已选 {Object.keys(draftGrants).length} 项</Tag>}
              variant="outlined"
              size="small"
            >
              <Input
                aria-label="搜索 API 权限"
                placeholder="搜索权限码、名称、资源或操作"
                prefix={<SearchOutlined />}
                allowClear
                value={apiKeyword}
                onChange={(event) => setApiKeyword(event.target.value)}
                onPressEnter={(event) => event.preventDefault()}
                style={{ maxWidth: 360, marginBottom: 12 }}
              />
              {deptQuery.isError && (
                <Alert
                  type="warning"
                  showIcon
                  title="部门列表加载失败，暂不可选择部门"
                  action={<Button size="small" onClick={() => void deptQuery.refetch()}>重试</Button>}
                />
              )}
              <ProTable<PermissionCatalogItem>
                rowKey="code"
                search={false}
                options={false}
                toolBarRender={false}
                cardProps={false}
                columns={catalogColumns}
                dataSource={visibleCatalog}
                loading={catalogQuery.isLoading}
                pagination={false}
                size="small"
                scroll={{ x: 930 }}
                locale={{ emptyText: <Empty description={filteringCatalog ? '未找到匹配权限' : '暂无 API 权限'} /> }}
              />
            </ProCard>
          </div>
        </DrawerForm>
      </div>
    </PageContainer>
  );
};
