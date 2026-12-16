import React, { useEffect, useMemo, useState } from 'react';
import { Select, TreeSelect } from 'antd';
import { useQuery } from '@tanstack/react-query';
import { apiRequest } from '@/api/client';
import type { PagedResult } from '@/api/types';
import { useAuth } from '@/app/AuthContext';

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

function mapDeptTree(nodes: DepartmentOptionNode[], disableInactive: boolean, keepValue?: string | null): TreeOption[] {
  return nodes.map((n) => ({
    value: n.id,
    title: n.isActive ? `${n.name} (${n.code})` : `${n.name} (${n.code}) [已停用]`,
    disabled: disableInactive && !n.isActive && n.id !== keepValue,
    children: n.children.length > 0 ? mapDeptTree(n.children, disableInactive, keepValue) : undefined,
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
  placeholder = '请选择部门',
  allowClear = true,
  disabled = false,
  disableInactive = false,
  style,
}) => {
  const { hasPermission } = useAuth();
  const canRead = hasPermission('departments.read');
  const query = useQuery({
    queryKey: ['departments', 'tree'] as const,
    queryFn: ({ signal }) => apiRequest<DepartmentOptionNode[]>('/api/v1/departments/tree', { signal }),
    enabled: canRead,
    staleTime: 60_000,
  });

  const treeData = useMemo(
    () => mapDeptTree(query.data ?? [], disableInactive, typeof value === 'string' ? value : undefined),
    [disableInactive, query.data, value],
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
      placeholder={placeholder}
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
  placeholder = '请选择岗位',
  allowClear = true,
  disabled = false,
  activeOnly = true,
  style,
}) => {
  const { hasPermission } = useAuth();
  const canRead = hasPermission('positions.read');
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
    queryKey: ['positions', 'list', params] as const,
    queryFn: ({ signal }) =>
      apiRequest<PagedResult<PositionOptionItem>>('/api/v1/positions', { query: params, signal }),
    enabled: canRead && (!activeOnly || Boolean(departmentId)),
    staleTime: 30_000,
  });

  const options = useMemo(() => {
    const list = (query.data?.items ?? []).map((p) => ({
      value: p.id,
      label: p.isActive ? `${p.name} (${p.code})` : `${p.name} (${p.code}) [已停用]`,
      disabled: activeOnly && !p.isActive,
    }));
    if (value && !list.some((opt) => opt.value === value)) {
      const isStillLoading = query.isLoading || !query.isSuccess;
      list.unshift({
        value,
        label: fallbackLabel
          ? isStillLoading
            ? fallbackLabel
            : `${fallbackLabel} [历史/已停用]`
          : value,
        disabled: !isStillLoading,
      });
    }
    return list;
  }, [activeOnly, fallbackLabel, query.data?.items, query.isLoading, query.isSuccess, value]);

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
      placeholder={activeOnly && !departmentId ? '请先选择主部门' : placeholder}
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
  placeholder = '搜索并选择用户',
  allowClear = true,
  disabled = false,
  style,
}) => {
  const { hasPermission } = useAuth();
  const canRead = hasPermission('users.read');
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
    queryKey: ['users', 'list', params] as const,
    queryFn: ({ signal }) =>
      apiRequest<PagedResult<UserOptionItem>>('/api/v1/users', { query: params, signal }),
    enabled: canRead,
    staleTime: 30_000,
  });

  const options = useMemo(
    () =>
      (query.data?.items ?? []).map((u) => ({
        value: u.id,
        label: u.isActive ? `${u.displayName} (${u.userName})` : `${u.displayName} (${u.userName}) [已停用]`,
      })),
    [query.data?.items],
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
      placeholder={placeholder}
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
  placeholder = '请选择角色',
  disabled = false,
  style,
}) => {
  const { hasPermission } = useAuth();
  const canRead = hasPermission('roles.read');

  const query = useQuery({
    queryKey: ['roles'] as const,
    queryFn: ({ signal }) => apiRequest<RoleOptionItem[]>('/api/v1/roles', { signal }),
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
      placeholder={placeholder}
      style={style}
    />
  );
};
