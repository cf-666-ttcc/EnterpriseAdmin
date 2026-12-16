import React, { useCallback, useEffect, useRef, useState } from 'react';
import { Alert, App as AntdApp, Form, Input } from 'antd';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { organizationApi } from './api';
import type { UserSummaryDto } from './types';
import { positionsKeys, usersKeys } from './queryKeys';
import { validatePasswordComplexity } from '@/shared/format';
import { applyApiFormError } from '@/shared/formErrors';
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
}

export interface UserEditDrawerProps {
  open: boolean;
  editingUserId: string | null;
  editingFallback: UserSummaryDto | null;
  currentUserId: string | undefined;
  onClose: () => void;
  onRefreshCurrentUser: () => Promise<unknown>;
}

export const UserEditDrawer: React.FC<UserEditDrawerProps> = ({
  open,
  editingUserId,
  editingFallback,
  currentUserId,
  onClose,
  onRefreshCurrentUser,
}) => {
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
          throw new Error('用户详情尚未加载完成，请重试后再保存');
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
      });
    },
    onSuccess: async (_, variables) => {
      message.success(variables.targetId ? '用户信息与归属已更新' : '用户已创建');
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
        fallbackMessage: '保存用户失败',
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
      title={editingUserId ? '编辑用户 / 调岗' : '新建用户'}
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
          label="用户名"
          name="userName"
          rules={[{ required: true, message: '请输入用户名' }]}
        >
          <Input disabled={Boolean(editingUserId)} placeholder="例如：zhangsan" />
        </Form.Item>
        <Form.Item
          label="显示姓名"
          name="displayName"
          rules={[{ required: true, message: '请输入姓名' }]}
        >
          <Input placeholder="例如：张三" />
        </Form.Item>
        <Form.Item
          label="邮箱"
          name="email"
          rules={[
            { required: true, message: '请输入邮箱地址' },
            { type: 'email', message: '请输入有效的邮箱格式' },
          ]}
        >
          <Input placeholder="例如：zhangsan@company.local" />
        </Form.Item>
        <Form.Item label="主部门" name="departmentId">
          <DepartmentTreeSelect disableInactive allowClear placeholder="选择主部门" />
        </Form.Item>
        <Form.Item label="主岗位" name="positionId" extra="可选，须属于所选主部门的有效岗位">
          <PositionSelect
            departmentId={watchedDepartmentId}
            fallbackLabel={editingUser?.positionName}
            placeholder="选择同部门有效岗位"
          />
        </Form.Item>
        {assignmentChanged && editingUser && (
          <>
            <Alert
              type="info"
              showIcon
              style={{ marginBottom: 16 }}
              title="即将记录组织与岗位变更历史"
              description={`当前角色（${editingUser.roles.join('、') || '无'}）不会被自动修改；跨部门调岗后将按新部门重新计算数据范围，请按需在角色分配中复核授权。`}
            />
            <Form.Item label="调岗原因" name="transferReason">
              <Input.TextArea rows={2} maxLength={500} placeholder="可选：记录本次调岗或归属调整说明" />
            </Form.Item>
          </>
        )}
        {!editingUserId && (
          <Form.Item
            label="初始密码"
            name="initialPassword"
            extra="至少 8 位，需同时包含大写字母、小写字母与数字"
            rules={[
              { required: true, message: '请设置初始密码' },
              { validator: (_, value: string | undefined) => validatePasswordComplexity(value) },
            ]}
          >
            <Input.Password placeholder="至少 8 位，包含大小写字母与数字" />
          </Form.Item>
        )}
      </Form>
    </EditDrawer>
  );
};
