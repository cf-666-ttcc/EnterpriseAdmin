import React, { useEffect, useMemo, useState } from 'react';
import { Select, TreeSelect } from 'antd';
import { useQuery } from '@tanstack/react-query';
import { openapiClient, unwrapOpenApi } from '@/api/openapiClient';
import { departmentsKeys, positionsKeys, rolesKeys, usersKeys } from '@/api/queryKeys';
import type { PagedResult } from '@/api/types';
import { useAuthAccess } from '@/app/providers/AuthContext';
import { useI18n } from '@/shared/i18n';

interface DepartmentOptionNode {
  id: string;
  name: string;
  code: string;
  isActive: boolean;
  children: DepartmentOptionNode[];
}

interface PositionOptionItem {
  id: string;
  code: string;
  name: string;
  isActive: boolean;
}

interface UserOptionItem {
  id: string;
  userName: string;
  displayName: string;
  isActive: boolean;
}

interface RoleOptionItem {
  id: string;
  name: string;
  description?: string | null;
}

interface TreeOption {
  value: string;
  title: string;
  disabled?: boolean;
  children?: TreeOption[];
}

function mapDeptTree(
  nodes: DepartmentOptionNode[],
  disableInactive: boolean,
  disabledSuffix: string,
  keepValue?: string | null,
): TreeOption[] {
  return nodes.map((n) => ({
    value: n.id,
    title: n.isActive ? `${n.name} (${n.code})` : `${n.name} (${n.code}) ${disabledSuffix}`,
    disabled: disableInactive && !n.isActive && n.id !== keepValue,
    children: n.children.length > 0 ? mapDeptTree(n.children, disableInactive, disabledSuffix, keepValue) : undefined,
  }));
}

export interface DepartmentTreeSelectProps {
  value?: string | string[] | null;
  onChange?: (value: string | string[] | undefined) => void;
  multiple?: boolean;
  placeholder?: string;
  allowClear?: boolean;
  disabled?: boolean;
  disableInactive?: boolean;
  style?: React.CSSProperties;
}

export const DepartmentTreeSelect: React.FC<DepartmentTreeSelectProps> = ({
  value,
  onChange,
  multiple = false,
  placeholder,
  allowClear = true,
  disabled = false,
  disableInactive = false,
  style,
}) => {
  const { t } = useI18n();
  const { hasPermission } = useAuthAccess();
  const canRead = hasPermission('departments.read');
  const disabledSuffix = t('common.disabledSuffix');
  const query = useQuery({
    queryKey: departmentsKeys.tree,
    queryFn: ({ signal }) =>
      unwrapOpenApi<DepartmentOptionNode[]>(
        openapiClient.GET('/api/v1/departments/tree', { signal }),
        'GET',
      ),
    enabled: canRead,
    staleTime: 60_000,
  });

  const treeData = useMemo(
    () => mapDeptTree(query.data ?? [], disableInactive, disabledSuffix, typeof value === 'string' ? value : undefined),
    [disableInactive, disabledSuffix, query.data, value],
  );

  return (
    <TreeSelect
      multiple={multiple}
      value={value ?? undefined}
      onChange={(next) => onChange?.(next ?? undefined)}
      treeData={treeData}
      loading={query.isLoading}
      disabled={disabled || !canRead}
      allowClear={allowClear}
      showSearch
      treeDefaultExpandAll
      treeNodeFilterProp="title"
      placeholder={placeholder ?? t('common.selectDepartment')}
      style={style}
    />
  );
};

export interface PositionSelectProps {
  departmentId?: string | null;
  value?: string | null;
  fallbackLabel?: string | null;
  onChange?: (value: string | undefined) => void;
  placeholder?: string;
  allowClear?: boolean;
  disabled?: boolean;
  activeOnly?: boolean;
  style?: React.CSSProperties;
}

export const PositionSelect: React.FC<PositionSelectProps> = ({
  departmentId,
  value,
  fallbackLabel,
  onChange,
  placeholder,
  allowClear = true,
  disabled = false,
  activeOnly = true,
  style,
}) => {
  const { t } = useI18n();
  const { hasPermission } = useAuthAccess();
  const canRead = hasPermission('positions.read');
  const disabledSuffix = t('common.disabledSuffix');
  const historicalSuffix = t('common.historicalDisabledSuffix');
  const params = useMemo(
    () => ({
      page: 1,
      pageSize: 100,
      departmentId: departmentId ?? undefined,
      isActive: activeOnly ? true : undefined,
    }),
    [activeOnly, departmentId],
  );

  const query = useQuery({
    queryKey: positionsKeys.list(params),
    queryFn: ({ signal }) =>
      unwrapOpenApi<PagedResult<PositionOptionItem>>(
        openapiClient.GET('/api/v1/positions', { params: { query: params }, signal }),
        'GET',
      ),
    enabled: canRead && (!activeOnly || Boolean(departmentId)),
    staleTime: 30_000,
  });

  const options = useMemo(() => {
    const list = (query.data?.items ?? []).map((p) => ({
      value: p.id,
      label: p.isActive ? `${p.name} (${p.code})` : `${p.name} (${p.code}) ${disabledSuffix}`,
      disabled: activeOnly && !p.isActive,
    }));
    if (value && !list.some((opt) => opt.value === value)) {
      const isStillLoading = query.isLoading || !query.isSuccess;
      list.unshift({
        value,
        label: fallbackLabel
          ? isStillLoading
            ? fallbackLabel
            : `${fallbackLabel} ${historicalSuffix}`
          : value,
        disabled: !isStillLoading,
      });
    }
    return list;
  }, [activeOnly, disabledSuffix, fallbackLabel, historicalSuffix, query.data?.items, query.isLoading, query.isSuccess, value]);

  return (
    <Select
      value={value ?? undefined}
      onChange={(next) => onChange?.(next ?? undefined)}
      options={options}
      loading={query.isFetching}
      disabled={disabled || !canRead || (activeOnly && !departmentId)}
      allowClear={allowClear}
      showSearch
      optionFilterProp="label"
      placeholder={activeOnly && !departmentId ? t('common.selectDepartmentFirst') : (placeholder ?? t('common.selectPosition'))}
      style={style}
    />
  );
};

export interface UserSelectProps {
  value?: string | string[] | null;
  onChange?: (value: string | string[] | undefined) => void;
  mode?: 'multiple';
  departmentId?: string;
  placeholder?: string;
  allowClear?: boolean;
  disabled?: boolean;
  style?: React.CSSProperties;
}

export const UserSelect: React.FC<UserSelectProps> = ({
  value,
  onChange,
  mode,
  departmentId,
  placeholder,
  allowClear = true,
  disabled = false,
  style,
}) => {
  const { t } = useI18n();
  const { hasPermission } = useAuthAccess();
  const canRead = hasPermission('users.read');
  const disabledSuffix = t('common.disabledSuffix');
  const [inputKeyword, setInputKeyword] = useState('');
  const [debouncedKeyword, setDebouncedKeyword] = useState('');

  useEffect(() => {
    const timer = window.setTimeout(() => setDebouncedKeyword(inputKeyword), 250);
    return () => window.clearTimeout(timer);
  }, [inputKeyword]);

  const params = useMemo(
    () => ({ page: 1, pageSize: 30, departmentId, keyword: debouncedKeyword.trim() || undefined }),
    [debouncedKeyword, departmentId],
  );

  const query = useQuery({
    queryKey: usersKeys.list(params),
    queryFn: ({ signal }) =>
      unwrapOpenApi<PagedResult<UserOptionItem>>(
        openapiClient.GET('/api/v1/users', { params: { query: params }, signal }),
        'GET',
      ),
    enabled: canRead,
    staleTime: 30_000,
  });

  const options = useMemo(
    () =>
      (query.data?.items ?? []).map((u) => ({
        value: u.id,
        label: u.isActive ? `${u.displayName} (${u.userName})` : `${u.displayName} (${u.userName}) ${disabledSuffix}`,
      })),
    [disabledSuffix, query.data?.items],
  );

  return (
    <Select
      mode={mode}
      value={value ?? undefined}
      onChange={(next) => onChange?.(next ?? undefined)}
      options={options}
      loading={query.isFetching}
      disabled={disabled || !canRead}
      allowClear={allowClear}
      showSearch
      filterOption={false}
      onSearch={setInputKeyword}
      placeholder={placeholder ?? t('common.selectUser')}
      style={style}
    />
  );
};

export interface RoleSelectProps {
  value?: string[] | null;
  onChange?: (value: string[]) => void;
  placeholder?: string;
  disabled?: boolean;
  style?: React.CSSProperties;
}

export const RoleSelect: React.FC<RoleSelectProps> = ({
  value,
  onChange,
  placeholder,
  disabled = false,
  style,
}) => {
  const { t } = useI18n();
  const { hasPermission } = useAuthAccess();
  const canRead = hasPermission('roles.read');

  const query = useQuery({
    queryKey: rolesKeys.all,
    queryFn: ({ signal }) =>
      unwrapOpenApi<RoleOptionItem[]>(
        openapiClient.GET('/api/v1/roles', { signal }),
        'GET',
      ),
    enabled: canRead,
    staleTime: 60_000,
  });

  const options = useMemo(
    () =>
      (query.data ?? []).map((r) => ({
        value: r.id,
        label: r.description ? `${r.name} — ${r.description}` : r.name,
      })),
    [query.data],
  );

  return (
    <Select
      mode="multiple"
      value={value ?? []}
      onChange={(next) => onChange?.(next)}
      options={options}
      loading={query.isLoading}
      disabled={disabled || !canRead}
      showSearch
      optionFilterProp="label"
      placeholder={placeholder ?? t('common.selectRole')}
      style={style}
    />
  );
};
