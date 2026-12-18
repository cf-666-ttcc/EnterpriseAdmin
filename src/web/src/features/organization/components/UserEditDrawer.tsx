import { useI18n } from '@/shared/i18n';
import React, { useCallback, useEffect, useRef, useState } from 'react';
import { Alert, App as AntdApp, Checkbox, Form, Input } from 'antd';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { organizationApi } from '../api';
import type { UserSummaryDto } from '../types';
import { positionsKeys, usersKeys } from '../api/queryKeys';
import { validatePasswordComplexity } from '@/shared/utils/format';
import { applyApiFormError } from '@/shared/utils/formErrors';
import { EditDrawer } from '@/shared/components/EditDrawer';
import { DepartmentTreeSelect, PositionSelect } from '@/shared/components/OrgSelectors';

interface UserFormValues {
  userName: string;
  displayName: string;
  email: string;
  departmentId?: string | null;
  positionId?: string | null;
  transferReason?: string;
  initialPassword?: string;
  mustChangePassword?: boolean;
}

export interface UserEditDrawerProps {
  open: boolean;
  editingUserId: string | null;
  editingFallback: UserSummaryDto | null;
  currentUserId: string | undefined;
  onClose: () => void;
  onRefreshCurrentUser: () => Promise<unknown>;
}

export const UserEditDrawer: React.FC<UserEditDrawerProps> = React.memo(({
  open,
  editingUserId,
  editingFallback,
  currentUserId,
  onClose,
  onRefreshCurrentUser,
}) => {
  const { t } = useI18n();
  const { message } = AntdApp.useApp();
  const qc = useQueryClient();

  const [userFormError, setUserFormError] = useState<string | null>(null);
  const [userFormDirty, setUserFormDirty] = useState(false);
  const [userForm] = Form.useForm<UserFormValues>();
  const hydratedUserKeyRef = useRef<string | null>(null);
  const watchedDepartmentId = Form.useWatch('departmentId', userForm);
  const watchedPositionId = Form.useWatch('positionId', userForm);

  const editUserDetailQuery = useQuery({
    queryKey: usersKeys.detail(editingUserId ?? ''),
    queryFn: ({ signal }) => organizationApi.getUser(editingUserId!, signal),
    enabled: open && Boolean(editingUserId),
    staleTime: 0,
  });

  const editingUser = editUserDetailQuery.data ?? editingFallback;

  useEffect(() => {
    if (!open) {
      hydratedUserKeyRef.current = null;
      return;
    }
    if (!editingUserId) {
      if (hydratedUserKeyRef.current !== '__create__') {
        userForm.resetFields();
        userForm.setFieldsValue({ mustChangePassword: true });
        hydratedUserKeyRef.current = '__create__';
      }
      return;
    }
    if (
      editUserDetailQuery.data
      && !editUserDetailQuery.isFetching
      && !editUserDetailQuery.isError
      && hydratedUserKeyRef.current !== editingUserId
    ) {
      userForm.resetFields();
      userForm.setFieldsValue({
        userName: editUserDetailQuery.data.userName,
        displayName: editUserDetailQuery.data.displayName,
        email: editUserDetailQuery.data.email ?? '',
        departmentId: editUserDetailQuery.data.departmentId ?? null,
        positionId: editUserDetailQuery.data.positionId ?? null,
        transferReason: '',
      });
      hydratedUserKeyRef.current = editingUserId;
    }
  }, [editUserDetailQuery.data, editUserDetailQuery.isError, editUserDetailQuery.isFetching, editingUserId, open, userForm]);

  const handleClose = useCallback(() => {
    setUserFormDirty(false);
    setUserFormError(null);
    userForm.resetFields();
    onClose();
  }, [onClose, userForm]);

  const saveUserMutation = useMutation({
    mutationFn: async ({ values, targetId }: { values: UserFormValues; targetId?: string }) => {
      if (targetId) {
        if (!editUserDetailQuery.data || editUserDetailQuery.isError) {
          throw new Error(t('organization.userNotReady'));
        }
        return organizationApi.updateUser(targetId, {
          displayName: values.displayName.trim(),
          email: values.email.trim(),
          departmentId: values.departmentId ?? null,
          positionId: values.positionId ?? null,
          transferReason: values.transferReason?.trim() || null,
        });
      }
      return organizationApi.createUser({
        userName: values.userName.trim(),
        displayName: values.displayName.trim(),
        email: values.email.trim(),
        departmentId: values.departmentId ?? null,
        positionId: values.positionId ?? null,
        initialPassword: values.initialPassword ?? '',
        mustChangePassword: values.mustChangePassword ?? true,
      });
    },
    onSuccess: async (_, variables) => {
      message.success(variables.targetId ? t('organization.userUpdated') : t('organization.userCreated'));
      handleClose();
      await Promise.all([
        qc.invalidateQueries({ queryKey: usersKeys.all }),
        qc.invalidateQueries({ queryKey: positionsKeys.all }),
      ]);
      if (variables.targetId && variables.targetId === currentUserId) {
        await onRefreshCurrentUser();
      }
    },
    onError: (err) => {
      const applied = applyApiFormError(userForm, err, {
        validFields: new Set(['userName', 'displayName', 'email', 'departmentId', 'positionId', 'transferReason', 'initialPassword']),
        fieldAlias: { password: 'initialPassword' },
        fallbackMessage: t('organization.userSaveFailed'),
      });
      setUserFormError(applied.bannerMessage);
    },
  });

  const assignmentChanged = Boolean(
    editingUser &&
      ((watchedDepartmentId ?? null) !== (editingUser.departmentId ?? null) ||
        (watchedPositionId ?? null) !== (editingUser.positionId ?? null)),
  );

  return (
    <EditDrawer
      open={open}
      title={editingUserId ? t('organization.userEditTitle') : t('organization.userCreate')}
      loading={Boolean(editingUserId) && (editUserDetailQuery.isLoading || editUserDetailQuery.isFetching)}
      loadError={editingUserId && editUserDetailQuery.isError ? editUserDetailQuery.error : undefined}
      onRetryLoad={() => {
        hydratedUserKeyRef.current = null;
        void editUserDetailQuery.refetch();
      }}
      submitting={saveUserMutation.isPending}
      isDirty={userFormDirty}
      errorMessage={userFormError}
      onClose={handleClose}
      onSubmit={() => {
        setUserFormError(null);
        void userForm
          .validateFields()
          .then((vals) =>
            saveUserMutation.mutate({ values: vals, targetId: editingUserId ?? undefined }),
          )
          .catch(() => {});
      }}
    >
      <Form<UserFormValues>
        form={userForm}
        layout="vertical"
        onValuesChange={(changed) => {
          setUserFormDirty(true);
          if ('departmentId' in changed) {
            // Department change requires selecting a matching position in the target department or clearing it
            userForm.setFieldValue('positionId', null);
          }
        }}
      >
        <Form.Item
          label={t('organization.userName')}
          name="userName"
          rules={[{ required: true, message: t('organization.userNameRequired') }]}
        >
          <Input disabled={Boolean(editingUserId)} placeholder={t('organization.userNamePlaceholder')} />
        </Form.Item>
        <Form.Item
          label={t('organization.userDisplayLabel')}
          name="displayName"
          rules={[{ required: true, message: t('organization.userDisplayRequired') }]}
        >
          <Input placeholder={t('organization.userDisplayPlaceholder')} />
        </Form.Item>
        <Form.Item
          label={t('organization.userEmail')}
          name="email"
          rules={[
            { required: true, message: t('organization.userEmailRequired') },
            { type: 'email', message: t('organization.userEmailInvalid') },
          ]}
        >
          <Input placeholder={t('organization.userEmailPlaceholder')} />
        </Form.Item>
        <Form.Item label={t('organization.userPrimaryDepartment')} name="departmentId">
          <DepartmentTreeSelect disableInactive allowClear placeholder={t('organization.userSelectDepartment')} />
        </Form.Item>
        <Form.Item label={t('organization.userPrimaryPosition')} name="positionId" extra={t('organization.userPositionHint')}>
          <PositionSelect
            departmentId={watchedDepartmentId}
            fallbackLabel={editingUser?.positionName}
            placeholder={t('organization.userSelectPosition')}
          />
        </Form.Item>
        {assignmentChanged && editingUser && (
          <>
            <Alert
              type="info"
              showIcon
              style={{ marginBottom: 16 }}
              title={t('organization.userTransferNotice')}
              description={t('organization.userTransferRoles', { roles: editingUser.roles.join(t('common.listSeparator')) || t('common.none') })}
            />
            <Form.Item label={t('organization.userBatchReason')} name="transferReason">
              <Input.TextArea rows={2} maxLength={500} placeholder={t('organization.userTransferHint')} />
            </Form.Item>
          </>
        )}
        {!editingUserId && (
          <>
            <Form.Item
              label={t('organization.userPassword')}
              name="initialPassword"
              extra={t('organization.userPasswordHint')}
              rules={[
                { required: true, message: t('organization.userPasswordRequired') },
                { validator: (_, value: string | undefined) => validatePasswordComplexity(value) },
              ]}
            >
              <Input.Password placeholder={t('organization.userPasswordPlaceholder')} />
            </Form.Item>
            <Form.Item
              name="mustChangePassword"
              valuePropName="checked"
              extra={t('organization.userMustChangePasswordHint')}
            >
              <Checkbox>{t('organization.userMustChangePasswordLabel')}</Checkbox>
            </Form.Item>
          </>
        )}
      </Form>
    </EditDrawer>
  );
});
