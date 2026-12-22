import React, { useEffect, useMemo } from 'react';
import {
  Alert,
  Button,
  Checkbox,
  Col,
  Drawer,
  Form,
  Input,
  InputNumber,
  Radio,
  Row,
  Select,
  Space,
  Switch,
  Tabs,
  Tag,
  Typography,
} from 'antd';
import {
  DeleteOutlined,
  PlusOutlined,
  SafetyCertificateOutlined,
} from '@ant-design/icons';
import { useI18n } from '@/shared/i18n';
import { MENU_ICON_NAMES, renderMenuIcon } from '@/shared/utils/iconRegistry';
import type {
  AgentBuiltinToolMode,
  AgentDefinitionDetailDto,
  AgentKnowledgeSearchMode,
  AgentResourceBindingMode,
  AgentToolingCatalogResponseDto,
  CreateAgentDefinitionInput,
  UpdateAgentDefinitionInput,
} from '../types';

const { Text } = Typography;

const TEMPLATE_VARIABLES = [
  '{{current_date}}',
  '{{current_time_utc}}',
  '{{user_display_name}}',
] as const;

const AGENT_ICON_OPTIONS = [
  'RobotOutlined',
  'SafetyCertificateOutlined',
  'DatabaseOutlined',
  'MonitorOutlined',
  'AuditOutlined',
  'ClusterOutlined',
  'ControlOutlined',
  'ToolOutlined',
  'FileSearchOutlined',
  'BookOutlined',
  'AppstoreOutlined',
  'SettingOutlined',
  'AlertOutlined',
  'BarChartOutlined',
].filter((name) => MENU_ICON_NAMES.includes(name));

interface DefinitionFormValues {
  slug: string;
  displayName: string;
  description: string;
  icon: string;
  category: string;
  requiredPermission?: string | null;
  systemInstructions: string;
  suggestedPrompts: string[];
  defaultProviderId?: string | null;
  defaultModel?: string | null;
  defaultReasoningEffort?: string | null;
  temperatureOverride?: number | null;
  maxOutputTokensOverride?: number | null;
  maxToolRoundsOverride?: number | null;
  builtinToolMode: AgentBuiltinToolMode;
  allowedBuiltinTools: string[];
  mcpBindingMode: AgentResourceBindingMode;
  allowedMcpServerIds: string[];
  skillBindingMode: AgentResourceBindingMode;
  allowedSkillIds: string[];
  knowledgeBindingMode: AgentResourceBindingMode;
  allowedKnowledgeCollectionIds: string[];
  knowledgeSearchMode: AgentKnowledgeSearchMode;
  subAgentSlugs: string[];
  allowHistoricalKnowledgeRag: boolean;
  allowLongTermMemory: boolean;
  allowTodoTracking: boolean;
  allowContextCompaction: boolean;
  forceApprovalForWriteTools: boolean;
  isEnabled: boolean;
  sortOrder: number;
  changeSummary?: string;
}

interface AgentDefinitionFormDrawerProps {
  open: boolean;
  editing: AgentDefinitionDetailDto | null;
  catalog: AgentToolingCatalogResponseDto | undefined;
  saving: boolean;
  onClose: () => void;
  onCreate: (input: CreateAgentDefinitionInput) => Promise<void>;
  onUpdate: (id: string, input: UpdateAgentDefinitionInput) => Promise<void>;
}

export const AgentDefinitionFormDrawer: React.FC<AgentDefinitionFormDrawerProps> = ({
  open,
  editing,
  catalog,
  saving,
  onClose,
  onCreate,
  onUpdate,
}) => {
  const { t } = useI18n();
  const [form] = Form.useForm<DefinitionFormValues>();

  const watchedProviderId = Form.useWatch('defaultProviderId', form);
  const watchedBuiltinMode = Form.useWatch('builtinToolMode', form) ?? 'Selected';
  const watchedMcpMode = Form.useWatch('mcpBindingMode', form) ?? 'None';
  const watchedSkillMode = Form.useWatch('skillBindingMode', form) ?? 'All';
  const watchedKbMode = Form.useWatch('knowledgeBindingMode', form) ?? 'None';
  const watchedPrompts = Form.useWatch('suggestedPrompts', form) ?? [];
  const watchedAllowedTools = Form.useWatch('allowedBuiltinTools', form) ?? [];

  useEffect(() => {
    if (!open) return;
    if (editing) {
      form.setFieldsValue({
        slug: editing.slug,
        displayName: editing.displayName,
        description: editing.description,
        icon: editing.icon || 'RobotOutlined',
        category: editing.category || 'operations',
        requiredPermission: editing.requiredPermission,
        systemInstructions: editing.systemInstructions,
        suggestedPrompts: editing.suggestedPrompts,
        defaultProviderId: editing.defaultProviderId,
        defaultModel: editing.defaultModel,
        defaultReasoningEffort: editing.defaultReasoningEffort ?? 'auto',
        temperatureOverride: editing.temperatureOverride,
        maxOutputTokensOverride: editing.maxOutputTokensOverride,
        maxToolRoundsOverride: editing.maxToolRoundsOverride,
        builtinToolMode:
          editing.builtinToolMode === 'All' ? 'All' : 'Selected',
        allowedBuiltinTools: editing.allowedBuiltinTools,
        mcpBindingMode:
          editing.mcpBindingMode === 'All' || editing.mcpBindingMode === 'Selected'
            ? editing.mcpBindingMode
            : 'None',
        allowedMcpServerIds: editing.allowedMcpServerIds,
        skillBindingMode:
          editing.skillBindingMode === 'None' || editing.skillBindingMode === 'Selected'
            ? editing.skillBindingMode
            : 'All',
        allowedSkillIds: editing.allowedSkillIds,
        knowledgeBindingMode:
          editing.knowledgeBindingMode === 'All' || editing.knowledgeBindingMode === 'Selected'
            ? editing.knowledgeBindingMode
            : 'None',
        allowedKnowledgeCollectionIds: editing.allowedKnowledgeCollectionIds ?? [],
        knowledgeSearchMode:
          editing.knowledgeSearchMode === 'OnDemandFunctionCalling'
            ? 'OnDemandFunctionCalling'
            : 'BeforeAIInvoke',
        subAgentSlugs: editing.subAgentSlugs,
        allowHistoricalKnowledgeRag: editing.allowHistoricalKnowledgeRag,
        allowLongTermMemory: editing.allowLongTermMemory ?? true,
        allowTodoTracking: editing.allowTodoTracking,
        allowContextCompaction: editing.allowContextCompaction,
        forceApprovalForWriteTools: editing.forceApprovalForWriteTools,
        isEnabled: editing.isEnabled,
        sortOrder: editing.sortOrder,
        changeSummary: '',
      });
    } else {
      form.resetFields();
      form.setFieldsValue({
        slug: '',
        displayName: '',
        description: '',
        icon: 'RobotOutlined',
        category: 'operations',
        requiredPermission: null,
        systemInstructions: '',
        suggestedPrompts: [],
        defaultProviderId: null,
        defaultModel: null,
        defaultReasoningEffort: 'auto',
        temperatureOverride: null,
        maxOutputTokensOverride: null,
        maxToolRoundsOverride: null,
        builtinToolMode: 'Selected',
        allowedBuiltinTools: [],
        mcpBindingMode: 'None',
        allowedMcpServerIds: [],
        skillBindingMode: 'All',
        allowedSkillIds: [],
        knowledgeBindingMode: 'None',
        allowedKnowledgeCollectionIds: [],
        knowledgeSearchMode: 'BeforeAIInvoke',
        subAgentSlugs: [],
        allowHistoricalKnowledgeRag: false,
        allowLongTermMemory: true,
        allowTodoTracking: true,
        allowContextCompaction: true,
        forceApprovalForWriteTools: false,
        isEnabled: true,
        sortOrder: 100,
        changeSummary: '',
      });
    }
  }, [editing, form, open]);

  const toolsByCategory = useMemo(() => {
    const groups = new Map<string, NonNullable<typeof catalog>['builtinTools']>();
    for (const item of catalog?.builtinTools ?? []) {
      const list = groups.get(item.category) ?? [];
      list.push(item);
      groups.set(item.category, list);
    }
    return Array.from(groups.entries()).sort(([a], [b]) => a.localeCompare(b));
  }, [catalog]);

  const selectedProvider = useMemo(
    () => (catalog?.providers ?? []).find((p) => p.id === watchedProviderId) ?? null,
    [catalog?.providers, watchedProviderId],
  );

  const subAgentOptions = useMemo(
    () =>
      (catalog?.subAgentCandidates ?? [])
        .filter((item) => !editing || item.slug !== editing.slug)
        .map((item) => ({
          value: item.slug,
          label: `${item.displayName} (${item.slug})${item.isEnabled ? '' : ` · ${t('agents.definitionsStatusDisabled')}`}`,
        })),
    [catalog?.subAgentCandidates, editing, t],
  );

  const insertVariable = (token: string) => {
    const current = (form.getFieldValue('systemInstructions') as string | undefined) ?? '';
    const sep = current.length > 0 && !current.endsWith(' ') && !current.endsWith('\n') ? ' ' : '';
    form.setFieldValue('systemInstructions', `${current}${sep}${token}`);
  };

  const handleSubmit = async () => {
    const values = await form.validateFields();
    const cleanedPrompts = (values.suggestedPrompts ?? [])
      .map((p) => p.trim())
      .filter(Boolean);
    const effort =
      values.defaultReasoningEffort && values.defaultReasoningEffort !== 'auto'
        ? values.defaultReasoningEffort
        : null;

    if (editing) {
      await onUpdate(editing.id, {
        displayName: values.displayName.trim(),
        description: values.description.trim(),
        systemInstructions: values.systemInstructions.trim(),
        icon: values.icon || 'RobotOutlined',
        category: values.category.trim() || 'operations',
        requiredPermission: values.requiredPermission?.trim() || null,
        suggestedPrompts: cleanedPrompts,
        defaultProviderId: values.defaultProviderId ?? null,
        defaultModel: values.defaultProviderId ? (values.defaultModel?.trim() || null) : null,
        defaultReasoningEffort: effort,
        temperatureOverride: values.temperatureOverride ?? null,
        maxOutputTokensOverride: values.maxOutputTokensOverride ?? null,
        maxToolRoundsOverride: values.maxToolRoundsOverride ?? null,
        builtinToolMode: values.builtinToolMode,
        allowedBuiltinTools: values.builtinToolMode === 'Selected' ? (values.allowedBuiltinTools ?? []) : [],
        mcpBindingMode: values.mcpBindingMode,
        allowedMcpServerIds: values.mcpBindingMode === 'Selected' ? (values.allowedMcpServerIds ?? []) : [],
        skillBindingMode: values.skillBindingMode,
        allowedSkillIds: values.skillBindingMode === 'Selected' ? (values.allowedSkillIds ?? []) : [],
        knowledgeBindingMode: values.knowledgeBindingMode,
        allowedKnowledgeCollectionIds:
          values.knowledgeBindingMode === 'Selected' ? (values.allowedKnowledgeCollectionIds ?? []) : [],
        knowledgeSearchMode: values.knowledgeSearchMode,
        subAgentSlugs: values.subAgentSlugs ?? [],
        allowHistoricalKnowledgeRag: values.allowHistoricalKnowledgeRag,
        allowLongTermMemory: values.allowLongTermMemory,
        allowTodoTracking: values.allowTodoTracking,
        allowContextCompaction: values.allowContextCompaction,
        forceApprovalForWriteTools: values.forceApprovalForWriteTools,
        isEnabled: values.isEnabled,
        sortOrder: values.sortOrder ?? 100,
        rowVersion: editing.rowVersion,
        changeSummary: values.changeSummary?.trim() || null,
      });
    } else {
      await onCreate({
        slug: values.slug.trim().toLowerCase(),
        displayName: values.displayName.trim(),
        description: values.description.trim(),
        systemInstructions: values.systemInstructions.trim(),
        icon: values.icon || 'RobotOutlined',
        category: values.category.trim() || 'operations',
        requiredPermission: values.requiredPermission?.trim() || null,
        suggestedPrompts: cleanedPrompts,
        defaultProviderId: values.defaultProviderId ?? null,
        defaultModel: values.defaultProviderId ? (values.defaultModel?.trim() || null) : null,
        defaultReasoningEffort: effort,
        temperatureOverride: values.temperatureOverride ?? null,
        maxOutputTokensOverride: values.maxOutputTokensOverride ?? null,
        maxToolRoundsOverride: values.maxToolRoundsOverride ?? null,
        builtinToolMode: values.builtinToolMode,
        allowedBuiltinTools: values.builtinToolMode === 'Selected' ? (values.allowedBuiltinTools ?? []) : [],
        mcpBindingMode: values.mcpBindingMode,
        allowedMcpServerIds: values.mcpBindingMode === 'Selected' ? (values.allowedMcpServerIds ?? []) : [],
        skillBindingMode: values.skillBindingMode,
        allowedSkillIds: values.skillBindingMode === 'Selected' ? (values.allowedSkillIds ?? []) : [],
        knowledgeBindingMode: values.knowledgeBindingMode,
        allowedKnowledgeCollectionIds:
          values.knowledgeBindingMode === 'Selected' ? (values.allowedKnowledgeCollectionIds ?? []) : [],
        knowledgeSearchMode: values.knowledgeSearchMode,
        subAgentSlugs: values.subAgentSlugs ?? [],
        allowHistoricalKnowledgeRag: values.allowHistoricalKnowledgeRag,
        allowLongTermMemory: values.allowLongTermMemory,
        allowTodoTracking: values.allowTodoTracking,
        allowContextCompaction: values.allowContextCompaction,
        forceApprovalForWriteTools: values.forceApprovalForWriteTools,
        isEnabled: values.isEnabled,
        sortOrder: values.sortOrder ?? 100,
        changeSummary: values.changeSummary?.trim() || null,
      });
    }
  };

  return (
    <Drawer
      title={
        editing
          ? `${t('agents.definitionsEditTitle')} · ${editing.displayName} (v${editing.currentVersion})`
          : t('agents.definitionsCreateTitle')
      }
      open={open}
      size="large"
      destroyOnHidden
      onClose={onClose}
      extra={
        <Space>
          <Button onClick={onClose}>{t('agents.actionCancel')}</Button>
          <Button
            type="primary"
            loading={saving}
            data-testid="agent-definition-save-btn"
            onClick={() => {
              void handleSubmit();
            }}
          >
            {t('agents.actionSaveTitle')}
          </Button>
        </Space>
      }
    >
      <Form<DefinitionFormValues>
        form={form}
        layout="vertical"
        onValuesChange={(changed) => {
          if ('defaultProviderId' in changed) {
            const nextId = changed.defaultProviderId as string | null | undefined;
            if (!nextId) {
              form.setFieldValue('defaultModel', null);
            } else {
              const found = (catalog?.providers ?? []).find((p) => p.id === nextId);
              form.setFieldValue('defaultModel', found?.defaultModel ?? found?.models[0] ?? null);
            }
          }
        }}
      >
        <Tabs
          key={editing?.id ?? 'create'}
          defaultActiveKey="basic"
          items={[
            {
              key: 'basic',
              label: t('agents.definitionsTabBasic'),
              forceRender: true,
              children: (
                <>
                  <Row gutter={12}>
                    <Col xs={24} sm={12}>
                      <Form.Item
                        name="displayName"
                        label={t('agents.definitionsFieldName')}
                        rules={[{ required: true, message: t('agents.definitionsFieldNameRequired') }]}
                      >
                        <Input
                          maxLength={100}
                          data-testid="agent-def-name-input"
                          placeholder={t('agents.definitionsFieldNamePlaceholder')}
                        />
                      </Form.Item>
                    </Col>
                    <Col xs={24} sm={12}>
                      <Form.Item
                        name="slug"
                        label={t('agents.definitionsFieldSlug')}
                        rules={[
                          { required: true, message: t('agents.definitionsFieldSlugRequired') },
                          {
                            pattern: /^[a-z0-9][a-z0-9_-]{1,63}$/,
                            message: t('agents.definitionsFieldSlugPattern'),
                          },
                        ]}
                      >
                        <Input
                          maxLength={64}
                          disabled={Boolean(editing)}
                          data-testid="agent-def-slug-input"
                          placeholder={t('agents.definitionsFieldSlugPlaceholder')}
                        />
                      </Form.Item>
                    </Col>
                  </Row>

                  <Row gutter={12}>
                    <Col xs={24} sm={8}>
                      <Form.Item name="icon" label={t('agents.definitionsFieldIcon')}>
                        <Select
                          options={AGENT_ICON_OPTIONS.map((name) => ({
                            value: name,
                            label: (
                              <Space size={6}>
                                {renderMenuIcon(name)}
                                <span>{name.replace(/Outlined$/, '')}</span>
                              </Space>
                            ),
                          }))}
                        />
                      </Form.Item>
                    </Col>
                    <Col xs={24} sm={8}>
                      <Form.Item name="category" label={t('agents.definitionsFieldCategory')}>
                        <Input maxLength={48} placeholder={t('agents.definitionsFieldCategoryPlaceholder')} />
                      </Form.Item>
                    </Col>
                    <Col xs={24} sm={8}>
                      <Form.Item name="sortOrder" label={t('agents.providersFieldSortOrder')}>
                        <InputNumber style={{ width: '100%' }} />
                      </Form.Item>
                    </Col>
                  </Row>

                  <Form.Item
                    name="description"
                    label={t('agents.definitionsFieldDescription')}
                    rules={[{ required: true, message: t('agents.definitionsFieldDescriptionRequired') }]}
                  >
                    <Input.TextArea
                      rows={2}
                      maxLength={500}
                      showCount
                      data-testid="agent-def-desc-input"
                      placeholder={t('agents.definitionsFieldDescriptionPlaceholder')}
                    />
                  </Form.Item>

                  <Form.Item
                    name="requiredPermission"
                    label={t('agents.definitionsFieldRequiredPermission')}
                    extra={t('agents.definitionsFieldRequiredPermissionHint')}
                  >
                    <Select
                      allowClear
                      showSearch
                      optionFilterProp="label"
                      placeholder={t('agents.definitionsFieldRequiredPermissionPlaceholder')}
                      options={(catalog?.permissions ?? []).map((p) => ({
                        value: p.code,
                        label: `${p.code} — ${p.name}`,
                      }))}
                    />
                  </Form.Item>

                  <Form.Item
                    name="systemInstructions"
                    label={
                      <Space size={8} wrap>
                        <span>{t('agents.definitionsFieldPrompt')}</span>
                        <Space size={4}>
                          {TEMPLATE_VARIABLES.map((token) => (
                            <Tag
                              key={token}
                              style={{ cursor: 'pointer', margin: 0 }}
                              onClick={() => insertVariable(token)}
                            >
                              + {token}
                            </Tag>
                          ))}
                        </Space>
                      </Space>
                    }
                    rules={[{ required: true, message: t('agents.definitionsFieldPromptRequired') }]}
                  >
                    <Input.TextArea
                      rows={8}
                      maxLength={32000}
                      showCount
                      data-testid="agent-def-prompt-input"
                      placeholder={t('agents.definitionsFieldPromptPlaceholder')}
                      style={{ fontFamily: 'ui-monospace, SFMono-Regular, Menlo, Consolas, monospace' }}
                    />
                  </Form.Item>

                  <Form.Item label={t('agents.definitionsFieldSuggestedPrompts')}>
                    <Space orientation="vertical" style={{ width: '100%' }} size={8}>
                      {watchedPrompts.map((promptValue, idx) => (
                        <Space.Compact key={idx} style={{ width: '100%' }}>
                          <Input
                            value={promptValue}
                            maxLength={300}
                            placeholder={t('agents.definitionsFieldSuggestedPromptPlaceholder')}
                            onChange={(e) => {
                              const next = [...watchedPrompts];
                              next[idx] = e.target.value;
                              form.setFieldValue('suggestedPrompts', next);
                            }}
                          />
                          <Button
                            icon={<DeleteOutlined />}
                            onClick={() => {
                              form.setFieldValue(
                                'suggestedPrompts',
                                watchedPrompts.filter((_, i) => i !== idx),
                              );
                            }}
                          />
                        </Space.Compact>
                      ))}
                      {watchedPrompts.length < 8 && (
                        <Button
                          type="dashed"
                          size="small"
                          icon={<PlusOutlined />}
                          onClick={() => {
                            form.setFieldValue('suggestedPrompts', [...watchedPrompts, '']);
                          }}
                        >
                          {t('agents.definitionsAddSuggestedPrompt')}
                        </Button>
                      )}
                    </Space>
                  </Form.Item>

                  <Row gutter={12}>
                    <Col xs={24} sm={16}>
                      <Form.Item
                        name="changeSummary"
                        label={t('agents.definitionsFieldChangeSummary')}
                      >
                        <Input
                          maxLength={200}
                          placeholder={t('agents.definitionsFieldChangeSummaryPlaceholder')}
                        />
                      </Form.Item>
                    </Col>
                    <Col xs={24} sm={8}>
                      <Form.Item
                        name="isEnabled"
                        label={t('agents.definitionsFieldIsEnabled')}
                        valuePropName="checked"
                      >
                        <Switch />
                      </Form.Item>
                    </Col>
                  </Row>
                </>
              ),
            },
            {
              key: 'capabilities',
              label: t('agents.definitionsTabCapabilities'),
              forceRender: true,
              children: (
                <Space orientation="vertical" size="middle" style={{ width: '100%' }}>
                  <Alert
                    type="info"
                    showIcon
                    icon={<SafetyCertificateOutlined />}
                    title={t('agents.definitionsZeroPrivilegeBanner')}
                  />

                  <div>
                    <Form.Item name="builtinToolMode" label={t('agents.definitionsFieldBuiltinMode')}>
                      <Radio.Group optionType="button" buttonStyle="solid">
                        <Radio.Button value="Selected">{t('agents.definitionsModeSelected')}</Radio.Button>
                        <Radio.Button value="All">{t('agents.definitionsModeAll')}</Radio.Button>
                      </Radio.Group>
                    </Form.Item>

                    {watchedBuiltinMode === 'Selected' && (
                      <>
                        <Space style={{ marginBottom: 8 }} wrap>
                          <Button
                            size="small"
                            onClick={() =>
                              form.setFieldValue(
                                'allowedBuiltinTools',
                                (catalog?.builtinTools ?? [])
                                  .filter((item) => !item.isWriteOperation)
                                  .map((item) => item.name),
                              )
                            }
                          >
                            {t('agents.definitionsSelectReadOnlyTools')}
                          </Button>
                          <Button
                            size="small"
                            onClick={() =>
                              form.setFieldValue(
                                'allowedBuiltinTools',
                                (catalog?.builtinTools ?? []).map((item) => item.name),
                              )
                            }
                          >
                            {t('agents.definitionsSelectAllTools')}
                          </Button>
                          <Button
                            size="small"
                            onClick={() => form.setFieldValue('allowedBuiltinTools', [])}
                          >
                            {t('agents.definitionsClearTools')}
                          </Button>
                          <Text type="secondary" style={{ fontSize: 12 }}>
                            {t('agents.definitionsSelectedToolCount', { count: watchedAllowedTools.length })}
                          </Text>
                        </Space>

                        <Form.Item name="allowedBuiltinTools">
                          <Checkbox.Group style={{ width: '100%' }}>
                            <Space orientation="vertical" size={12} style={{ width: '100%' }}>
                              {toolsByCategory.map(([category, items]) => (
                                <div key={category}>
                                  <div style={{ fontWeight: 600, fontSize: 12, marginBottom: 6 }}>
                                    {category.toUpperCase()}
                                  </div>
                                  <Row gutter={[8, 6]}>
                                    {items.map((tool) => (
                                      <Col key={tool.name} xs={24} sm={12}>
                                        <Checkbox value={tool.name}>
                                          <Space size={4} wrap>
                                            <Text code style={{ fontSize: 12 }}>
                                              {tool.name}
                                            </Text>
                                            <Tag color={tool.isWriteOperation ? 'orange' : 'green'}>
                                              {tool.isWriteOperation
                                                ? t('agents.toolRequiresApprovalTag')
                                                : t('agents.toolReadOnlyTag')}
                                            </Tag>
                                          </Space>
                                          <div style={{ fontSize: 11.5, color: '#71717a', marginTop: 2 }}>
                                            {tool.description}
                                          </div>
                                        </Checkbox>
                                      </Col>
                                    ))}
                                  </Row>
                                </div>
                              ))}
                            </Space>
                          </Checkbox.Group>
                        </Form.Item>
                      </>
                    )}
                  </div>

                  <div>
                    <Form.Item name="mcpBindingMode" label={t('agents.definitionsFieldMcpMode')}>
                      <Radio.Group optionType="button" buttonStyle="solid">
                        <Radio.Button value="None">{t('agents.definitionsModeNone')}</Radio.Button>
                        <Radio.Button value="All">{t('agents.definitionsModeAll')}</Radio.Button>
                        <Radio.Button value="Selected">{t('agents.definitionsModeSelected')}</Radio.Button>
                      </Radio.Group>
                    </Form.Item>
                    {watchedMcpMode === 'Selected' && (
                      <Form.Item name="allowedMcpServerIds">
                        <Select
                          mode="multiple"
                          allowClear
                          placeholder={t('agents.definitionsSelectMcpPlaceholder')}
                          options={(catalog?.mcpServers ?? []).map((m) => ({
                            value: m.id,
                            label: `${m.name} (${m.slug}) · ${t('agents.mcpToolCountLabel', { count: m.discoveredToolCount })}`,
                          }))}
                        />
                      </Form.Item>
                    )}
                  </div>

                  <div>
                    <Form.Item name="skillBindingMode" label={t('agents.definitionsFieldSkillMode')}>
                      <Radio.Group optionType="button" buttonStyle="solid">
                        <Radio.Button value="None">{t('agents.definitionsModeNone')}</Radio.Button>
                        <Radio.Button value="All">{t('agents.definitionsModeAll')}</Radio.Button>
                        <Radio.Button value="Selected">{t('agents.definitionsModeSelected')}</Radio.Button>
                      </Radio.Group>
                    </Form.Item>
                    {watchedSkillMode === 'Selected' && (
                      <Form.Item name="allowedSkillIds">
                        <Select
                          mode="multiple"
                          allowClear
                          placeholder={t('agents.definitionsSelectSkillsPlaceholder')}
                          options={(catalog?.skills ?? []).map((s) => ({
                            value: s.id,
                            label: `${s.name} [${s.category}]`,
                          }))}
                        />
                      </Form.Item>
                    )}
                  </div>

                  <div>
                    <Form.Item name="knowledgeBindingMode" label={t('agents.definitionsFieldKnowledgeMode')}>
                      <Radio.Group optionType="button" buttonStyle="solid">
                        <Radio.Button value="None">{t('agents.definitionsModeNone')}</Radio.Button>
                        <Radio.Button value="All">{t('agents.definitionsModeAll')}</Radio.Button>
                        <Radio.Button value="Selected">{t('agents.definitionsModeSelected')}</Radio.Button>
                      </Radio.Group>
                    </Form.Item>
                    {watchedKbMode === 'Selected' && (
                      <Form.Item name="allowedKnowledgeCollectionIds">
                        <Select
                          mode="multiple"
                          allowClear
                          placeholder={t('agents.definitionsSelectKnowledgePlaceholder')}
                          options={(catalog?.knowledgeCollections ?? []).map((kb) => ({
                            value: kb.id,
                            label: t('agents.definitionsKbOptionLabel', {
                              name: kb.name,
                              slug: kb.slug,
                              docs: kb.documentCount,
                              chunks: kb.chunkCount,
                            }),
                          }))}
                        />
                      </Form.Item>
                    )}
                    {watchedKbMode !== 'None' && (
                      <Form.Item
                        name="knowledgeSearchMode"
                        label={t('agents.definitionsFieldKnowledgeSearchMode')}
                      >
                        <Select
                          options={[
                            {
                              value: 'BeforeAIInvoke',
                              label: t('agents.definitionsKbSearchBeforeInvoke'),
                            },
                            {
                              value: 'OnDemandFunctionCalling',
                              label: t('agents.definitionsKbSearchOnDemand'),
                            },
                          ]}
                        />
                      </Form.Item>
                    )}
                  </div>

                  <Form.Item
                    name="subAgentSlugs"
                    label={t('agents.definitionsFieldSubAgents')}
                    extra={t('agents.definitionsFieldSubAgentsHint')}
                  >
                    <Select
                      mode="multiple"
                      allowClear
                      maxCount={8}
                      placeholder={t('agents.definitionsSelectSubAgentsPlaceholder')}
                      options={subAgentOptions}
                    />
                  </Form.Item>
                </Space>
              ),
            },
            {
              key: 'runtime',
              label: t('agents.definitionsTabRuntime'),
              forceRender: true,
              children: (
                <>
                  <Row gutter={12}>
                    <Col xs={24} sm={12}>
                      <Form.Item
                        name="defaultProviderId"
                        label={t('agents.definitionsFieldDefaultProvider')}
                      >
                        <Select
                          allowClear
                          placeholder={t('agents.definitionsInheritGlobalProvider')}
                          options={(catalog?.providers ?? []).map((p) => ({
                            value: p.id,
                            label: p.isDefault
                              ? `${p.name} (${t('agents.providersDefaultTag')})`
                              : p.name,
                          }))}
                        />
                      </Form.Item>
                    </Col>
                    <Col xs={24} sm={12}>
                      <Form.Item
                        name="defaultModel"
                        label={t('agents.definitionsFieldDefaultModel')}
                      >
                        <Select
                          allowClear
                          disabled={!selectedProvider}
                          placeholder={t('agents.definitionsInheritProviderModel')}
                          options={(selectedProvider?.models ?? []).map((m) => ({
                            value: m,
                            label: m,
                          }))}
                        />
                      </Form.Item>
                    </Col>
                  </Row>

                  <Row gutter={12}>
                    <Col xs={24} sm={12}>
                      <Form.Item
                        name="defaultReasoningEffort"
                        label={t('agents.definitionsFieldDefaultEffort')}
                      >
                        <Select
                          options={[
                            { value: 'auto', label: t('agents.reasoningEffort.auto') },
                            { value: 'none', label: t('agents.reasoningEffort.none') },
                            { value: 'low', label: t('agents.reasoningEffort.low') },
                            { value: 'medium', label: t('agents.reasoningEffort.medium') },
                            { value: 'high', label: t('agents.reasoningEffort.high') },
                            { value: 'xhigh', label: t('agents.reasoningEffort.xhigh') },
                          ]}
                        />
                      </Form.Item>
                    </Col>
                    <Col xs={24} sm={12}>
                      <Form.Item
                        name="maxToolRoundsOverride"
                        label={t('agents.definitionsFieldMaxToolRounds')}
                      >
                        <InputNumber min={1} max={20} style={{ width: '100%' }} />
                      </Form.Item>
                    </Col>
                  </Row>

                  <Row gutter={12}>
                    <Col xs={24} sm={12}>
                      <Form.Item
                        name="temperatureOverride"
                        label={t('agents.definitionsFieldTemperatureOverride')}
                        tooltip={t('agents.providersFieldTemperatureHint')}
                      >
                        <InputNumber min={0} max={2} step={0.1} style={{ width: '100%' }} />
                      </Form.Item>
                    </Col>
                    <Col xs={24} sm={12}>
                      <Form.Item
                        name="maxOutputTokensOverride"
                        label={t('agents.definitionsFieldMaxOutputTokens')}
                      >
                        <InputNumber min={128} max={32768} step={128} style={{ width: '100%' }} />
                      </Form.Item>
                    </Col>
                  </Row>

                  <Row gutter={[16, 8]}>
                    <Col xs={12}>
                      <Form.Item
                        name="allowTodoTracking"
                        label={t('agents.definitionsSwitchTodo')}
                        valuePropName="checked"
                      >
                        <Switch />
                      </Form.Item>
                    </Col>
                    <Col xs={12}>
                      <Form.Item
                        name="allowContextCompaction"
                        label={t('agents.definitionsSwitchCompaction')}
                        valuePropName="checked"
                      >
                        <Switch />
                      </Form.Item>
                    </Col>
                    <Col xs={12}>
                      <Form.Item
                        name="allowHistoricalKnowledgeRag"
                        label={t('agents.definitionsSwitchHistoryRag')}
                        valuePropName="checked"
                      >
                        <Switch />
                      </Form.Item>
                    </Col>
                    <Col xs={12}>
                      <Form.Item
                        name="allowLongTermMemory"
                        label={t('agents.definitionsSwitchLongTermMemory')}
                        valuePropName="checked"
                      >
                        <Switch />
                      </Form.Item>
                    </Col>
                    <Col xs={12}>
                      <Form.Item
                        name="forceApprovalForWriteTools"
                        label={t('agents.definitionsSwitchForceApproval')}
                        extra={t('agents.definitionsSwitchForceApprovalHint')}
                        valuePropName="checked"
                      >
                        <Switch />
                      </Form.Item>
                    </Col>
                  </Row>
                </>
              ),
            },
          ]}
        />
      </Form>
    </Drawer>
  );
};
