import React, { useEffect } from 'react';
import {
  Alert,
  App as AntdApp,
  Button,
  Checkbox,
  Collapse,
  Divider,
  Drawer,
  Form,
  Input,
  Select,
  Skeleton,
  Space,
  Switch,
  Tag,
  Typography,
} from 'antd';
import { FileTextOutlined, RobotOutlined, SafetyCertificateOutlined } from '@ant-design/icons';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { ApiError } from '@/api/client';
import { useDisplayFormat } from '@/app/providers/UserPreferencesContext';
import { agentsKeys } from '@/features/agents/api/queryKeys';
import { useI18n } from '@/shared/i18n';
import { modulesApi } from '../api';
import { modulesKeys } from '../api/queryKeys';
import type { ModuleStatusDto, UpdateModuleAgentPolicyInput } from '../types';

const { Text } = Typography;

const PROMPT_TEMPLATE_VARIABLES = [
  '{{user_display_name}}',
  '{{user_name}}',
  '{{current_date}}',
  '{{current_time_utc}}',
] as const;

interface PolicyFormValues {
  isAiEnabled: boolean;
  allowReadTools: boolean;
  allowWriteTools: boolean;
  forceApprovalForWriteTools: boolean;
  enableCopilotEntry: boolean;
  defaultAgentSlug: string | null;
  disabledToolNames: string[];
  promptInjectionMode: string;
  promptInstructions: string;
}

interface ModuleAgentPolicyDrawerProps {
  module: ModuleStatusDto | null;
  moduleName: (key: string, name: string) => string;
  canManage: boolean;
  onClose: () => void;
}

export const ModuleAgentPolicyDrawer: React.FC<ModuleAgentPolicyDrawerProps> = ({
  module,
  moduleName,
  canManage,
  onClose,
}) => {
  const { t } = useI18n();
  const { message } = AntdApp.useApp();
  const { formatDateTime } = useDisplayFormat();
  const qc = useQueryClient();
  const [form] = Form.useForm<PolicyFormValues>();

  const policyQuery = useQuery({
    queryKey: modulesKeys.agentPolicy(module?.key ?? ''),
    queryFn: ({ signal }) => modulesApi.getAgentPolicy(module!.key, signal),
    enabled: Boolean(module),
  });

  const policy = policyQuery.data;

  useEffect(() => {
    if (!policy) return;
    form.setFieldsValue({
      isAiEnabled: policy.isAiEnabled,
      allowReadTools: policy.allowReadTools,
      allowWriteTools: policy.allowWriteTools,
      forceApprovalForWriteTools: policy.forceApprovalForWriteTools,
      enableCopilotEntry: policy.enableCopilotEntry,
      defaultAgentSlug: policy.defaultAgentSlug ?? null,
      disabledToolNames: policy.disabledToolNames ?? [],
      promptInjectionMode: policy.promptInjectionMode || 'ActiveContextAndTools',
      promptInstructions: policy.promptInstructions ?? '',
    });
  }, [form, policy]);

  const updateMutation = useMutation({
    mutationFn: (input: UpdateModuleAgentPolicyInput) =>
      modulesApi.updateAgentPolicy(module!.key, input),
    onSuccess: async () => {
      message.success(
        t('modules.aiPolicySaveSuccess', {
          name: module ? moduleName(module.key, module.name) : '',
        }),
      );
      await Promise.all([
        qc.invalidateQueries({ queryKey: modulesKeys.all }),
        qc.invalidateQueries({ queryKey: modulesKeys.agentPolicy(module!.key) }),
        qc.invalidateQueries({ queryKey: agentsKeys.catalog }),
        qc.invalidateQueries({ queryKey: agentsKeys.toolingCatalog }),
      ]);
      onClose();
    },
    onError: (err) => {
      message.error(err instanceof ApiError ? err.localizedMessage : t('modules.executeFailed'));
    },
  });

  const handleSave = async () => {
    if (!policy) return;
    const values = await form.validateFields();
    await updateMutation.mutateAsync({
      isAiEnabled: values.isAiEnabled,
      allowReadTools: values.allowReadTools,
      allowWriteTools: values.allowWriteTools,
      forceApprovalForWriteTools: values.forceApprovalForWriteTools,
      enableCopilotEntry: values.enableCopilotEntry,
      defaultAgentSlug: values.defaultAgentSlug || null,
      disabledToolNames: values.disabledToolNames ?? [],
      promptInstructions: values.promptInstructions?.trim() || null,
      promptInjectionMode: values.promptInjectionMode || 'ActiveContextAndTools',
      rowVersion: policy.rowVersion ?? null,
    });
  };

  const handleInsertVariable = (token: string) => {
    const current = form.getFieldValue('promptInstructions') ?? '';
    const separator = current.length > 0 && !current.endsWith(' ') && !current.endsWith('\n') ? ' ' : '';
    form.setFieldValue('promptInstructions', `${current}${separator}${token}`);
  };

  return (
    <Drawer
      title={
        <Space>
          <RobotOutlined />
          <span>
            {module
              ? t('modules.aiPolicyDrawerTitle', { name: moduleName(module.key, module.name) })
              : t('modules.actionConfigureAi')}
          </span>
        </Space>
      }
      open={Boolean(module)}
      size="large"
      destroyOnHidden
      onClose={onClose}
      extra={
        canManage ? (
          <Space>
            <Button onClick={onClose}>{t('common.cancel')}</Button>
            <Button
              type="primary"
              loading={updateMutation.isPending}
              disabled={!policy}
              data-testid="module-ai-policy-save-btn"
              onClick={() => {
                void handleSave();
              }}
            >
              {t('common.save')}
            </Button>
          </Space>
        ) : null
      }
    >
      {policyQuery.isLoading ? (
        <Skeleton active paragraph={{ rows: 8 }} />
      ) : policy ? (
        <Space orientation="vertical" size="middle" style={{ width: '100%' }}>
          {!policy.isModuleEnabled && (
            <Alert type="warning" showIcon title={t('modules.aiPolicyModuleDisabledWarn')} />
          )}
          {!policy.isAgentsModuleEnabled && (
            <Alert type="info" showIcon title={t('modules.aiPolicyAgentsDisabledWarn')} />
          )}

          <Alert
            type="info"
            showIcon
            icon={<SafetyCertificateOutlined />}
            title={t('modules.aiPolicyGuardrailNote')}
          />

          <Form<PolicyFormValues> form={form} layout="vertical" disabled={!canManage}>
            <Form.Item
              name="isAiEnabled"
              label={t('modules.aiPolicyFieldEnabled')}
              extra={t('modules.aiPolicyFieldEnabledHint')}
              valuePropName="checked"
            >
              <Switch data-testid="module-ai-enabled-switch" />
            </Form.Item>

            <Space size={24} wrap>
              <Form.Item
                name="allowReadTools"
                label={t('modules.aiPolicyFieldReadTools')}
                valuePropName="checked"
              >
                <Switch data-testid="module-ai-read-switch" />
              </Form.Item>
              <Form.Item
                name="allowWriteTools"
                label={t('modules.aiPolicyFieldWriteTools')}
                valuePropName="checked"
              >
                <Switch data-testid="module-ai-write-switch" />
              </Form.Item>
              <Form.Item
                name="forceApprovalForWriteTools"
                label={t('modules.aiPolicyFieldForceApproval')}
                valuePropName="checked"
              >
                <Switch data-testid="module-ai-force-approval-switch" />
              </Form.Item>
              <Form.Item
                name="enableCopilotEntry"
                label={t('modules.aiPolicyFieldCopilotEntry')}
                valuePropName="checked"
              >
                <Switch data-testid="module-ai-copilot-switch" />
              </Form.Item>
            </Space>

            <Form.Item
              name="defaultAgentSlug"
              label={t('modules.aiPolicyFieldDefaultAgent')}
              extra={t('modules.aiPolicyFieldDefaultAgentHint')}
            >
              <Select
                allowClear
                placeholder={t('modules.aiPolicyDefaultAgentPlaceholder')}
                options={policy.availableAgents.map((a) => ({
                  value: a.slug,
                  label: `${a.displayName} (${a.slug})`,
                }))}
              />
            </Form.Item>

            <Divider style={{ margin: '12px 0' }} />

            <Space size={6} style={{ marginBottom: 12 }}>
              <FileTextOutlined />
              <Text strong>{t('modules.aiPolicyPromptSection')}</Text>
            </Space>

            <Form.Item
              name="promptInjectionMode"
              label={t('modules.aiPolicyFieldPromptMode')}
            >
              <Select
                data-testid="module-ai-prompt-mode-select"
                options={[
                  {
                    value: 'ActiveContextAndTools',
                    label: t('modules.aiPolicyPromptMode.ActiveContextAndTools'),
                  },
                  {
                    value: 'PageContextOnly',
                    label: t('modules.aiPolicyPromptMode.PageContextOnly'),
                  },
                  {
                    value: 'Disabled',
                    label: t('modules.aiPolicyPromptMode.Disabled'),
                  },
                ]}
              />
            </Form.Item>

            <Form.Item
              name="promptInstructions"
              label={
                <Space size={8} wrap>
                  <span>{t('modules.aiPolicyFieldPromptInstructions')}</span>
                  {canManage && policy.defaultPromptGuidance && (
                    <>
                      <Button
                        size="small"
                        type="link"
                        style={{ padding: 0, height: 'auto' }}
                        data-testid="module-ai-prompt-fill-default"
                        onClick={() => form.setFieldValue('promptInstructions', policy.defaultPromptGuidance ?? '')}
                      >
                        {t('modules.aiPolicyPromptFillDefault')}
                      </Button>
                      <Button
                        size="small"
                        type="link"
                        style={{ padding: 0, height: 'auto' }}
                        data-testid="module-ai-prompt-reset-default"
                        onClick={() => form.setFieldValue('promptInstructions', '')}
                      >
                        {t('modules.aiPolicyPromptResetDefault')}
                      </Button>
                    </>
                  )}
                </Space>
              }
              extra={
                <Space orientation="vertical" size={6} style={{ width: '100%', marginTop: 4 }}>
                  <span>{t('modules.aiPolicyFieldPromptHint')}</span>
                  {canManage && (
                    <Space size={4} wrap>
                      <Text type="secondary" style={{ fontSize: 12 }}>
                        {t('modules.aiPolicyPromptVarsLabel')}
                      </Text>
                      {PROMPT_TEMPLATE_VARIABLES.map((token) => (
                        <Tag
                          key={token}
                          style={{ cursor: 'pointer', margin: 0 }}
                          data-testid={`module-ai-prompt-var-${token.replace(/[{}]/g, '')}`}
                          onClick={() => handleInsertVariable(token)}
                        >
                          {token}
                        </Tag>
                      ))}
                    </Space>
                  )}
                </Space>
              }
            >
              <Input.TextArea
                rows={5}
                maxLength={4000}
                showCount
                data-testid="module-ai-prompt-textarea"
                placeholder={t('modules.aiPolicyPromptPlaceholder')}
              />
            </Form.Item>

            {policy.defaultPromptGuidance && (
              <Collapse
                ghost
                size="small"
                style={{ marginBottom: 12 }}
                items={[
                  {
                    key: 'default-guidance',
                    label: t('modules.aiPolicyPromptDefaultPreview'),
                    children: (
                      <Typography.Paragraph
                        style={{
                          margin: 0,
                          fontSize: 12,
                          whiteSpace: 'pre-wrap',
                          color: 'var(--ant-color-text-secondary)',
                        }}
                      >
                        {policy.defaultPromptGuidance}
                      </Typography.Paragraph>
                    ),
                  },
                ]}
              />
            )}

            <Divider style={{ margin: '12px 0' }} />

            <Form.Item
              name="disabledToolNames"
              label={t('modules.aiPolicyFieldDisabledTools')}
              extra={t('modules.aiPolicyFieldDisabledToolsHint')}
            >
              {policy.tools.length === 0 ? (
                <Text type="secondary">{t('modules.aiPolicyNoTools')}</Text>
              ) : (
                <Checkbox.Group style={{ width: '100%' }}>
                  <Space orientation="vertical" size={8} style={{ width: '100%' }}>
                    {policy.tools.map((tool) => (
                      <div
                        key={tool.name}
                        style={{
                          padding: '8px 10px',
                          borderRadius: 8,
                          border: '1px solid rgba(120,120,128,0.2)',
                        }}
                      >
                        <Checkbox value={tool.name} data-testid={`module-ai-kill-${tool.name}`}>
                          <Space size={6} wrap>
                            <Text code>{tool.name}</Text>
                            <Tag color={tool.isWriteOperation ? 'orange' : 'green'}>
                              {tool.isWriteOperation
                                ? t('modules.aiToolWriteTag')
                                : t('modules.aiToolReadTag')}
                            </Tag>
                            {tool.requiredPermission && <Tag>{tool.requiredPermission}</Tag>}
                            <Tag color={tool.isEffectiveEnabled ? 'success' : 'default'}>
                              {tool.isEffectiveEnabled
                                ? t('modules.aiToolActiveTag')
                                : t('modules.aiToolBlockedTag')}
                            </Tag>
                          </Space>
                          {tool.description && (
                            <div style={{ fontSize: 12, color: '#71717a', marginTop: 2 }}>
                              {tool.description}
                            </div>
                          )}
                        </Checkbox>
                      </div>
                    ))}
                  </Space>
                </Checkbox.Group>
              )}
            </Form.Item>
          </Form>

          {policy.builtInAgentSlugs.length > 0 && (
            <div>
              <Text strong style={{ display: 'block', marginBottom: 6 }}>
                {t('modules.aiPolicyBuiltInAgentsLabel')}
              </Text>
              <Space wrap size={4}>
                {policy.builtInAgentSlugs.map((slug) => (
                  <Tag key={slug} color="purple">
                    {slug}
                  </Tag>
                ))}
              </Space>
            </div>
          )}

          {policy.updatedAtUtc && (
            <Text type="secondary" style={{ fontSize: 12 }}>
              {t('modules.aiPolicyUpdatedMeta', {
                user: policy.updatedByName ?? '-',
                time: formatDateTime(policy.updatedAtUtc),
              })}
            </Text>
          )}
        </Space>
      ) : null}
    </Drawer>
  );
};
