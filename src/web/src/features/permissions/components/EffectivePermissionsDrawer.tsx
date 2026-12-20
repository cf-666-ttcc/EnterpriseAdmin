import React, { useMemo, useState } from 'react';
import {
  Alert,
  Descriptions,
  Drawer,
  Empty,
  Input,
  Select,
  Space,
  Spin,
  Table,
  Tag,
  Typography,
} from 'antd';
import type { ColumnsType } from 'antd/es/table';
import { useQuery } from '@tanstack/react-query';
import { useI18n } from '@/shared/i18n';
import { resolvePermissionName } from '@/shared/i18n/menuDefaults';
import { formatApiErrorDescription } from '@/shared/utils/formErrors';
import { organizationDirectoryApi } from '@/api/organization';
import { permissionsApi } from '../api';
import { rolesKeys } from '../api/queryKeys';
import type { EffectivePermissionItemDto } from '../types';

export interface EffectivePermissionsDrawerProps {
  open: boolean;
  initialUserId?: string | null;
  onClose: () => void;
}

const SCOPE_COLORS: Record<string, string> = {
  Company: 'green',
  SpecificDepartments: 'geekblue',
  Department: 'blue',
  Self: 'default',
};

export const EffectivePermissionsDrawer: React.FC<EffectivePermissionsDrawerProps> = ({
  open,
  initialUserId,
  onClose,
}) => {
  const { t, locale } = useI18n();
  const [selectedUserId, setSelectedUserId] = useState<string | undefined>(
    initialUserId ?? undefined,
  );
  const [userSearch, setUserSearch] = useState('');
  const [permFilter, setPermFilter] = useState('');

  const usersQuery = useQuery({
    queryKey: ['permissions', 'effective-user-picker', userSearch],
    enabled: open,
    queryFn: ({ signal }) =>
      organizationDirectoryApi.listUsers(
        { page: 1, pageSize: 30, keyword: userSearch.trim() || undefined },
        signal,
      ),
  });

  const effectiveQuery = useQuery({
    queryKey: selectedUserId ? rolesKeys.effective(selectedUserId) : ['permissions', 'effective', 'none'],
    enabled: open && Boolean(selectedUserId),
    queryFn: ({ signal }) => permissionsApi.getEffectivePermissions(selectedUserId!, signal),
  });

  const userOptions = useMemo(
    () =>
      (usersQuery.data?.items ?? []).map((u) => ({
        value: u.id,
        label: `${u.displayName} (${u.userName})${u.departmentName ? ` · ${u.departmentName}` : ''}`,
      })),
    [usersQuery.data],
  );

  const filteredItems = useMemo(() => {
    const items = effectiveQuery.data?.effectivePermissions ?? [];
    const needle = permFilter.trim().toLowerCase();
    if (!needle) return items;
    return items.filter(
      (item) =>
        item.permissionCode.toLowerCase().includes(needle) ||
        item.displayName.toLowerCase().includes(needle) ||
        item.moduleKey.toLowerCase().includes(needle),
    );
  }, [effectiveQuery.data, permFilter]);

  const formatScopeLabel = (scopeType: string) => {
    switch (scopeType) {
      case 'Company':
        return t('permissions.effectiveCompanyWide');
      case 'Department':
        return t('permissions.scopeDepartment');
      case 'SpecificDepartments':
        return t('permissions.scopeSpecific');
      default:
        return t('permissions.effectiveSelfOnly');
    }
  };

  const columns = useMemo<ColumnsType<EffectivePermissionItemDto>>(
    () => [
      {
        title: t('permissions.apiCode'),
        key: 'permissionCode',
        width: 220,
        render: (_, item) => (
          <Space orientation="vertical" size={2}>
            <Typography.Text code>{item.permissionCode}</Typography.Text>
            <Typography.Text type="secondary" style={{ fontSize: 12 }}>
              {resolvePermissionName(item.permissionCode, item.displayName, locale)}
            </Typography.Text>
          </Space>
        ),
      },
      {
        title: t('permissions.effectiveModule'),
        key: 'moduleKey',
        width: 140,
        render: (_, item) => (
          <Space orientation="vertical" size={2}>
            <Tag>{item.moduleKey}</Tag>
            {item.blockedByDisabledModule && (
              <Tag color="error">{t('permissions.effectiveBlockedModule')}</Tag>
            )}
          </Space>
        ),
      },
      {
        title: t('permissions.effectiveFinalScope'),
        key: 'finalScopeType',
        width: 150,
        render: (_, item) => (
          <Tag color={SCOPE_COLORS[item.finalScopeType] ?? 'default'}>
            {formatScopeLabel(item.finalScopeType)}
          </Tag>
        ),
      },
      {
        title: t('permissions.effectiveResolvedDepts'),
        key: 'resolvedDepartments',
        render: (_, item) => {
          if (item.isCompanyWide) {
            return <Tag color="green">{t('permissions.effectiveCompanyWide')}</Tag>;
          }
          if (item.resolvedDepartments.length === 0) {
            return <Typography.Text type="secondary">{t('permissions.effectiveSelfOnly')}</Typography.Text>;
          }
          return (
            <Space wrap size={[4, 4]}>
              {item.resolvedDepartments.map((d) => (
                <Tag key={d.id}>{d.name}</Tag>
              ))}
            </Space>
          );
        },
      },
      {
        title: t('permissions.effectiveSources'),
        key: 'sources',
        render: (_, item) => (
          <Space wrap size={[4, 4]}>
            {item.sources.map((src, idx) => (
              <Tag key={`${src.roleId}-${idx}`} color="purple">
                {src.roleName} · {formatScopeLabel(src.scopeType)}
                {src.includeSubDepartments ? t('permissions.sub') : ''}
              </Tag>
            ))}
          </Space>
        ),
      },
    ],
    // eslint-disable-next-line react-hooks/exhaustive-deps
    [locale, t],
  );

  const data = effectiveQuery.data;

  return (
    <Drawer
      title={t('permissions.effectiveTitle')}
      open={open}
      size={960}
      destroyOnHidden
      onClose={() => {
        setPermFilter('');
        onClose();
      }}
    >
      <Space orientation="vertical" size="middle" style={{ width: '100%' }}>
        <Select
          showSearch
          allowClear
          filterOption={false}
          style={{ width: '100%' }}
          placeholder={t('permissions.effectiveSelectUser')}
          value={selectedUserId}
          onSearch={setUserSearch}
          onChange={(val) => setSelectedUserId(val)}
          loading={usersQuery.isFetching}
          options={userOptions}
        />

        {!selectedUserId && <Alert type="info" showIcon title={t('permissions.effectivePrompt')} />}

        {effectiveQuery.isError && (
          <Alert
            type="error"
            showIcon
            title={formatApiErrorDescription(effectiveQuery.error, t('permissions.effectiveLoadFailed'))}
          />
        )}

        {effectiveQuery.isLoading && (
          <div style={{ textAlign: 'center', padding: 32 }}>
            <Spin />
          </div>
        )}

        {data && (
          <>
            <Descriptions bordered size="small" column={3} title={t('permissions.effectiveUserInfo')}>
              <Descriptions.Item label={t('permissions.userName')}>
                {data.user.displayName} ({data.user.userName})
              </Descriptions.Item>
              <Descriptions.Item label={t('permissions.department')}>
                {data.user.departmentName || t('common.none')}
              </Descriptions.Item>
              <Descriptions.Item label={t('permissions.position')}>
                {data.user.positionName || t('common.none')}
              </Descriptions.Item>
              <Descriptions.Item label={t('permissions.status')}>
                <Space size={4}>
                  <Tag color={data.user.isActive ? 'success' : 'default'}>
                    {data.user.isActive ? t('permissions.activeStatus') : t('permissions.inactiveStatus')}
                  </Tag>
                  {data.user.isLockedOut && <Tag color="error">{t('permissions.lockedStatus')}</Tag>}
                  {data.user.isSystemAdmin && (
                    <Tag color="purple">{t('permissions.effectiveSystemAdmin')}</Tag>
                  )}
                </Space>
              </Descriptions.Item>
              <Descriptions.Item label={t('permissions.effectiveRoles')} span={2}>
                {data.roles.length === 0 ? (
                  <Typography.Text type="secondary">{t('permissions.effectiveNoRoles')}</Typography.Text>
                ) : (
                  <Space wrap size={[4, 4]}>
                    {data.roles.map((r) => (
                      <Tag key={r.id} color={r.isSystemProtected ? 'purple' : 'blue'}>
                        {r.name}
                      </Tag>
                    ))}
                  </Space>
                )}
              </Descriptions.Item>
            </Descriptions>

            <Space wrap>
              <Tag color="blue">
                {t('permissions.effectiveMenuCount', { count: data.accessibleMenuCount })}
              </Tag>
              <Tag color="cyan">
                {t('permissions.effectiveButtonCount', { count: data.buttonCodes.length })}
              </Tag>
            </Space>

            <Input.Search
              allowClear
              placeholder={t('permissions.effectiveSearchPlaceholder')}
              value={permFilter}
              onChange={(e) => setPermFilter(e.target.value)}
            />

            <Table<EffectivePermissionItemDto>
              rowKey="permissionCode"
              size="small"
              columns={columns}
              dataSource={filteredItems}
              locale={{ emptyText: <Empty description={t('permissions.effectiveEmpty')} /> }}
              pagination={{ pageSize: 15, showSizeChanger: true }}
              scroll={{ x: 840 }}
              rowClassName={(item) => (item.blockedByDisabledModule ? 'row-disabled-module' : '')}
            />
          </>
        )}
      </Space>
    </Drawer>
  );
};
