import React, { useEffect } from 'react';
import {
  Alert,
  App as AntdApp,
  Button,
  Card,
  Form,
  Input,
  Skeleton,
  Space,
  Typography,
} from 'antd';
import { ReloadOutlined, SaveOutlined } from '@ant-design/icons';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { systemApi } from '@/api/endpoints';
import { formatDateTime } from '@/shared/format';

export const SettingsPage: React.FC = () => {
  const { message } = AntdApp.useApp();
  const qc = useQueryClient();
  const [form] = Form.useForm<Record<string, string>>();

  const query = useQuery({
    queryKey: ['system-settings'],
    queryFn: ({ signal }) => systemApi.getSettings(signal),
  });

  useEffect(() => {
    if (query.data) {
      const initial: Record<string, string> = {};
      for (const s of query.data) {
        initial[s.key] = s.value;
      }
      form.setFieldsValue(initial);
    }
  }, [query.data, form]);

  const saveMutation = useMutation({
    mutationFn: (values: Record<string, string>) =>
      systemApi.updateSettings({
        settings: Object.entries(values).map(([key, value]) => ({
          key,
          value: String(value ?? '').trim(),
        })),
      }),
    onSuccess: async () => {
      message.success('系统参数已保存并写入审计日志');
      await qc.invalidateQueries({ queryKey: ['system-settings'] });
    },
  });

  return (
    <Space direction="vertical" size="middle" style={{ width: '100%' }}>
      <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', flexWrap: 'wrap', gap: 12 }}>
        <div>
          <Typography.Title level={4} style={{ margin: 0 }}>
            系统参数配置
          </Typography.Title>
          <Typography.Text type="secondary">
            仅开放非敏感运行参数（禁止在此存储凭据或密钥），所有变更均记录审计日志
          </Typography.Text>
        </div>
        <Button icon={<ReloadOutlined />} onClick={() => void query.refetch()} loading={query.isFetching}>
          刷新
        </Button>
      </div>

      {query.isError && (
        <Alert
          type="error"
          showIcon
          message="系统参数加载失败"
          description={query.error instanceof Error ? query.error.message : '请稍后重试'}
        />
      )}

      <Card>
        {query.isLoading ? (
          <Skeleton active paragraph={{ rows: 4 }} />
        ) : (
          <Form
            form={form}
            layout="vertical"
            style={{ maxWidth: 640 }}
            onFinish={(vals) => saveMutation.mutate(vals)}
          >
            {(query.data ?? []).map((setting) => (
              <Form.Item
                key={setting.key}
                label={`${setting.key}${setting.description ? ` — ${setting.description}` : ''}`}
                name={setting.key}
                extra={`类型：${setting.valueType} · 最后更新：${formatDateTime(setting.updatedAtUtc)}`}
                rules={[{ required: true, message: `请输入 ${setting.key}` }]}
              >
                <Input />
              </Form.Item>
            ))}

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
          </Form>
        )}
      </Card>
    </Space>
  );
};
