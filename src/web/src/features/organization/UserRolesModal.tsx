import { useI18n } from '@/shared/i18n';
import React, { useMemo, useState } from 'react';
import { ModalForm, ProFormSelect } from '@ant-design/pro-components/form';
import { Alert, App as AntdApp } from 'antd';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { organizationApi } from './api';
import type { UserSummaryDto } from './types';
import { usersKeys } from './queryKeys';
import { permissionsApi } from '@/features/permissions/api';
import { rolesKeys } from '@/features/permissions/queryKeys';

export interface UserRolesModalProps {
  user: UserSummaryDto | null;
  canManage: boolean;
  canAssignRoles: boolean;
  canReadRoles: boolean;
  onClose: () => void;
}

export const UserRolesModal: React.FC<UserRolesModalProps> = ({
  user,
  canManage,
  canAssignRoles,
  canReadRoles,
  onClose,
}) => {
  const { t } = useI18n();
  const { message } = AntdApp.useApp();
  const qc = useQueryClient();

  const userId = user?.id ?? null;
  const [draftState, setDraftState] = useState<{ userId: string | null; ids: string[] | null }>({
    userId,
    ids: null,
  });
  const draftRoleIds = draftState.userId === userId ? draftState.ids : null;

  // Load roles on demand when role-assignment modal is open
  const rolesQuery = useQuery({
    queryKey: rolesKeys.all,
    queryFn: ({ signal }) => permissionsApi.listRoles(signal),
    enabled: Boolean(user) && canManage && canReadRoles,
  });

  const rolesReady = canAssignRoles && canReadRoles && rolesQuery.isSuccess && Boolean(user);
  const effectiveRoleIds = useMemo(() => {
    if (draftRoleIds !== null) return draftRoleIds;
    if (!user || !rolesQuery.data) return [];
    return rolesQuery.data
      .filter((r) => user.roles.includes(r.name))
      .map((r) => r.id);
  }, [draftRoleIds, user, rolesQuery.data]);

  const assignRolesMutation = useMutation({
    mutationFn: ({ targetUserId, roleIds }: { targetUserId: string; roleIds: string[] }) =>
      organizationApi.updateUserRoles(targetUserId, { roleIds }),
    onSuccess: async () => {
      message.success(t('organization.userRolesUpdated'));
      setDraftState({ userId: null, ids: null });
      onClose();
      await qc.invalidateQueries({ queryKey: usersKeys.all });
    },
  });

  return (
    <ModalForm
      title={t('organization.userAssignRoles', { name: user?.displayName ?? '' })}
      open={Boolean(user)}
      width={520}
      onFinish={async () => {
        if (user && rolesReady) {
          assignRolesMutation.mutate({ targetUserId: user.id, roleIds: effectiveRoleIds });
        }
      }}
      modalProps={{
        okText: t('organization.userRolesSave'),
        destroyOnHidden: true,
        onCancel: () => {
          setDraftState({ userId: null, ids: null });
          onClose();
        },
      }}
      submitter={{
        submitButtonProps: { disabled: !rolesReady, loading: assignRolesMutation.isPending },
      }}
    >
      <Alert
        type="info"
        showIcon
        style={{ marginBottom: 16 }}
        title={t('organization.userRolesNotice')}
      />
      {rolesQuery.isError && (
        <Alert
          type="error"
          showIcon
          style={{ marginBottom: 12 }}
          title={t('organization.userRolesFailed')}
        />
      )}
      <ProFormSelect<string[]>
        label={t('organization.userRolesLabel')}
        mode="multiple"
        placeholder={t('organization.userRolesSearch')}
        disabled={!rolesReady}
        fieldProps={{
          value: effectiveRoleIds,
          onChange: (ids) => setDraftState({ userId, ids }),
          loading: rolesQuery.isLoading,
          showSearch: { optionFilterProp: 'label' },
        }}
        options={(rolesQuery.data ?? []).map((r) => ({
          label: `${r.name}${r.description ? ` (${r.description})` : ''}`,
          value: r.id,
        }))}
      />
    </ModalForm>
  );
};
