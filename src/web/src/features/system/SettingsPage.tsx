import { PageContainer } from '@ant-design/pro-components/layout';
import { ProForm } from '@ant-design/pro-components/form';
import React, { useEffect, useState } from 'react';
import {
  Alert,
  App as AntdApp,
  Button,
  Card,
  Form,
  Input,
  InputNumber,
  Select,
  Skeleton,
} from 'antd';
import { ReloadOutlined, SaveOutlined } from '@ant-design/icons';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { systemApi } from './api';
import type { UpdateSystemSettingsInput } from './types';
import { useAuth } from '@/app/AuthContext';
import { useDisplayFormat } from '@/app/UserPreferencesContext';
import { BUTTON_CODES } from './buttonCodes';
import {
  DATE_FORMAT_OPTIONS,
  LOCALE_OPTIONS,
  TIMEZONE_OPTIONS,
} from '@/shared/format';
import { settingsKeys } from './queryKeys';
import { profileKeys } from '@/features/profile/queryKeys';
import { applyApiFormError, formatApiErrorDescription } from '@/shared/formErrors';

const SETTING_SELECT_OPTIONS: Record<string, { value: string; label: string }[]> = {
  DefaultLocale: LOCALE_OPTIONS,
  DefaultTimezone: TIMEZONE_OPTIONS,
  DefaultDateFormat: DATE_FORMAT_OPTIONS,
};

export const SettingsPage: React.FC = () => {
  const { message } = AntdApp.useApp();
  const { hasPermission, hasButton } = useAuth();
  const { formatDateTime } = useDisplayFormat();
  const canSave = hasPermission('settings.manage') && hasButton(BUTTON_CODES.SETTINGS_SAVE);
  const qc = useQueryClient();
  const [form] = Form.useForm<Record<string, string | number>>();
  const [formError, setFormError] = useState<string | null>(null);

  const query = useQuery({
    queryKey: settingsKeys.all,
    queryFn: ({ signal }) => systemApi.getSettings(signal),
  });

  useEffect(() => {
    if (query.data) {
      const initial: Record<string, string | number> = {};
      for (const s of query.data) {
        initial[s.key] = s.valueType === 'integer' ? Number(s.value) : s.value;
      }
      form.setFieldsValue(initial);
    }
  }, [query.data, form]);

  const saveMutation = useMutation({
    mutationFn: systemApi.updateSettings,
    onSuccess: async () => {
      message.success('系统参数已保存并写入审计日志');
      setFormError(null);
      await Promise.all([
        qc.invalidateQueries({ queryKey: settingsKeys.all }),
        qc.invalidateQueries({ queryKey: profileKeys.preferences }),
      ]);
    },
    onError: (err) => {
      const applied = applyApiFormError(form, err, { fallbackMessage: '保存系统参数失败' });
      setFormError(applied.bannerMessage);
    },
  });

  return (
    <PageContainer
      title={<h1>系统参数配置</h1>}
      content="仅开放非敏感运行参数（禁止在此存储凭据或密钥），所有变更均记录审计日志"
      extra={
        <Button icon={<ReloadOutlined />} onClick={() => void query.refetch()} loading={query.isFetching}>
          刷新
        </Button>
      }
    >
      <div className="page-stack">
        {query.isError && (
          <Alert
            type="error"
            showIcon
            title="系统参数加载失败"
            description={formatApiErrorDescription(query.error)}
            action={
              <Button size="small" onClick={() => void query.refetch()}>
                重试
              </Button>
            }
          />
        )}

        <Card>
          {query.isLoading ? (
            <Skeleton active paragraph={{ rows: 4 }} />
          ) : (
            <ProForm<Record<string, string | number>>
              submitter={false}
              form={form}
              layout="vertical"
              style={{ maxWidth: 640 }}
              onFinish={async (values) => {
                setFormError(null);
                // Saving an unrelated field must not persist a deployment default as an override.
                const changes: UpdateSystemSettingsInput = { settings: {}, rowVersions: {} };
                for (const setting of query.data ?? []) {
                  const value = String(values[setting.key] ?? '').trim();
                  if (value !== setting.value) {
                    changes.settings[setting.key] = value;
                    changes.rowVersions[setting.key] = setting.rowVersion;
                  }
                }
                if (Object.keys(changes.settings).length > 0) saveMutation.mutate(changes);
                else message.info('没有需要保存的更改');
              }}
            >
              {formError && (
                <Alert type="error" showIcon title={formError} style={{ marginBottom: 16 }} />
              )}
              {(query.data ?? []).map((setting) => {
                const presetOptions = SETTING_SELECT_OPTIONS[setting.key];
                const selectOptions = presetOptions
                  ? setting.value && !presetOptions.some((opt) => opt.value === setting.value)
                    ? [{ value: setting.value, label: setting.value }, ...presetOptions]
                    : presetOptions
                  : undefined;

                return (
                  <Form.Item
                    key={setting.key}
                    label={`${setting.key}${setting.description ? ` — ${setting.description}` : ''}`}
                    name={setting.key}
                    extra={`类型：${setting.valueType} · 最后更新：${formatDateTime(setting.updatedAtUtc)}`}
                    rules={[
                      {
                        required: true,
                        message: `${selectOptions ? '请选择' : '请输入'} ${setting.key}`,
                      },
                    ]}
                  >
                    {selectOptions ? (
                      <Select
                        disabled={!canSave}
                        showSearch={setting.key === 'DefaultTimezone'}
                        options={selectOptions}
                      />
                    ) : setting.valueType === 'integer' ? (
                      <InputNumber disabled={!canSave} style={{ width: '100%' }} precision={0} />
                    ) : (
                      <Input disabled={!canSave} />
                    )}
                  </Form.Item>
                );
              })}

              {canSave && (
                <Form.Item>
                  <Button
                    type="primary"
                    htmlType="submit"
                    icon={<SaveOutlined />}
                    loading={saveMutation.isPending}
                  >
                    保存参数
                  </Button>
                </Form.Item>
              )}
            </ProForm>
          )}
        </Card>
      </div>
    </PageContainer>
  );
};
