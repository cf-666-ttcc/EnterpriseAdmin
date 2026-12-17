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
import { useI18n } from '@/shared/i18n';
import { resolvePermissionName } from '@/shared/i18n/menuDefaults';
import { BUTTON_CODES } from './buttonCodes';
import { flattenDepartments } from '@/features/organization/departmentUtils';
import { renderMenuIcon } from '@/shared/iconRegistry';
import {
  MENU_TYPE_TAG,
  collectAllMenuIds,
  collectAncestorIds,
  collectSubtreeIds,
  filterMenuTree,
  indexMenuTree,
} from './menuTreeUtils';
import { rolesKeys, menusKeys } from './queryKeys';
import { departmentsKeys } from '@/features/organization/queryKeys';
import { applyApiFormError, formatApiErrorDescription } from '@/shared/formErrors';

type MenuRow = Omit<MenuTreeNodeDto, 'children'> & { children?: MenuRow[] };

// ProTable treats even an empty children array as an expandable branch.
function toMenuRows(nodes: MenuTreeNodeDto[]): MenuRow[] {
  return nodes.map(({ children, ...row }) =>
    children.length ? { ...row, children: toMenuRows(children) } : row,
  );
}

export const RolesPage: React.FC = () => {
  const { t, locale, translateMenuTitle } = useI18n();
  const { message } = AntdApp.useApp();
  const scopeOptions = useMemo<{ label: string; value: DataScopeType }[]>(() => [
    { label: t('permissions.scopeSelf'), value: 'Self' },
    { label: t('permissions.scopeDepartment'), value: 'Department' },
    { label: t('permissions.scopeSpecific'), value: 'SpecificDepartments' },
    { label: t('permissions.scopeCompany'), value: 'Company' },
  ], [t]);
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
  const visibleMenus = useMemo(
    () => toMenuRows(filterMenuTree(menuTree, menuKeyword, translateMenuTitle)),
    [menuTree, menuKeyword, translateMenuTitle],
  );
  const visibleCatalog = useMemo(() => {
    const keyword = apiKeyword.trim().toLowerCase();
    return (catalogQuery.data ?? []).flatMap((item) => {
      const displayName = resolvePermissionName(item.code, item.displayName, locale);
      const matches = [item.code, item.displayName, displayName, item.resource, item.operation]
        .some((value) => value.toLowerCase().includes(keyword));
      return matches ? [{ ...item, displayName }] : [];
    });
  }, [catalogQuery.data, apiKeyword, locale]);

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
      message.success(variables.targetRole ? t('permissions.roleUpdated') : t('permissions.roleCreated'));
      setRoleFormError(null);
      setRoleModalOpen(false);
      setEditingRole(null);
      roleForm.resetFields();
      await qc.invalidateQueries({ queryKey: rolesKeys.all });
    },
    onError: (err) => {
      const applied = applyApiFormError(roleForm, err, {
        validFields: new Set(['name', 'description']),
        fallbackMessage: t('permissions.roleFailed'),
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
      message.success(t('permissions.grantsSaved'));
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
    const describeMenu = (id: string) => {
      const node = menuById.get(id);
      const name = node ? `${translateMenuTitle(node.code, node.title)} (${node.code})` : id;
      return t('permissions.menuChange', { name });
    };

    const origMenus = new Set(grantRole.menuIds ?? []);
    for (const id of draftMenuIds) {
      if (!origMenus.has(id)) {
        diffs.push(`+ ${describeMenu(id)}`);
      }
    }
    for (const id of origMenus) {
      if (!draftMenuIds.has(id)) {
        diffs.push(`- ${describeMenu(id)}`);
      }
    }

    const describeScope = (grant: RolePermissionGrantDto) => {
      const label = scopeOptions.find((option) => option.value === grant.scopeType)!.label;
      const sub = grant.includeSubDepartments ? t('permissions.sub') : '';
      if (grant.scopeType === 'Department') return label + sub;
      if (grant.scopeType !== 'SpecificDepartments') return label;
      const names = grant.specificDepartmentIds.map((id) =>
        deptOptions.find((option) => option.value === id)?.label.trim() ?? id,
      );
      return `${label}${sub} · ${names.join(locale === 'zh-CN' ? '、' : ', ') || t('permissions.noDepartment')}`;
    };
    const origGrantMap = new Map((grantRole.grants ?? []).map((g) => [g.permissionCode, g]));
    for (const [code, next] of Object.entries(draftGrants)) {
      const prev = origGrantMap.get(code);
      if (!prev) {
        diffs.push(`+ ${t('permissions.addGrant', { code })} · ${describeScope(next)}`);
      } else if (
        prev.scopeType !== next.scopeType ||
        prev.includeSubDepartments !== next.includeSubDepartments ||
        prev.specificDepartmentIds.length !== next.specificDepartmentIds.length ||
        prev.specificDepartmentIds.some((id) => !next.specificDepartmentIds.includes(id))
      ) {
        diffs.push(`~ ${t('permissions.changeScope', { code })} · ${describeScope(prev)} → ${describeScope(next)}`);
      }
    }
    for (const prev of grantRole.grants ?? []) {
      if (!draftGrants[prev.permissionCode]) {
        diffs.push(`- ${t('permissions.removeGrant', { code: prev.permissionCode })}`);
      }
    }

    return diffs;
  }, [grantRole, draftGrants, draftMenuIds, menuById, deptOptions, scopeOptions, locale, t, translateMenuTitle]);

  const grantsDisabled = isGrantReadOnly || !menuTreeQuery.isSuccess || !catalogQuery.isSuccess || saveGrantsMutation.isPending;
  const canSaveGrants = !grantsDisabled && diffSummary.length > 0;
  const handleSaveGrants = async () => {
    if (!grantRole || !canSaveGrants) return false;
    const grantsList = Object.values(draftGrants);
    const invalidSpecific = grantsList.find(
      (g) => g.scopeType === 'SpecificDepartments' && g.specificDepartmentIds.length === 0,
    );
    if (invalidSpecific) {
      message.warning(t('permissions.requireDepartment', { code: invalidSpecific.permissionCode }));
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
      { title: t('permissions.roleName'), dataIndex: 'name', key: 'name', width: 180 },
      { title: t('common.description'), dataIndex: 'description', key: 'description' },
      {
        title: t('permissions.type'),
        dataIndex: 'isSystemProtected',
        key: 'isSystemProtected',
        width: 110,
        render: (_, { isSystemProtected: isSys }) => (
          <Tag color={isSys ? 'purple' : 'default'}>{isSys ? t('permissions.systemRole') : t('permissions.custom')}</Tag>
        ),
      },
      {
        title: t('permissions.menuCount'),
        key: 'menuCount',
        width: 130,
        render: (_, r) => t('permissions.count', { count: r.menuIds?.length ?? 0 }),
      },
      {
        title: t('permissions.grantCount'),
        key: 'grantCount',
        width: 130,
        render: (_, r) => t('permissions.count', { count: r.grants?.length ?? 0 }),
      },
      {
        title: t('common.actions'),
        key: 'actions',
        width: 260,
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
                {t('common.edit')}
              </Button>
            )}
            <Button
              type="link"
              size="small"
              icon={<SafetyCertificateOutlined />}
              onClick={() => openGrantDrawer(record)}
            >
              {canGrantRole ? t('permissions.configure') : t('permissions.view')}
            </Button>
          </Space>
        ),
      },
    ],
    [canEditRole, canGrantRole, openGrantDrawer, t],
  );

  const menuTreeColumns = useMemo<ProColumns<MenuRow>[]>(
    () => [
      {
        title: t('permissions.node'),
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
                aria-label={t('permissions.selectNode', { code: node.code })}
                checked={node.isPublic || isChecked}
                indeterminate={!node.isPublic && isIndeterminate}
                disabled={grantsDisabled || node.isPublic || (filteringMenus && subtreeIds.length > 1)}
                onChange={(e) => toggleMenuNode(node.id, e.target.checked)}
              />
              {renderMenuIcon(node.icon)}
              <span>{translateMenuTitle(node.code, node.title)}</span>
              <Tag color={MENU_TYPE_TAG[node.type].color}>{t(MENU_TYPE_TAG[node.type].label)}</Tag>
              {node.isPublic && <Tag color="cyan">{t('permissions.publicDefault')}</Tag>}
              {!node.isVisible && node.type === 'Menu' && <Tag>{t('permissions.hidden')}</Tag>}
              {!node.isActive && <Tag color="error">{t('permissions.inactive')}</Tag>}
            </Space>
          );
        },
      },
      {
        title: t('permissions.code'),
        dataIndex: 'code',
        key: 'code',
        width: 190,
        render: (_, node) => <Typography.Text code>{node.code}</Typography.Text>,
      },
      {
        title: t('permissions.linkedPermission'),
        dataIndex: 'permissionCode',
        key: 'permissionCode',
        width: 245,
        render: (_, node) =>
          node.permissionCode ? (
            <Space size={4} wrap>
              <Tag>{node.permissionCode}</Tag>
              {node.supportsDataScope && <Tag color="geekblue">{t('permissions.dataScope')}</Tag>}
            </Space>
          ) : (
            <Typography.Text type="secondary">{t('permissions.uiOnly')}</Typography.Text>
          ),
      },
    ],
    [draftMenuIds, filteringMenus, grantsDisabled, menuById, subtreeIdsById, toggleMenuNode, t, translateMenuTitle],
  );

  const catalogColumns = useMemo<ProColumns<PermissionCatalogItem>[]>(
    () => [
      {
        title: t('common.enabled'),
        key: 'enabled',
        width: 70,
        render: (_, item) => (
          <Checkbox
            aria-label={t('permissions.enableGrant', { code: item.code })}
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
        title: t('permissions.apiCode'),
        dataIndex: 'code',
        key: 'code',
        width: 210,
        render: (_, { code }) => (
          <Space size={4} wrap>
            <Typography.Text code>{code}</Typography.Text>
            {menuLinkedPermissionCodes.has(code) && <Tag color="green">{t('permissions.linked')}</Tag>}
          </Space>
        ),
      },
      { title: t('permissions.name'), dataIndex: 'displayName', key: 'displayName', width: 150 },
      {
        title: t('permissions.dataScope'),
        key: 'scope',
        width: 200,
        render: (_, item) => {
          const g = draftGrants[item.code];
          if (!g || !item.supportsDataScope) return <Typography.Text type="secondary">-</Typography.Text>;
          return (
            <ProFormSelect<DataScopeType>
              noStyle
              disabled={grantsDisabled}
              options={scopeOptions}
              fieldProps={{
                'aria-label': t('permissions.scopeLabel', { code: item.code }),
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
        title: t('permissions.departments'),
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
                  {t('permissions.includeSub')}
                </Checkbox>
              )}
              {g.scopeType === 'SpecificDepartments' && (
                <ProFormSelect<string[]>
                  noStyle
                  mode="multiple"
                  placeholder={t('permissions.chooseDepartments')}
                  disabled={grantsDisabled || !deptQuery.isSuccess}
                  options={deptOptions}
                  fieldProps={{
                    'aria-label': t('permissions.deptLabel', { code: item.code }),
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
    [deptOptions, deptQuery.isLoading, deptQuery.isSuccess, draftGrants, grantsDisabled, menuLinkedPermissionCodes, scopeOptions, t],
  );

  return (
    <PageContainer
      title={<h1>{t('permissions.rolesTitle')}</h1>}
      extra={
        <Space wrap>
          <Button icon={<ReloadOutlined />} onClick={() => void rolesQuery.refetch()} loading={rolesQuery.isFetching}>
            {t('common.refresh')}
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
              {t('permissions.newRole')}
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
            title={t('permissions.rolesFailed')}
            description={formatApiErrorDescription(rolesQuery.error)}
            action={
              <Button size="small" onClick={() => void rolesQuery.refetch()}>
                {t('common.retry')}
              </Button>
            }
          />
        )}

        <ProTable<RoleDto>
          headerTitle={t('permissions.roles')}
          search={false}
          options={{ reload: false }}
          rowKey="id"
          scroll={{ x: 920 }}
          columns={roleColumns}
          dataSource={rolesQuery.data ?? []}
          loading={rolesQuery.isLoading}
          locale={{ emptyText: <Empty description={t('permissions.noRoles')} /> }}
          pagination={false}
        />

        <ModalForm<{ name: string; description?: string }>
          title={editingRole ? t('permissions.editRole') : t('permissions.newRole')}
          open={roleModalOpen}
          form={roleForm}
          width={520}
          modalProps={{
            destroyOnHidden: true,
            onCancel: () => {
              setRoleModalOpen(false);
              setEditingRole(null);
            },
          }}
          submitter={{
            searchConfig: { submitText: t('common.save'), resetText: t('common.cancel') },
            submitButtonProps: { loading: saveRoleMutation.isPending },
          }}
          onFinish={async (vals) => {
            setRoleFormError(null);
            saveRoleMutation.mutate({ values: vals, targetRole: editingRole });
          }}
        >
          {roleFormError && (
            <Alert type="error" showIcon title={roleFormError} style={{ marginBottom: 16 }} />
          )}
          <Form.Item label={t('permissions.roleName')} name="name" rules={[{ required: true, message: t('permissions.requireRole') }]}>
            <Input disabled={Boolean(editingRole)} placeholder={t('permissions.roleExample')} />
          </Form.Item>
          <Form.Item label={t('permissions.roleDescription')} name="description">
            <Input.TextArea rows={3} placeholder={t('permissions.roleHint')} />
          </Form.Item>
        </ModalForm>

        <DrawerForm
          title={t('permissions.grantsTitle', { name: grantRole?.name ?? '' })}
          size="min(1120px, 100vw)"
          open={Boolean(grantRole)}
          drawerProps={{
            destroyOnHidden: true,
            onClose: () => setGrantRole(null),
            styles: { body: { padding: 'clamp(12px, 2vw, 24px)' } },
          }}
          submitter={isGrantReadOnly ? false : {
            searchConfig: { submitText: t('permissions.saveGrants'), resetText: t('common.cancel') },
            submitButtonProps: { disabled: !canSaveGrants, loading: saveGrantsMutation.isPending },
            render: (_, buttons) => (
              <Space wrap>
                {diffSummary.length > 0 && (
                  <Button type="link" size="small" onClick={() => previewRef.current?.focus()}>
                    {t('permissions.preview', { count: diffSummary.length })}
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
              <Alert type="warning" showIcon title={t('permissions.protectedRole')} />
            )}
            {!grantRole?.isSystemProtected && isEditingOwnRole && (
              <Alert type="warning" showIcon title={t('permissions.ownRole')} />
            )}
            {(menuTreeQuery.isError || catalogQuery.isError) && (
              <Alert
                type="error"
                showIcon
                title={t('permissions.grantsFailed')}
                action={
                  <Button
                    size="small"
                    onClick={() => {
                      if (menuTreeQuery.isError) void menuTreeQuery.refetch();
                      if (catalogQuery.isError) void catalogQuery.refetch();
                    }}
                  >
                    {t('common.retry')}
                  </Button>
                }
              />
            )}
            {diffSummary.length > 0 && (
              <Alert
                type="info"
                showIcon
                title={t('permissions.changes', { count: diffSummary.length })}
                description={
                  <ul
                    ref={previewRef}
                    tabIndex={-1}
                    aria-label={t('permissions.changeDetails')}
                    style={{ margin: 0, paddingLeft: 18, maxHeight: 160, overflowY: 'auto', overflowWrap: 'anywhere' }}
                  >
                    {diffSummary.map((line) => <li key={line}>{line}</li>)}
                  </ul>
                }
              />
            )}

            <ProCard
              title={t('permissions.resources')}
              extra={<Tag color="blue">{t('permissions.selected', { count: draftMenuIds.size })}</Tag>}
              variant="outlined"
              size="small"
            >
              <Flex wrap gap={8} justify="space-between" align="center" style={{ marginBottom: 8 }}>
                <Input
                  aria-label={t('permissions.findMenu')}
                  placeholder={t('permissions.searchMenu')}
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
                    {effectiveExpandedMenuKeys.length ? t('permissions.collapse') : t('permissions.expand')}
                  </Button>
                  {!isGrantReadOnly && (
                    <>
                      <Button
                        size="small"
                        disabled={grantsDisabled || filteringMenus || filteringCatalog}
                        onClick={() => handleSelectAllMenus(true)}
                      >
                        {t('permissions.selectAll')}
                      </Button>
                      <Button
                        size="small"
                        danger
                        disabled={grantsDisabled || filteringMenus || filteringCatalog}
                        onClick={() => handleSelectAllMenus(false)}
                      >
                        {t('permissions.clear')}
                      </Button>
                    </>
                  )}
                </Space>
              </Flex>
              {!isGrantReadOnly && (
                <Typography.Paragraph type="secondary">
                  {t(filteringMenus ? 'permissions.filterHint' : 'permissions.clearHint')}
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
                locale={{ emptyText: <Empty description={filteringMenus ? t('permissions.noMatch') : t('permissions.noMenus')} /> }}
              />
            </ProCard>

            <ProCard
              title={t('permissions.apiPermissions')}
              extra={<Tag color="blue">{t('permissions.selected', { count: Object.keys(draftGrants).length })}</Tag>}
              variant="outlined"
              size="small"
            >
              <Input
                aria-label={t('permissions.findApi')}
                placeholder={t('permissions.apiHint')}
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
                  title={t('permissions.deptFailed')}
                  action={<Button size="small" onClick={() => void deptQuery.refetch()}>{t('common.retry')}</Button>}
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
                locale={{ emptyText: <Empty description={filteringCatalog ? t('permissions.noApiMatch') : t('permissions.noApi')} /> }}
              />
            </ProCard>
          </div>
        </DrawerForm>
      </div>
    </PageContainer>
  );
};
