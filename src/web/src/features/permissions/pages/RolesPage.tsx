import { PageContainer } from '@ant-design/pro-components/layout';
import { ProTable, type ProColumns } from '@ant-design/pro-components/table';
import React, { useCallback, useMemo, useState } from 'react';
import {
  App as AntdApp,
  Button,
  Empty,
  Popconfirm,
  Space,
  Tag,
  Tooltip,
} from 'antd';
import {
  AuditOutlined,
  CopyOutlined,
  DeleteOutlined,
  EditOutlined,
  PlusOutlined,
  ReloadOutlined,
  SafetyCertificateOutlined,
  TeamOutlined,
} from '@ant-design/icons';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { permissionsApi } from '../api';
import { useAuth } from '@/app/providers/AuthContext';
import type { RoleDto } from '../types';
import { useI18n } from '@/shared/i18n';
import { formatApiErrorDescription } from '@/shared/utils/formErrors';
import { BUTTON_CODES } from '../constants/buttonCodes';
import { rolesKeys } from '../api/queryKeys';
import { useResizableColumns } from '@/shared/hooks/useResizableColumns';
import { RoleFormModal } from '../components/RoleFormModal';
import { RoleGrantsDrawer } from '../components/RoleGrantsDrawer';
import { RoleCloneModal } from '../components/RoleCloneModal';
import { RoleMembersDrawer } from '../components/RoleMembersDrawer';
import { EffectivePermissionsDrawer } from '../components/EffectivePermissionsDrawer';

export const RolesPage: React.FC = () => {
  const { t } = useI18n();
  const { message } = AntdApp.useApp();
  const qc = useQueryClient();
  const { hasPermission, hasButton, user: currentUser } = useAuth();
  const canManage = hasPermission('roles.manage');
  const canReadUsers = hasPermission('users.read');
  const canManageUsers = hasPermission('users.manage');
  const canCreateRole = canManage && hasButton(BUTTON_CODES.ROLES_CREATE);
  const canEditRole = canManage && hasButton(BUTTON_CODES.ROLES_EDIT);
  const canGrantRole = canManage && hasButton(BUTTON_CODES.ROLES_GRANT);
  const canDeleteRole = canManage && hasButton(BUTTON_CODES.ROLES_DELETE);
  const canCloneRole = canManage && hasButton(BUTTON_CODES.ROLES_CLONE);
  const canManageRoleMembers = canManage && canManageUsers && hasButton(BUTTON_CODES.ROLES_MEMBERS);
  const canViewRoleMembers = hasPermission('roles.read') && canReadUsers;

  const [roleModalOpen, setRoleModalOpen] = useState(false);
  const [editingRole, setEditingRole] = useState<RoleDto | null>(null);
  const [grantRole, setGrantRole] = useState<RoleDto | null>(null);
  const [cloneSourceRole, setCloneSourceRole] = useState<RoleDto | null>(null);
  const [membersRole, setMembersRole] = useState<RoleDto | null>(null);
  const [effectiveOpen, setEffectiveOpen] = useState(false);

  const rolesQuery = useQuery({
    queryKey: rolesKeys.all,
    queryFn: ({ signal }) => permissionsApi.listRoles(signal),
  });

  const deleteMutation = useMutation({
    mutationFn: (role: RoleDto) => permissionsApi.deleteRole(role.id, role.rowVersion),
    onSuccess: async () => {
      message.success(t('permissions.deleteRoleSuccess'));
      await qc.invalidateQueries({ queryKey: rolesKeys.all });
    },
    onError: (err) => {
      message.error(formatApiErrorDescription(err, t('permissions.deleteRoleFailed')));
    },
  });

  const openGrantDrawer = useCallback((role: RoleDto) => {
    setGrantRole(role);
  }, []);

  const closeGrantDrawer = useCallback(() => {
    setGrantRole(null);
  }, []);

  const ownRoleNames = useMemo(
    () => new Set((currentUser?.roles ?? []).map((r) => r.toLowerCase())),
    [currentUser?.roles],
  );

  const roleColumns = useMemo<ProColumns<RoleDto>[]>(
    () => [
      { title: t('permissions.roleName'), dataIndex: 'name', key: 'name', width: 170 },
      { title: t('common.description'), dataIndex: 'description', key: 'description' },
      {
        title: t('permissions.type'),
        dataIndex: 'isSystemProtected',
        key: 'isSystemProtected',
        width: 100,
        render: (_, { isSystemProtected: isSys }) => (
          <Tag color={isSys ? 'purple' : 'default'}>{isSys ? t('permissions.systemRole') : t('permissions.custom')}</Tag>
        ),
      },
      {
        title: t('permissions.memberCount'),
        dataIndex: 'memberCount',
        key: 'memberCount',
        width: 100,
        render: (_, r) => t('permissions.memberCountValue', { count: r.memberCount ?? 0 }),
      },
      {
        title: t('permissions.menuCount'),
        key: 'menuCount',
        width: 120,
        render: (_, r) => t('permissions.count', { count: r.menuIds?.length ?? 0 }),
      },
      {
        title: t('permissions.grantCount'),
        key: 'grantCount',
        width: 120,
        render: (_, r) => t('permissions.count', { count: r.grants?.length ?? 0 }),
      },
      {
        title: t('common.actions'),
        key: 'actions',
        width: 390,
        render: (_, record) => {
          const isOwnRole = ownRoleNames.has(record.name.toLowerCase());
          const hasMembers = (record.memberCount ?? 0) > 0;
          const deleteDisabled = record.isSystemProtected || isOwnRole || hasMembers;
          const deleteTooltip = hasMembers
            ? t('permissions.deleteRoleInUse', { count: record.memberCount ?? 0 })
            : undefined;

          return (
            <Space size="small" wrap>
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
              {canViewRoleMembers && (
                <Button
                  type="link"
                  size="small"
                  icon={<TeamOutlined />}
                  onClick={() => setMembersRole(record)}
                >
                  {t('permissions.members')}
                </Button>
              )}
              {canCloneRole && (
                <Button
                  type="link"
                  size="small"
                  icon={<CopyOutlined />}
                  onClick={() => setCloneSourceRole(record)}
                >
                  {t('permissions.clone')}
                </Button>
              )}
              {canDeleteRole && !record.isSystemProtected && (
                <Tooltip title={deleteTooltip}>
                  <span>
                    <Popconfirm
                      title={t('permissions.deleteRoleTitle', { name: record.name })}
                      description={t('permissions.deleteRoleDesc')}
                      okText={t('permissions.confirmDelete')}
                      cancelText={t('common.cancel')}
                      disabled={deleteDisabled}
                      onConfirm={() => deleteMutation.mutate(record)}
                    >
                      <Button
                        type="link"
                        danger
                        size="small"
                        icon={<DeleteOutlined />}
                        disabled={deleteDisabled}
                        loading={deleteMutation.isPending && deleteMutation.variables?.id === record.id}
                      >
                        {t('common.delete')}
                      </Button>
                    </Popconfirm>
                  </span>
                </Tooltip>
              )}
            </Space>
          );
        },
      },
    ],
    [
      canCloneRole,
      canDeleteRole,
      canEditRole,
      canGrantRole,
      canViewRoleMembers,
      deleteMutation,
      openGrantDrawer,
      ownRoleNames,
      t,
    ],
  );

  const { columns: resizableColumns, components: tableComponents } = useResizableColumns(
    roleColumns,
    { tableKey: 'permissions.roles' },
  );

  return (
    <PageContainer
      title={<h1>{t('permissions.rolesTitle')}</h1>}
      extra={
        <Space wrap>
          <Button icon={<ReloadOutlined />} onClick={() => void rolesQuery.refetch()} loading={rolesQuery.isFetching}>
            {t('common.refresh')}
          </Button>
          {canViewRoleMembers && (
            <Button icon={<AuditOutlined />} onClick={() => setEffectiveOpen(true)}>
              {t('permissions.effectiveButton')}
            </Button>
          )}
          {canCreateRole && (
            <Button
              type="primary"
              icon={<PlusOutlined />}
              onClick={() => {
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
        <ProTable<RoleDto>
          headerTitle={t('permissions.roles')}
          search={false}
          options={{ reload: false }}
          rowKey="id"
          scroll={{ x: 1120 }}
          columns={resizableColumns}
          components={tableComponents}
          dataSource={rolesQuery.data ?? []}
          loading={rolesQuery.isLoading}
          locale={{ emptyText: <Empty description={t('permissions.noRoles')} /> }}
          pagination={false}
        />

        {roleModalOpen && (
          <RoleFormModal
            key={editingRole?.id ?? 'new'}
            editingRole={editingRole}
            onClose={() => {
              setRoleModalOpen(false);
              setEditingRole(null);
            }}
          />
        )}

        {cloneSourceRole && (
          <RoleCloneModal
            key={cloneSourceRole.id}
            sourceRole={cloneSourceRole}
            onClose={() => setCloneSourceRole(null)}
          />
        )}

        <RoleGrantsDrawer
          grantRole={grantRole}
          canGrantRole={canGrantRole}
          onClose={closeGrantDrawer}
        />

        <RoleMembersDrawer
          role={membersRole}
          canManageMembers={canManageRoleMembers}
          onClose={() => setMembersRole(null)}
        />

        <EffectivePermissionsDrawer
          open={effectiveOpen}
          onClose={() => setEffectiveOpen(false)}
        />
      </div>
    </PageContainer>
  );
};
