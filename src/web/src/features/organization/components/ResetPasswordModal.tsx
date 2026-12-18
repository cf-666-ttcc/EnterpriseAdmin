import React, { useCallback, useEffect, useState } from 'react';
import { Alert, App as AntdApp, Button, Checkbox, Form, Input, Modal, Space } from 'antd';
import { CopyOutlined, KeyOutlined } from '@ant-design/icons';
import { useMutation, useQueryClient } from '@tanstack/react-query';
import { organizationApi } from '../api';
import { usersKeys } from '../api/queryKeys';
import type { UserSummaryDto } from '../types';
import { applyApiFormError } from '@/shared/utils/formErrors';
import { validatePasswordComplexity } from '@/shared/utils/format';
import { useI18n } from '@/shared/i18n';

interface ResetPasswordFormValues {
  newPassword: string;
  requirePasswordChange: boolean;
  unlockAccount: boolean;
}

export interface ResetPasswordModalProps {
  user: UserSummaryDto | null;
  onClose: () => void;
}

const UPPER = 'ABCDEFGHJKLMNPQRSTUVWXYZ';
const LOWER = 'abcdefghijkmnopqrstuvwxyz';
const DIGITS = '23456789';
const SYMBOLS = '!@#$%&*?';
const ALL_CHARS = `${UPPER}${LOWER}${DIGITS}${SYMBOLS}`;

function generateStrongPassword(length = 14): string {
  const bytes = new Uint32Array(length);
  crypto.getRandomValues(bytes);
  const chars: string[] = [
    UPPER[bytes[0]! % UPPER.length]!,
    LOWER[bytes[1]! % LOWER.length]!,
    DIGITS[bytes[2]! % DIGITS.length]!,
    SYMBOLS[bytes[3]! % SYMBOLS.length]!,
  ];
  for (let i = 4; i < length; i += 1) {
    chars.push(ALL_CHARS[bytes[i]! % ALL_CHARS.length]!);
  }
  // Fisher-Yates shuffle
  const shuffleBytes = new Uint32Array(chars.length);
  crypto.getRandomValues(shuffleBytes);
  for (let i = chars.length - 1; i > 0; i -= 1) {
    const j = shuffleBytes[i]! % (i + 1);
    const tmp = chars[i]!;
    chars[i] = chars[j]!;
    chars[j] = tmp;
  }
  return chars.join('');
}

const VALID_FIELDS = new Set<keyof ResetPasswordFormValues>([
  'newPassword',
  'requirePasswordChange',
  'unlockAccount',
]);

export const ResetPasswordModal: React.FC<ResetPasswordModalProps> = React.memo(({ user, onClose }) => {
  const { t } = useI18n();
  const { message } = AntdApp.useApp();
  const qc = useQueryClient();
  const [form] = Form.useForm<ResetPasswordFormValues>();
  const [errorBanner, setErrorBanner] = useState<string | null>(null);

  useEffect(() => {
    if (user) {
      setErrorBanner(null);
      form.setFieldsValue({
        newPassword: '',
        requirePasswordChange: true,
        unlockAccount: true,
      });
    } else {
      form.resetFields();
      setErrorBanner(null);
    }
  }, [form, user]);

  const mutation = useMutation({
    mutationFn: (values: ResetPasswordFormValues) =>
      organizationApi.resetUserPassword(user!.id, {
        newPassword: values.newPassword,
        requirePasswordChange: values.requirePasswordChange,
        unlockAccount: values.unlockAccount,
      }),
    onSuccess: async () => {
      message.success(t('organization.userResetPasswordSuccess'));
      form.resetFields();
      onClose();
      await qc.invalidateQueries({ queryKey: usersKeys.all });
    },
    onError: (err) => {
      const applied = applyApiFormError(form, err, {
        validFields: VALID_FIELDS,
        fieldAlias: { password: 'newPassword' },
        fallbackMessage: t('organization.userResetPasswordFailed'),
      });
      setErrorBanner(applied.bannerMessage);
    },
  });

  const handleGenerate = useCallback(() => {
    const pwd = generateStrongPassword();
    form.setFieldValue('newPassword', pwd);
    void form.validateFields(['newPassword']).catch(() => {});
  }, [form]);

  const handleCopy = useCallback(async () => {
    const current = form.getFieldValue('newPassword') as string | undefined;
    if (!current) return;
    try {
      await navigator.clipboard.writeText(current);
      message.success(t('organization.userResetPasswordCopied'));
    } catch {
      message.warning(t('organization.userResetPasswordCopyFailed'));
    }
  }, [form, message, t]);

  const handleOk = useCallback(() => {
    setErrorBanner(null);
    void form
      .validateFields()
      .then((values) => mutation.mutate(values))
      .catch(() => {});
  }, [form, mutation]);

  return (
    <Modal
      open={Boolean(user)}
      title={user ? t('organization.userResetPasswordTitle', { name: user.userName }) : ''}
      okText={t('common.confirm')}
      cancelText={t('common.cancel')}
      confirmLoading={mutation.isPending}
      destroyOnHidden
      onOk={handleOk}
      onCancel={onClose}
      width={500}
    >
      <Space orientation="vertical" size={12} style={{ width: '100%' }}>
        <Alert type="warning" showIcon title={t('organization.userResetPasswordNotice')} />
        {errorBanner && <Alert type="error" showIcon title={errorBanner} />}
        <Form<ResetPasswordFormValues> form={form} layout="vertical" autoComplete="off">
          <Form.Item
            label={t('organization.userResetPasswordNew')}
            name="newPassword"
            extra={t('organization.userPasswordHint')}
            rules={[
              { required: true, message: t('auth.newPasswordRequired') },
              { validator: (_, value: string | undefined) => validatePasswordComplexity(value) },
            ]}
          >
            <Input.Password
              autoComplete="new-password"
              placeholder={t('organization.userResetPasswordPlaceholder')}
            />
          </Form.Item>
          <Space style={{ marginBottom: 16 }}>
            <Button icon={<KeyOutlined />} onClick={handleGenerate}>
              {t('organization.userResetPasswordGenerate')}
            </Button>
            <Button icon={<CopyOutlined />} onClick={() => void handleCopy()}>
              {t('organization.userResetPasswordCopy')}
            </Button>
          </Space>
          <Form.Item name="requirePasswordChange" valuePropName="checked" style={{ marginBottom: 8 }}>
            <Checkbox>{t('organization.userResetPasswordRequireChange')}</Checkbox>
          </Form.Item>
          <Form.Item name="unlockAccount" valuePropName="checked" style={{ marginBottom: 0 }}>
            <Checkbox>{t('organization.userResetPasswordUnlock')}</Checkbox>
          </Form.Item>
        </Form>
      </Space>
    </Modal>
  );
});
