import React, { useCallback, useDeferredValue, useMemo, useRef, useState, useSyncExternalStore } from 'react';
import {
  Alert,
  App as AntdApp,
  Button,
  Card,
  Checkbox,
  Drawer,
  Empty,
  Flex,
  Input,
  Select,
  Space,
  Table,
  Tag,
  Typography,
  type TableColumnsType,
} from 'antd';
import { SearchOutlined } from '@ant-design/icons';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { menusApi, permissionsApi } from '../api';
import { organizationApi } from '@/features/organization/api';
import { useAuth } from '@/app/providers/AuthContext';
import type {
  DataScopeType,
  MenuTreeNodeDto,
  PermissionCatalogItem,
  RoleDto,
  RolePermissionGrantDto,
} from '../types';
import { useI18n } from '@/shared/i18n';
import { resolvePermissionName } from '@/shared/i18n/menuDefaults';
import { flattenDepartments } from '@/features/organization/utils/departmentUtils';
import { renderMenuIcon } from '@/shared/utils/iconRegistry';
import {
  MENU_TYPE_TAG,
  collectAllMenuIds,
  collectAncestorIds,
  collectSubtreeIds,
  filterMenuTree,
  indexMenuTree,
} from '../utils/menuTreeUtils';
import { rolesKeys, menusKeys } from '../api/queryKeys';
import { departmentsKeys } from '@/features/organization/api/queryKeys';

type MenuRow = Omit<MenuTreeNodeDto, 'children'> & { children?: MenuRow[] };

// Table treats even an empty children array as an expandable branch.
function toMenuRows(nodes: MenuTreeNodeDto[]): MenuRow[] {
  return nodes.map(({ children, ...row }) =>
    children.length ? { ...row, children: toMenuRows(children) } : row,
  );
}

interface GrantsSnapshot {
  menuIds: Set<string>;
  grants: Record<string, RolePermissionGrantDto>;
  menuLinkedCodes: Set<string>;
  grantCount: number;
}

class RoleGrantsStore {
  private state: GrantsSnapshot = {
    menuIds: new Set(),
    grants: {},
    menuLinkedCodes: new Set(),
    grantCount: 0,
  };

  private listeners = new Set<() => void>();

  subscribe = (listener: () => void): (() => void) => {
    this.listeners.add(listener);
    return () => {
      this.listeners.delete(listener);
    };
  };

  getSnapshot = (): GrantsSnapshot => this.state;

  reset(role: RoleDto | null, menuById: ReadonlyMap<string, MenuTreeNodeDto>, emitChange = true) {
    const grantMap: Record<string, RolePermissionGrantDto> = {};
    for (const g of role?.grants ?? []) {
      grantMap[g.permissionCode] = { ...g };
    }
    const menuIds = new Set(role?.menuIds ?? []);
    this.state = {
      menuIds,
      grants: grantMap,
      menuLinkedCodes: this.computeLinkedCodes(menuIds, menuById),
      grantCount: Object.keys(grantMap).length,
    };
    if (emitChange) this.emit();
  }

  recomputeLinkedCodes(menuById: ReadonlyMap<string, MenuTreeNodeDto>, emitChange = true) {
    const nextLinked = this.computeLinkedCodes(this.state.menuIds, menuById);
    if (nextLinked.size === this.state.menuLinkedCodes.size) {
      let same = true;
      for (const code of nextLinked) {
        if (!this.state.menuLinkedCodes.has(code)) {
          same = false;
          break;
        }
      }
      if (same) return;
    }
    this.state = {
      ...this.state,
      menuLinkedCodes: nextLinked,
    };
    if (emitChange) this.emit();
  }

  setAllMenus(
    selectAll: boolean,
    allMenuIds: readonly string[],
    menuById: ReadonlyMap<string, MenuTreeNodeDto>,
    catalogByCode: ReadonlyMap<string, PermissionCatalogItem>,
  ) {
    if (!selectAll) {
      this.state = {
        menuIds: new Set(),
        grants: {},
        menuLinkedCodes: new Set(),
        grantCount: 0,
      };
      this.emit();
      return;
    }

    const assignableIds = allMenuIds.filter((id) => !menuById.get(id)?.isPublic);
    const nextMenus = new Set(assignableIds);
    const nextGrants = { ...this.state.grants };
    for (const id of nextMenus) {
      const permCode = menuById.get(id)?.permissionCode;
      if (permCode && !nextGrants[permCode]) {
        const def = catalogByCode.get(permCode);
        nextGrants[permCode] = {
          permissionCode: permCode,
          scopeType: def?.supportsDataScope ? 'Self' : 'Company',
          includeSubDepartments: false,
          specificDepartmentIds: [],
        };
      }
    }
    this.state = {
      menuIds: nextMenus,
      grants: nextGrants,
      menuLinkedCodes: this.computeLinkedCodes(nextMenus, menuById),
      grantCount: Object.keys(nextGrants).length,
    };
    this.emit();
  }

  toggleMenuNode(
    id: string,
    checked: boolean,
    subtreeIdsById: ReadonlyMap<string, string[]>,
    menuById: ReadonlyMap<string, MenuTreeNodeDto>,
    catalogByCode: ReadonlyMap<string, PermissionCatalogItem>,
  ) {
    const subtreeIds = subtreeIdsById.get(id) ?? [id];
    const ancestors = collectAncestorIds(id, menuById);
    const nextMenuIds = new Set(this.state.menuIds);

    if (checked) {
      for (const nodeId of subtreeIds) {
        if (!menuById.get(nodeId)?.isPublic) {
          nextMenuIds.add(nodeId);
        }
      }
      for (const ancestorId of ancestors) {
        if (!menuById.get(ancestorId)?.isPublic) {
          nextMenuIds.add(ancestorId);
        }
      }
    } else {
      for (const nodeId of subtreeIds) {
        nextMenuIds.delete(nodeId);
      }
      // Auto-prune ancestor Directories that no longer have any checked descendant
      for (const ancestorId of ancestors) {
        const anc = menuById.get(ancestorId);
        if (anc?.type === 'Directory') {
          const descIds = (subtreeIdsById.get(ancestorId) ?? []).filter((childId) => childId !== ancestorId);
          if (!descIds.some((childId) => nextMenuIds.has(childId))) {
            nextMenuIds.delete(ancestorId);
          }
        }
      }
    }

    const affectedCodes = new Set<string>();
    for (const nodeId of subtreeIds) {
      const n = menuById.get(nodeId);
      if (n?.permissionCode) affectedCodes.add(n.permissionCode);
    }
    for (const ancestorId of ancestors) {
      const anc = menuById.get(ancestorId);
      if (anc?.permissionCode) affectedCodes.add(anc.permissionCode);
    }

    const nextLinkedCodes = this.computeLinkedCodes(nextMenuIds, menuById);
    let nextGrants = this.state.grants;
    if (affectedCodes.size > 0) {
      nextGrants = { ...this.state.grants };
      for (const code of affectedCodes) {
        if (nextLinkedCodes.has(code)) {
          if (!nextGrants[code]) {
            const def = catalogByCode.get(code);
            nextGrants[code] = {
              permissionCode: code,
              scopeType: def?.supportsDataScope ? 'Self' : 'Company',
              includeSubDepartments: false,
              specificDepartmentIds: [],
            };
          }
        } else {
          delete nextGrants[code];
        }
      }
    }

    this.state = {
      menuIds: nextMenuIds,
      grants: nextGrants,
      menuLinkedCodes: nextLinkedCodes,
      grantCount: Object.keys(nextGrants).length,
    };
    this.emit();
  }

  toggleCatalogGrant(item: PermissionCatalogItem, checked: boolean) {
    const nextGrants = { ...this.state.grants };
    if (checked) {
      nextGrants[item.code] = {
        permissionCode: item.code,
        scopeType: item.supportsDataScope ? 'Self' : 'Company',
        includeSubDepartments: false,
        specificDepartmentIds: [],
      };
    } else {
      delete nextGrants[item.code];
    }
    this.state = {
      ...this.state,
      grants: nextGrants,
      grantCount: Object.keys(nextGrants).length,
    };
    this.emit();
  }

  updateCatalogScope(code: string, scopeType: DataScopeType) {
    const g = this.state.grants[code];
    if (!g) return;
    this.state = {
      ...this.state,
      grants: {
        ...this.state.grants,
        [code]: {
          ...g,
          scopeType,
          includeSubDepartments:
            (scopeType === 'Department' || scopeType === 'SpecificDepartments') && g.includeSubDepartments,
          specificDepartmentIds: scopeType === 'SpecificDepartments' ? g.specificDepartmentIds : [],
        },
      },
    };
    this.emit();
  }

  updateCatalogIncludeSub(code: string, includeSubDepartments: boolean) {
    const g = this.state.grants[code];
    if (!g) return;
    this.state = {
      ...this.state,
      grants: {
        ...this.state.grants,
        [code]: { ...g, includeSubDepartments },
      },
    };
    this.emit();
  }

  updateCatalogDepartments(code: string, specificDepartmentIds: string[]) {
    const g = this.state.grants[code];
    if (!g) return;
    this.state = {
      ...this.state,
      grants: {
        ...this.state.grants,
        [code]: { ...g, specificDepartmentIds },
      },
    };
    this.emit();
  }

  private computeLinkedCodes(
    menuIds: ReadonlySet<string>,
    menuById: ReadonlyMap<string, MenuTreeNodeDto>,
  ): Set<string> {
    const linked = new Set<string>();
    for (const id of menuIds) {
      const node = menuById.get(id);
      if (node?.permissionCode) {
        linked.add(node.permissionCode);
      }
    }
    return linked;
  }

  private emit() {
    for (const listener of this.listeners) {
      listener();
    }
  }
}

const MenuNodeCell: React.FC<{
  node: MenuRow;
  store: RoleGrantsStore;
  assignableDescIds: readonly string[];
  hasSubtree: boolean;
  filteringMenus: boolean;
  grantsDisabled: boolean;
  onToggle: (id: string, checked: boolean) => void;
}> = React.memo(({
  node,
  store,
  assignableDescIds,
  hasSubtree,
  filteringMenus,
  grantsDisabled,
  onToggle,
}) => {
  const { t, translateMenuTitle } = useI18n();

  const checkState = useSyncExternalStore(
    store.subscribe,
    () => {
      if (node.isPublic) return 'checked';
      const { menuIds } = store.getSnapshot();
      let checkedDescCount = 0;
      for (const id of assignableDescIds) {
        if (menuIds.has(id)) checkedDescCount += 1;
      }
      const isDirectory = node.type === 'Directory';
      const isChecked = isDirectory
        ? assignableDescIds.length > 0
          ? checkedDescCount === assignableDescIds.length
          : menuIds.has(node.id)
        : menuIds.has(node.id);
      const isIndeterminate = isDirectory
        ? checkedDescCount > 0 && checkedDescCount < assignableDescIds.length
        : !isChecked && checkedDescCount > 0;
      return isIndeterminate ? 'indeterminate' : isChecked ? 'checked' : 'unchecked';
    },
  );

  return (
    <Space size={8}>
      <Checkbox
        aria-label={t('permissions.selectNode', { code: node.code })}
        checked={checkState === 'checked'}
        indeterminate={checkState === 'indeterminate'}
        disabled={grantsDisabled || node.isPublic || (filteringMenus && hasSubtree)}
        onChange={(e) => onToggle(node.id, e.target.checked)}
      />
      {renderMenuIcon(node.icon)}
      <span>{translateMenuTitle(node.code, node.title)}</span>
      <Tag color={MENU_TYPE_TAG[node.type].color}>{t(MENU_TYPE_TAG[node.type].label)}</Tag>
      {node.isPublic && <Tag color="cyan">{t('permissions.publicDefault')}</Tag>}
      {!node.isVisible && node.type === 'Menu' && <Tag>{t('permissions.hidden')}</Tag>}
      {!node.isActive && <Tag color="error">{t('permissions.inactive')}</Tag>}
    </Space>
  );
});

const CatalogEnabledCell: React.FC<{
  item: PermissionCatalogItem;
  store: RoleGrantsStore;
  grantsDisabled: boolean;
}> = React.memo(({ item, store, grantsDisabled }) => {
  const { t } = useI18n();
  const checked = useSyncExternalStore(
    store.subscribe,
    () => Boolean(store.getSnapshot().grants[item.code]),
  );

  return (
    <Checkbox
      aria-label={t('permissions.enableGrant', { code: item.code })}
      checked={checked}
      disabled={grantsDisabled}
      onChange={(e) => store.toggleCatalogGrant(item, e.target.checked)}
    />
  );
});

const CatalogCodeCell: React.FC<{
  code: string;
  store: RoleGrantsStore;
}> = React.memo(({ code, store }) => {
  const { t } = useI18n();
  const isLinked = useSyncExternalStore(
    store.subscribe,
    () => store.getSnapshot().menuLinkedCodes.has(code),
  );

  return (
    <Space size={4} wrap>
      <Typography.Text code>{code}</Typography.Text>
      {isLinked && <Tag color="green">{t('permissions.linked')}</Tag>}
    </Space>
  );
});

const CatalogScopeCell: React.FC<{
  item: PermissionCatalogItem;
  store: RoleGrantsStore;
  grantsDisabled: boolean;
  scopeOptions: readonly { label: string; value: DataScopeType }[];
}> = React.memo(({ item, store, grantsDisabled, scopeOptions }) => {
  const { t } = useI18n();
  const scopeType = useSyncExternalStore(
    store.subscribe,
    () => store.getSnapshot().grants[item.code]?.scopeType,
  );

  if (!scopeType || !item.supportsDataScope) {
    return <Typography.Text type="secondary">-</Typography.Text>;
  }

  return (
    <Select<DataScopeType>
      aria-label={t('permissions.scopeLabel', { code: item.code })}
      size="small"
      style={{ width: '100%' }}
      allowClear={false}
      disabled={grantsDisabled}
      options={scopeOptions as { label: string; value: DataScopeType }[]}
      value={scopeType}
      onChange={(nextScope) => store.updateCatalogScope(item.code, nextScope)}
    />
  );
});

const CatalogDeptCell: React.FC<{
  item: PermissionCatalogItem;
  store: RoleGrantsStore;
  grantsDisabled: boolean;
  deptLoading: boolean;
  deptSuccess: boolean;
  deptOptions: readonly { label: string; value: string }[];
}> = React.memo(({ item, store, grantsDisabled, deptLoading, deptSuccess, deptOptions }) => {
  const { t } = useI18n();
  const grant = useSyncExternalStore(
    store.subscribe,
    () => store.getSnapshot().grants[item.code],
  );

  if (!grant || !item.supportsDataScope) return null;

  return (
    <Space orientation="vertical" size={4} style={{ width: '100%' }}>
      {(grant.scopeType === 'Department' || grant.scopeType === 'SpecificDepartments') && (
        <Checkbox
          checked={grant.includeSubDepartments}
          disabled={grantsDisabled}
          onChange={(e) => store.updateCatalogIncludeSub(item.code, e.target.checked)}
        >
          {t('permissions.includeSub')}
        </Checkbox>
      )}
      {grant.scopeType === 'SpecificDepartments' && (
        <Select<string[]>
          aria-label={t('permissions.deptLabel', { code: item.code })}
          mode="multiple"
          size="small"
          style={{ width: '100%' }}
          placeholder={t('permissions.chooseDepartments')}
          disabled={grantsDisabled || !deptSuccess}
          loading={deptLoading}
          showSearch
          optionFilterProp="label"
          options={deptOptions as { label: string; value: string }[]}
          value={grant.specificDepartmentIds}
          onChange={(ids) => store.updateCatalogDepartments(item.code, ids)}
        />
      )}
    </Space>
  );
});

export interface RoleGrantsDrawerProps {
  grantRole: RoleDto | null;
  canGrantRole: boolean;
  onClose: () => void;
}

export const RoleGrantsDrawer: React.FC<RoleGrantsDrawerProps> = React.memo(({
  grantRole,
  canGrantRole,
  onClose,
}) => {
  const { t, locale, translateMenuTitle } = useI18n();
  const { message } = AntdApp.useApp();
  const { user: currentUser, hasPermission } = useAuth();
  const qc = useQueryClient();

  const scopeOptions = useMemo<{ label: string; value: DataScopeType }[]>(
    () => [
      { label: t('permissions.scopeSelf'), value: 'Self' },
      { label: t('permissions.scopeDepartment'), value: 'Department' },
      { label: t('permissions.scopeSpecific'), value: 'SpecificDepartments' },
      { label: t('permissions.scopeCompany'), value: 'Company' },
    ],
    [t],
  );

  const [store] = useState(() => new RoleGrantsStore());
  const snapshot = useSyncExternalStore(store.subscribe, store.getSnapshot);

  const [expandedMenuKeys, setExpandedMenuKeys] = useState<React.Key[] | null>(null);
  const [menuKeyword, setMenuKeyword] = useState('');
  const [apiKeyword, setApiKeyword] = useState('');
  const deferredMenuKeyword = useDeferredValue(menuKeyword);
  const deferredApiKeyword = useDeferredValue(apiKeyword);
  const previewRef = useRef<HTMLUListElement>(null);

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
  const assignableDescIdsById = useMemo(() => {
    const map = new Map<string, string[]>();
    for (const [id, subtreeIds] of subtreeIdsById) {
      map.set(
        id,
        subtreeIds.filter((childId) => childId !== id && !menuById.get(childId)?.isPublic),
      );
    }
    return map;
  }, [menuById, subtreeIdsById]);
  const catalogByCode = useMemo(
    () => new Map((catalogQuery.data ?? []).map((item) => [item.code, item])),
    [catalogQuery.data],
  );

  // Reset draft store synchronously without emitting during render, and refresh linked codes when menu tree loads
  const [prevRoleKey, setPrevRoleKey] = useState<string>('');
  const roleKey = grantRole ? `${grantRole.id}:${grantRole.rowVersion}` : '';
  if (roleKey !== prevRoleKey) {
    setPrevRoleKey(roleKey);
    setMenuKeyword('');
    setApiKeyword('');
    setExpandedMenuKeys(null);
    store.reset(grantRole, menuById, false);
  }
  const [prevMenuById, setPrevMenuById] = useState(menuById);
  if (menuById !== prevMenuById) {
    setPrevMenuById(menuById);
    store.recomputeLinkedCodes(menuById, false);
  }

  const filteringMenus = Boolean(deferredMenuKeyword.trim());
  const filteringCatalog = Boolean(deferredApiKeyword.trim());
  const effectiveExpandedMenuKeys = filteringMenus ? allMenuIds : expandedMenuKeys ?? allMenuIds;
  const visibleMenus = useMemo(
    () => toMenuRows(filterMenuTree(menuTree, deferredMenuKeyword, translateMenuTitle)),
    [menuTree, deferredMenuKeyword, translateMenuTitle],
  );
  const visibleCatalog = useMemo(() => {
    const keyword = deferredApiKeyword.trim().toLowerCase();
    return (catalogQuery.data ?? []).flatMap((item) => {
      const displayName = resolvePermissionName(item.code, item.displayName, locale);
      const matches = !keyword || [item.code, item.displayName, displayName, item.resource, item.operation]
        .some((value) => value.toLowerCase().includes(keyword));
      return matches ? [{ ...item, displayName }] : [];
    });
  }, [catalogQuery.data, deferredApiKeyword, locale]);

  const deptOptions = useMemo(
    () => flattenDepartments(deptQuery.data ?? [], { includeCode: true }).map(({ label, value }) => ({ label, value })),
    [deptQuery.data],
  );
  const deptLabelById = useMemo(
    () => new Map(deptOptions.map((opt) => [opt.value, opt.label.trim()])),
    [deptOptions],
  );
  const scopeLabelByType = useMemo(
    () => new Map(scopeOptions.map((opt) => [opt.value, opt.label])),
    [scopeOptions],
  );

  const isEditingOwnRole = useMemo(
    () => Boolean(grantRole && currentUser?.roles.some((r) => r.toLowerCase() === grantRole.name.toLowerCase())),
    [currentUser?.roles, grantRole],
  );
  const isGrantReadOnly = !canGrantRole || Boolean(grantRole?.isSystemProtected) || isEditingOwnRole;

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
      onClose();
      await qc.invalidateQueries({ queryKey: rolesKeys.all });
    },
  });

  const handleToggleMenuNode = useCallback(
    (id: string, checked: boolean) => {
      store.toggleMenuNode(id, checked, subtreeIdsById, menuById, catalogByCode);
    },
    [catalogByCode, menuById, store, subtreeIdsById],
  );

  const handleSelectAllMenus = useCallback(
    (selectAll: boolean) => {
      store.setAllMenus(selectAll, allMenuIds, menuById, catalogByCode);
    },
    [allMenuIds, catalogByCode, menuById, store],
  );

  const diffSummary = useMemo(() => {
    if (!grantRole) return [];
    const { menuIds: draftMenuIds, grants: draftGrants } = snapshot;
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
      const label = scopeLabelByType.get(grant.scopeType) ?? grant.scopeType;
      const sub = grant.includeSubDepartments ? t('permissions.sub') : '';
      if (grant.scopeType === 'Department') return label + sub;
      if (grant.scopeType !== 'SpecificDepartments') return label;
      const names = grant.specificDepartmentIds.map((id) => deptLabelById.get(id) ?? id);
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
  }, [grantRole, snapshot, menuById, deptLabelById, scopeLabelByType, locale, t, translateMenuTitle]);

  const grantsDisabled = isGrantReadOnly || !menuTreeQuery.isSuccess || !catalogQuery.isSuccess || saveGrantsMutation.isPending;
  const canSaveGrants = !grantsDisabled && diffSummary.length > 0;

  const handleSaveGrants = () => {
    if (!grantRole || !canSaveGrants) return;
    const grantsList = Object.values(snapshot.grants);
    const invalidSpecific = grantsList.find(
      (g) => g.scopeType === 'SpecificDepartments' && g.specificDepartmentIds.length === 0,
    );
    if (invalidSpecific) {
      message.warning(t('permissions.requireDepartment', { code: invalidSpecific.permissionCode }));
      return;
    }
    saveGrantsMutation.mutate({
      roleId: grantRole.id,
      rowVersion: grantRole.rowVersion,
      grants: grantsList,
      menuIds: Array.from(snapshot.menuIds),
    });
  };

  // Menu and catalog column definitions never depend on draftMenuIds or draftGrants,
  // so toggling any permission updates only affected cells instead of re-rendering the entire tables.
  const menuTreeColumns = useMemo<TableColumnsType<MenuRow>>(
    () => [
      {
        title: t('permissions.node'),
        dataIndex: 'title',
        key: 'title',
        render: (_, node) => (
          <MenuNodeCell
            node={node}
            store={store}
            assignableDescIds={assignableDescIdsById.get(node.id) ?? []}
            hasSubtree={(subtreeIdsById.get(node.id)?.length ?? 1) > 1}
            filteringMenus={filteringMenus}
            grantsDisabled={grantsDisabled}
            onToggle={handleToggleMenuNode}
          />
        ),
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
    [assignableDescIdsById, filteringMenus, grantsDisabled, handleToggleMenuNode, store, subtreeIdsById, t],
  );

  const catalogColumns = useMemo<TableColumnsType<PermissionCatalogItem>>(
    () => [
      {
        title: t('common.enabled'),
        key: 'enabled',
        width: 70,
        render: (_, item) => (
          <CatalogEnabledCell item={item} store={store} grantsDisabled={grantsDisabled} />
        ),
      },
      {
        title: t('permissions.apiCode'),
        dataIndex: 'code',
        key: 'code',
        width: 210,
        render: (_, { code }) => <CatalogCodeCell code={code} store={store} />,
      },
      { title: t('permissions.name'), dataIndex: 'displayName', key: 'displayName', width: 150 },
      {
        title: t('permissions.dataScope'),
        key: 'scope',
        width: 200,
        render: (_, item) => (
          <CatalogScopeCell
            item={item}
            store={store}
            grantsDisabled={grantsDisabled}
            scopeOptions={scopeOptions}
          />
        ),
      },
      {
        title: t('permissions.departments'),
        key: 'subAndSpecific',
        render: (_, item) => (
          <CatalogDeptCell
            item={item}
            store={store}
            grantsDisabled={grantsDisabled}
            deptLoading={deptQuery.isLoading}
            deptSuccess={deptQuery.isSuccess}
            deptOptions={deptOptions}
          />
        ),
      },
    ],
    [deptOptions, deptQuery.isLoading, deptQuery.isSuccess, grantsDisabled, scopeOptions, store, t],
  );

  return (
    <Drawer
      title={t('permissions.grantsTitle', { name: grantRole?.name ?? '' })}
      size="min(1120px, 100vw)"
      open={Boolean(grantRole)}
      destroyOnHidden
      onClose={onClose}
      styles={{ body: { padding: 'clamp(12px, 2vw, 24px)' } }}
      footer={
        isGrantReadOnly ? null : (
          <div style={{ display: 'flex', justifyContent: 'flex-end' }}>
            <Space wrap>
              {diffSummary.length > 0 && (
                <Button type="link" size="small" onClick={() => previewRef.current?.focus()}>
                  {t('permissions.preview', { count: diffSummary.length })}
                </Button>
              )}
              <Button onClick={onClose}>{t('common.cancel')}</Button>
              <Button
                type="primary"
                disabled={!canSaveGrants}
                loading={saveGrantsMutation.isPending}
                onClick={handleSaveGrants}
              >
                {t('permissions.saveGrants')}
              </Button>
            </Space>
          </div>
        )
      }
    >
      <div className="page-stack">
        {grantRole?.isSystemProtected && (
          <Alert type="warning" showIcon title={t('permissions.protectedRole')} />
        )}
        {!grantRole?.isSystemProtected && isEditingOwnRole && (
          <Alert type="warning" showIcon title={t('permissions.ownRole')} />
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

        <Card
          title={t('permissions.resources')}
          extra={<Tag color="blue">{t('permissions.selected', { count: snapshot.menuIds.size })}</Tag>}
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
          <Table<MenuRow>
            rowKey="id"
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
        </Card>

        <Card
          title={t('permissions.apiPermissions')}
          extra={<Tag color="blue">{t('permissions.selected', { count: snapshot.grantCount })}</Tag>}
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
          <Table<PermissionCatalogItem>
            rowKey="code"
            columns={catalogColumns}
            dataSource={visibleCatalog}
            loading={catalogQuery.isLoading}
            pagination={false}
            size="small"
            scroll={{ x: 930 }}
            locale={{ emptyText: <Empty description={filteringCatalog ? t('permissions.noApiMatch') : t('permissions.noApi')} /> }}
          />
        </Card>
      </div>
    </Drawer>
  );
});
