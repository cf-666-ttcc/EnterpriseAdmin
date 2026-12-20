import React, { useMemo, useState } from 'react';
import { App as AntdApp, Button, Form, Input, Modal, Select, Space, Typography } from 'antd';
import { useMutation, useQuery } from '@tanstack/react-query';
import { useAuthAccess } from '@/app/providers/AuthContext';
import { organizationApi } from '@/features/organization/api';
import { usersKeys } from '@/features/organization/api/queryKeys';
import { permissionsApi } from '@/features/permissions/api';
import { rolesKeys } from '@/features/permissions/api/queryKeys';
import { systemApi } from '@/features/system/api';
import { dictionariesKeys } from '@/features/system/api/queryKeys';
import { useI18n } from '@/shared/i18n';
import { cacheApi } from '../api';
import type { CacheOperationResultDto, CacheRegionDto } from '../types';

const GUID_REGEX = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;

export interface CacheTargetEvictModalProps {
  region: CacheRegionDto | null;
  resolveRegionName: (region: CacheRegionDto) => string;
  onClose: () => void;
  onEvicted: (result: CacheOperationResultDto) => Promise<void>;
}

export const CacheTargetEvictModal: React.FC<CacheTargetEvictModalProps> = ({
  region,
  resolveRegionName,
  onClose,
  onEvicted,
}) => {
  const { message } = AntdApp.useApp();
  const { t } = useI18n();
  const { hasPermission } = useAuthAccess();
  const [form] = Form.useForm<{ targetId: string }>();
  const [userKeyword, setUserKeyword] = useState('');
  const [manualInput, setManualInput] = useState(false);

  const kind = region?.targetKind;
  const canReadUsers = hasPermission('users.read');
  const canReadRoles = hasPermission('roles.read');
  const canManageDictionaries = hasPermission('dictionaries.manage');

  const usersQuery = useQuery({
    queryKey: usersKeys.list({ page: 1, pageSize: 20, keyword: userKeyword }),
    queryFn: ({ signal }) =>
      organizationApi.listUsers({ page: 1, pageSize: 20, keyword: userKeyword || undefined }, signal),
    enabled: Boolean(region && kind === 'user' && canReadUsers && !manualInput),
  });

  const rolesQuery = useQuery({
    queryKey: rolesKeys.all,
    queryFn: ({ signal }) => permissionsApi.listRoles(signal),
    enabled: Boolean(region && kind === 'role' && canReadRoles && !manualInput),
  });

  const dictsQuery = useQuery({
    queryKey: dictionariesKeys.all,
    queryFn: ({ signal }) => systemApi.listDictionaries(signal),
    enabled: Boolean(region && kind === 'dictionaryCode' && canManageDictionaries && !manualInput),
  });

  const usePicker =
    !manualInput &&
    ((kind === 'user' && canReadUsers) ||
      (kind === 'role' && canReadRoles) ||
      (kind === 'dictionaryCode' && canManageDictionaries));

  const options = useMemo(() => {
    if (kind === 'user') {
      return (usersQuery.data?.items ?? []).map((u) => ({
        value: u.id,
        label: `${u.displayName} (${u.userName})`,
      }));
    }
    if (kind === 'role') {
      return (rolesQuery.data ?? []).map((r) => ({
        value: r.id,
        label: r.name,
      }));
    }
    if (kind === 'dictionaryCode') {
      return (dictsQuery.data ?? []).map((d) => ({
        value: d.code,
        label: `${d.name} (${d.code})`,
      }));
    }
    return [];
  }, [dictsQuery.data, kind, rolesQuery.data, usersQuery.data]);

  const mutation = useMutation({
    mutationFn: (targetId: string) => cacheApi.evictTarget(region!.key, { targetId }),
    onSuccess: async (result) => {
      const regionName = region ? resolveRegionName(region) : '';
      message.success(
        t('cache.msgEvictTargetSuccess', {
          name: regionName,
          targetId: result.targetId ?? '',
        }),
      );
      form.resetFields();
      onClose();
      await onEvicted(result);
    },
  });

  const handleClose = () => {
    if (mutation.isPending) return;
    form.resetFields();
    setManualInput(false);
    setUserKeyword('');
    onClose();
  };

  const placeholder =
    kind === 'user'
      ? usePicker
        ? t('cache.targetUserPlaceholder')
        : t('cache.targetGuidPlaceholder')
      : kind === 'role'
        ? usePicker
          ? t('cache.targetRolePlaceholder')
          : t('cache.targetGuidPlaceholder')
        : t('cache.targetDictPlaceholder');

  return (
    <Modal
      open={Boolean(region)}
      title={region ? t('cache.targetModalTitle', { name: resolveRegionName(region) }) : ''}
      okText={t('cache.targetConfirm')}
      cancelText={t('common.cancel')}
      onCancel={handleClose}
      onOk={() => form.submit()}
      okButtonProps={{
        loading: mutation.isPending,
        'data-testid': 'cache-target-confirm-btn',
      } as React.ComponentProps<typeof Button>}
    >
      <Space orientation="vertical" size={12} style={{ width: '100%' }} data-testid="cache-target-modal">
        {region?.targetHint && (
          <Typography.Text type="secondary">{region.targetHint}</Typography.Text>
        )}
        <Form<{ targetId: string }>
          form={form}
          layout="vertical"
          onFinish={({ targetId }) => mutation.mutate(targetId.trim())}
        >
          <Form.Item
            name="targetId"
            label={t('cache.targetFieldLabel')}
            rules={[
              { required: true, whitespace: true, message: t('cache.targetRequired') },
              ...(kind === 'user' || kind === 'role'
                ? [
                    {
                      validator: (_: unknown, value: string) => {
                        if (!value || GUID_REGEX.test(value.trim())) {
                          return Promise.resolve();
                        }
                        return Promise.reject(new Error(t('cache.targetInvalidGuid')));
                      },
                    },
                  ]
                : []),
            ]}
          >
            {usePicker ? (
              <Select
                showSearch
                allowClear
                placeholder={placeholder}
                options={options}
                loading={usersQuery.isFetching || rolesQuery.isFetching || dictsQuery.isFetching}
                filterOption={kind === 'user' ? false : (input, opt) =>
                  String(opt?.label ?? '').toLowerCase().includes(input.toLowerCase()) ||
                  String(opt?.value ?? '').toLowerCase().includes(input.toLowerCase())
                }
                onSearch={kind === 'user' ? (val) => setUserKeyword(val) : undefined}
                data-testid="cache-target-select"
              />
            ) : (
              <Input
                placeholder={placeholder}
                maxLength={128}
                data-testid="cache-target-input"
              />
            )}
          </Form.Item>
        </Form>
        {((kind === 'user' && canReadUsers) ||
          (kind === 'role' && canReadRoles) ||
          (kind === 'dictionaryCode' && canManageDictionaries)) && (
          <Button
            type="link"
            size="small"
            style={{ padding: 0 }}
            onClick={() => {
              form.resetFields();
              setManualInput((prev) => !prev);
            }}
          >
            {manualInput ? t('cache.targetPickerToggle') : t('cache.targetManualToggle')}
          </Button>
        )}
      </Space>
    </Modal>
  );
};
