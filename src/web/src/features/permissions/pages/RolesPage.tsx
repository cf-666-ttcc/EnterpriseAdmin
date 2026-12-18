import { PageContainer } from '@ant-design/pro-components/layout';
import { ProTable, type ProColumns } from '@ant-design/pro-components/table';
import { ModalForm } from '@ant-design/pro-components/form';
import React, { useCallback, useEffect, useMemo, useState } from 'react';
import {
  App as AntdApp,
  Button,
  Empty,
  Form,
  Input,
  Space,
  Tag,
} from 'antd';
import {
  EditOutlined,
  PlusOutlined,
  ReloadOutlined,
  SafetyCertificateOutlined,
} from '@ant-design/icons';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { permissionsApi } from '../api';
import { useAuth } from '@/app/providers/AuthContext';
import type { RoleDto } from '../types';
import { useI18n } from '@/shared/i18n';
import { BUTTON_CODES } from '../constants/buttonCodes';
import { rolesKeys } from '../api/queryKeys';
import { applyApiFormError } from '@/shared/utils/formErrors';
import { useResizableColumns } from '@/shared/hooks/useResizableColumns';
import { RoleGrantsDrawer } from '../components/RoleGrantsDrawer';

export const RolesPage: React.FC = () => {
  const { t } = useI18n();
  const { message } = AntdApp.useApp();
  const { hasPermission, hasButton } = useAuth();
  const canManage = hasPermission('roles.manage');
  const canCreateRole = canManage && hasButton(BUTTON_CODES.ROLES_CREATE);
  const canEditRole = canManage && hasButton(BUTTON_CODES.ROLES_EDIT);
  const canGrantRole = canManage && hasButton(BUTTON_CODES.ROLES_GRANT);
  const qc = useQueryClient();

  const [roleModalOpen, setRoleModalOpen] = useState(false);
  const [editingRole, setEditingRole] = useState<RoleDto | null>(null);
  const [roleForm] = Form.useForm<{ name: string; description?: string }>();
  const [grantRole, setGrantRole] = useState<RoleDto | null>(null);

  const rolesQuery = useQuery({
    queryKey: rolesKeys.all,
    queryFn: ({ signal }) => permissionsApi.listRoles(signal),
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
      setRoleModalOpen(false);
      setEditingRole(null);
      roleForm.resetFields();
      await qc.invalidateQueries({ queryKey: rolesKeys.all });
    },
    onError: (err) => {
      applyApiFormError(roleForm, err, {
        validFields: new Set(['name', 'description']),
        fallbackMessage: t('permissions.roleFailed'),
      });
    },
  });

  const openGrantDrawer = useCallback((role: RoleDto) => {
    setGrantRole(role);
  }, []);

  const closeGrantDrawer = useCallback(() => {
    setGrantRole(null);
  }, []);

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
          scroll={{ x: 920 }}
          columns={resizableColumns}
          components={tableComponents}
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
            saveRoleMutation.mutate({ values: vals, targetRole: editingRole });
          }}
        >
          <Form.Item label={t('permissions.roleName')} name="name" rules={[{ required: true, message: t('permissions.requireRole') }]}>
            <Input disabled={Boolean(editingRole)} placeholder={t('permissions.roleExample')} />
          </Form.Item>
          <Form.Item label={t('permissions.roleDescription')} name="description">
            <Input.TextArea rows={3} placeholder={t('permissions.roleHint')} />
          </Form.Item>
        </ModalForm>

        <RoleGrantsDrawer
          grantRole={grantRole}
          canGrantRole={canGrantRole}
          onClose={closeGrantDrawer}
        />
      </div>
    </PageContainer>
  );
};
