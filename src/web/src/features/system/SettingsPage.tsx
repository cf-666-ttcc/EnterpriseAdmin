import { PageContainer } from '@ant-design/pro-components/layout';
import { ProForm } from '@ant-design/pro-components/form';
import React, { useEffect } from 'react';
import {
  Alert,
  App as AntdApp,
  Button,
  Card,
  Form,
  Input,
  InputNumber,
  Skeleton,
} from 'antd';
import { ReloadOutlined, SaveOutlined } from '@ant-design/icons';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { systemApi } from './api';
import type { UpdateSystemSettingsInput } from './types';
import { useAuth } from '@/app/AuthContext';
import { BUTTON_CODES } from './buttonCodes';
import { formatDateTime } from '@/shared/format';
import { settingsKeys } from './queryKeys';

export const SettingsPage: React.FC = () => {
  const { message } = AntdApp.useApp();
  const { hasPermission, hasButton } = useAuth();
  const canSave = hasPermission('settings.manage') && hasButton(BUTTON_CODES.SETTINGS_SAVE);
  const qc = useQueryClient();
  const [form] = Form.useForm<Record<string, string | number>>();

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
      await qc.invalidateQueries({ queryKey: settingsKeys.all });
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
            description={query.error instanceof Error ? query.error.message : '请稍后重试'}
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
              {(query.data ?? []).map((setting) => (
                <Form.Item
                  key={setting.key}
                  label={`${setting.key}${setting.description ? ` — ${setting.description}` : ''}`}
                  name={setting.key}
                  extra={`类型：${setting.valueType} · 最后更新：${formatDateTime(setting.updatedAtUtc)}`}
                  rules={[{ required: true, message: `请输入 ${setting.key}` }]}
                >
                  {setting.valueType === 'integer' ? (
                    <InputNumber disabled={!canSave} style={{ width: '100%' }} precision={0} />
                  ) : (
                    <Input disabled={!canSave} />
                  )}
                </Form.Item>
              ))}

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
