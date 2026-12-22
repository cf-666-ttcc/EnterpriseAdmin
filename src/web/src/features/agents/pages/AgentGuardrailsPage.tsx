import React, { useMemo, useState } from 'react';
import { PageContainer } from '@ant-design/pro-components/layout';
import {
  Alert,
  App as AntdApp,
  AutoComplete,
  Button,
  Card,
  Col,
  Form,
  Input,
  InputNumber,
  Modal,
  Popconfirm,
  Row,
  Select,
  Space,
  Switch,
  Table,
  Tabs,
  Tag,
  Typography,
} from 'antd';
import type { ColumnsType } from 'antd/es/table';
import {
  DeleteOutlined,
  EditOutlined,
  ExperimentOutlined,
  PlusOutlined,
  ReloadOutlined,
  SafetyCertificateOutlined,
} from '@ant-design/icons';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { ApiError } from '@/api/client';
import { useDisplayFormat } from '@/app/providers/UserPreferencesContext';
import { useI18n } from '@/shared/i18n';
import { agentsApi } from '../api';
import { agentsKeys } from '../api/queryKeys';
import type {
  AgentGuardrailArgumentAssertionDto,
  AgentGuardrailEnforcementMode,
  AgentGuardrailLogDto,
  AgentGuardrailPhase,
  AgentGuardrailRuleDto,
  AgentGuardrailVerdict,
  CreateAgentGuardrailRuleInput,
  EvaluateAgentGuardrailInput,
  EvaluateAgentGuardrailResponseDto,
  UpdateAgentGuardrailRuleInput,
} from '../types';

interface RuleFormValues {
  name: string;
  description: string;
  phase: AgentGuardrailPhase;
  targetAgentSlug?: string | null;
  toolNamePattern?: string | null;
  verdict: AgentGuardrailVerdict;
  enforcementMode: AgentGuardrailEnforcementMode;
  priority: number;
  matchMode: 'all' | 'any';
  textRegex?: string | null;
  keywords?: string[];
  messageTemplate?: string | null;
  isEnabled: boolean;
}

function verdictColor(verdict: string): string {
  switch (verdict) {
    case 'AutoApprove':
      return 'green';
    case 'RequireApproval':
      return 'orange';
    case 'Deny':
      return 'red';
    case 'Redact':
      return 'purple';
    default:
      return 'default';
  }
}

export const AgentGuardrailsPage: React.FC = () => {
  const { t } = useI18n();
  const { message } = AntdApp.useApp();
  const { formatDateTime } = useDisplayFormat();
  const qc = useQueryClient();

  const [activeTab, setActiveTab] = useState<string>('rules');
  const [ruleForm] = Form.useForm<RuleFormValues>();
  const [simForm] = Form.useForm<EvaluateAgentGuardrailInput>();

  const [ruleModalOpen, setRuleModalOpen] = useState(false);
  const [editingRule, setEditingRule] = useState<AgentGuardrailRuleDto | null>(null);
  const [modalPhase, setModalPhase] = useState<AgentGuardrailPhase>('PreToolCall');
  const [assertions, setAssertions] = useState<AgentGuardrailArgumentAssertionDto[]>([]);

  const [simResult, setSimResult] = useState<EvaluateAgentGuardrailResponseDto | null>(null);
  const [logPhaseFilter, setLogPhaseFilter] = useState<string | undefined>(undefined);
  const [logVerdictFilter, setLogVerdictFilter] = useState<string | undefined>(undefined);

  const rulesQuery = useQuery({
    queryKey: agentsKeys.guardrailRules,
    queryFn: ({ signal }) => agentsApi.listGuardrailRules(signal),
  });

  const toolingCatalogQuery = useQuery({
    queryKey: agentsKeys.toolingCatalog,
    queryFn: ({ signal }) => agentsApi.getToolingCatalog(signal).catch(() => null),
    enabled: ruleModalOpen || activeTab === 'simulator',
    retry: false,
  });

  const agentSlugOptions = useMemo(() => {
    const slugs = new Map<string, string>();
    for (const item of toolingCatalogQuery.data?.subAgentCandidates ?? []) {
      slugs.set(item.slug, `${item.displayName} (${item.slug})`);
    }
    for (const rule of rulesQuery.data ?? []) {
      if (rule.targetAgentSlug && !slugs.has(rule.targetAgentSlug)) {
        slugs.set(rule.targetAgentSlug, rule.targetAgentSlug);
      }
    }
    return Array.from(slugs.entries()).map(([value, label]) => ({ value, label }));
  }, [rulesQuery.data, toolingCatalogQuery.data?.subAgentCandidates]);

  const toolPatternOptions = useMemo(() => {
    const names = new Set<string>();
    for (const tool of toolingCatalogQuery.data?.builtinTools ?? []) {
      names.add(tool.name);
    }
    for (const srv of toolingCatalogQuery.data?.mcpServers ?? []) {
      names.add(`mcp_${srv.slug}__*`);
    }
    for (const rule of rulesQuery.data ?? []) {
      if (rule.toolNamePattern) names.add(rule.toolNamePattern);
    }
    return Array.from(names)
      .sort()
      .map((name) => ({ value: name, label: name }));
  }, [rulesQuery.data, toolingCatalogQuery.data?.builtinTools, toolingCatalogQuery.data?.mcpServers]);

  const logsQuery = useQuery({
    queryKey: agentsKeys.guardrailLogs(logPhaseFilter ?? null, logVerdictFilter ?? null),
    queryFn: ({ signal }) =>
      agentsApi.listGuardrailLogs(
        {
          phase: logPhaseFilter ?? null,
          verdict: logVerdictFilter ?? null,
          limit: 100,
        },
        signal,
      ),
  });

  const saveRuleMutation = useMutation({
    mutationFn: async (values: RuleFormValues) => {
      const cleanedAssertions = assertions
        .filter((a) => a.path.trim().length > 0 && a.operator.trim().length > 0)
        .map((a) => ({
          path: a.path.trim(),
          operator: a.operator.trim(),
          value: a.value?.trim() || null,
        }));

      const condition = {
        matchMode: values.matchMode || 'all',
        textRegex: values.textRegex?.trim() || null,
        keywords: (values.keywords ?? []).map((k) => k.trim()).filter(Boolean),
        argumentAssertions: cleanedAssertions,
      };

      if (editingRule) {
        const input: UpdateAgentGuardrailRuleInput = {
          name: values.name.trim(),
          description: values.description?.trim() ?? '',
          phase: values.phase,
          targetAgentSlug: values.targetAgentSlug?.trim() || null,
          toolNamePattern: values.toolNamePattern?.trim() || null,
          condition,
          verdict: values.verdict,
          enforcementMode: values.enforcementMode,
          messageTemplate: values.messageTemplate?.trim() || null,
          priority: values.priority,
          isEnabled: values.isEnabled,
          rowVersion: editingRule.rowVersion,
        };
        return agentsApi.updateGuardrailRule(editingRule.id, input);
      }

      const input: CreateAgentGuardrailRuleInput = {
        name: values.name.trim(),
        description: values.description?.trim() ?? '',
        phase: values.phase,
        targetAgentSlug: values.targetAgentSlug?.trim() || null,
        toolNamePattern: values.toolNamePattern?.trim() || null,
        condition,
        verdict: values.verdict,
        enforcementMode: values.enforcementMode,
        messageTemplate: values.messageTemplate?.trim() || null,
        priority: values.priority,
        isEnabled: values.isEnabled,
      };
      return agentsApi.createGuardrailRule(input);
    },
    onSuccess: async () => {
      message.success(t('agents.guardrailsSavedSuccess'));
      setRuleModalOpen(false);
      setEditingRule(null);
      await qc.invalidateQueries({ queryKey: agentsKeys.guardrailRules });
    },
    onError: (err) => {
      message.error(err instanceof ApiError ? err.localizedMessage : t('agents.loadError'));
    },
  });

  const deleteRuleMutation = useMutation({
    mutationFn: (id: string) => agentsApi.deleteGuardrailRule(id),
    onSuccess: async () => {
      message.success(t('agents.guardrailsDeletedSuccess'));
      await qc.invalidateQueries({ queryKey: agentsKeys.guardrailRules });
    },
    onError: (err) => {
      message.error(err instanceof ApiError ? err.localizedMessage : t('agents.loadError'));
    },
  });

  const evaluateMutation = useMutation({
    mutationFn: (input: EvaluateAgentGuardrailInput) => agentsApi.evaluateGuardrail(input),
    onSuccess: (res) => {
      setSimResult(res);
    },
    onError: (err) => {
      message.error(err instanceof ApiError ? err.localizedMessage : t('agents.loadError'));
    },
  });

  const verdictLabel = (verdict: string): string => {
    switch (verdict) {
      case 'AutoApprove':
        return t('agents.guardrailsVerdictAutoApprove');
      case 'RequireApproval':
        return t('agents.guardrailsVerdictRequireApproval');
      case 'Deny':
        return t('agents.guardrailsVerdictDeny');
      case 'Redact':
        return t('agents.guardrailsVerdictRedact');
      default:
        return verdict;
    }
  };

  const modeLabel = (mode: string): string =>
    mode === 'AuditOnly'
      ? t('agents.guardrailsModeAuditOnly')
      : t('agents.guardrailsModeEnforce');

  const phaseOptions = useMemo<{ label: string; value: AgentGuardrailPhase }[]>(
    () => [
      { label: t('agents.guardrailsPhasePreModel'), value: 'PreModelCall' },
      { label: t('agents.guardrailsPhasePostModel'), value: 'PostModelCall' },
      { label: t('agents.guardrailsPhasePreTool'), value: 'PreToolCall' },
      { label: t('agents.guardrailsPhasePostTool'), value: 'PostToolCall' },
    ],
    [t],
  );

  const assertionOperators = useMemo(
    () => [
      { label: '==', value: '==' },
      { label: '!=', value: '!=' },
      { label: '>', value: '>' },
      { label: '>=', value: '>=' },
      { label: '<', value: '<' },
      { label: '<=', value: '<=' },
      { label: t('agents.guardrailsOpContains'), value: 'contains' },
      { label: t('agents.guardrailsOpRegex'), value: 'regex' },
      { label: t('agents.guardrailsOpExists'), value: 'exists' },
      { label: t('agents.guardrailsOpIn'), value: 'in' },
    ],
    [t],
  );

  const openCreateRule = () => {
    setEditingRule(null);
    setModalPhase('PreToolCall');
    setAssertions([]);
    ruleForm.resetFields();
    ruleForm.setFieldsValue({
      name: '',
      description: '',
      phase: 'PreToolCall',
      targetAgentSlug: null,
      toolNamePattern: null,
      verdict: 'Deny',
      enforcementMode: 'Enforce',
      priority: 100,
      matchMode: 'all',
      textRegex: null,
      keywords: [],
      messageTemplate: null,
      isEnabled: true,
    });
    setRuleModalOpen(true);
  };

  const openEditRule = (rule: AgentGuardrailRuleDto) => {
    setEditingRule(rule);
    const phase = rule.phase as AgentGuardrailPhase;
    setModalPhase(phase);
    setAssertions((rule.condition.argumentAssertions ?? []).map((a) => ({ ...a })));
    ruleForm.setFieldsValue({
      name: rule.name,
      description: rule.description,
      phase,
      targetAgentSlug: rule.targetAgentSlug,
      toolNamePattern: rule.toolNamePattern,
      verdict: rule.verdict as AgentGuardrailVerdict,
      enforcementMode: rule.enforcementMode as AgentGuardrailEnforcementMode,
      priority: rule.priority,
      matchMode: (rule.condition.matchMode === 'any' ? 'any' : 'all'),
      textRegex: rule.condition.textRegex ?? null,
      keywords: rule.condition.keywords ?? [],
      messageTemplate: rule.messageTemplate,
      isEnabled: rule.isEnabled,
    });
    setRuleModalOpen(true);
  };

  const handleSaveRule = async () => {
    const values = await ruleForm.validateFields();
    saveRuleMutation.mutate(values);
  };

  const handleRunSimulator = async () => {
    const values = await simForm.validateFields();
    evaluateMutation.mutate({
      phase: values.phase,
      agentSlug: values.agentSlug?.trim() || null,
      toolName: values.toolName?.trim() || null,
      argumentsJson: values.argumentsJson?.trim() || null,
      text: values.text?.trim() || null,
    });
  };

  const handleRefresh = () => {
    void Promise.all([
      qc.invalidateQueries({ queryKey: agentsKeys.guardrailRules }),
      qc.invalidateQueries({ queryKey: agentsKeys.guardrailLogs(logPhaseFilter ?? null, logVerdictFilter ?? null) }),
    ]);
  };

  const ruleColumns = useMemo<ColumnsType<AgentGuardrailRuleDto>>(
    () => [
      {
        title: t('agents.guardrailsColRule'),
        dataIndex: 'name',
        key: 'name',
        render: (_val, row) => (
          <div>
            <Space size={6} wrap>
              <SafetyCertificateOutlined />
              <Typography.Text strong>{row.name}</Typography.Text>
              <Tag>{`P${row.priority}`}</Tag>
              {row.isBuiltIn ? <Tag color="default">{t('agents.workflowsBuiltInTag')}</Tag> : null}
              <Tag color={row.isEnabled ? 'success' : 'default'}>
                {row.isEnabled ? t('common.enabled') : t('common.disabled')}
              </Tag>
            </Space>
            {row.description ? (
              <div>
                <Typography.Text type="secondary" style={{ fontSize: 12 }}>
                  {row.description}
                </Typography.Text>
              </div>
            ) : null}
          </div>
        ),
      },
      {
        title: t('agents.guardrailsColPhase'),
        key: 'phase',
        width: 210,
        render: (_val, row) => (
          <Space orientation="vertical" size={2}>
            <Tag color="blue">{row.phase}</Tag>
            <Space size={4} wrap>
              {row.targetAgentSlug ? (
                <Tag>{t('agents.guardrailsAgentTag', { slug: row.targetAgentSlug })}</Tag>
              ) : null}
              {row.toolNamePattern ? (
                <Tag color="cyan">{t('agents.guardrailsToolTag', { pattern: row.toolNamePattern })}</Tag>
              ) : null}
            </Space>
          </Space>
        ),
      },
      {
        title: t('agents.guardrailsColCondition'),
        key: 'condition',
        render: (_val, row) => {
          const parts: string[] = [];
          if (row.condition.textRegex) parts.push(`regex: ${row.condition.textRegex}`);
          if (row.condition.keywords?.length) parts.push(`kw: ${row.condition.keywords.join(', ')}`);
          if (row.condition.argumentAssertions?.length) {
            parts.push(
              row.condition.argumentAssertions
                .map((a) => `${a.path} ${a.operator} ${a.value ?? ''}`.trim())
                .join(row.condition.matchMode === 'any' ? ' OR ' : ' AND '),
            );
          }
          return (
            <Typography.Text type="secondary" style={{ fontSize: 12 }}>
              {parts.length > 0 ? parts.join(' · ') : '-'}
            </Typography.Text>
          );
        },
      },
      {
        title: t('agents.guardrailsColVerdict'),
        key: 'verdict',
        width: 220,
        render: (_val, row) => (
          <Space orientation="vertical" size={2}>
            <Tag color={verdictColor(row.verdict)}>{verdictLabel(row.verdict)}</Tag>
            <Tag color={row.enforcementMode === 'AuditOnly' ? 'gold' : 'geekblue'}>
              {modeLabel(row.enforcementMode)}
            </Tag>
          </Space>
        ),
      },
      {
        title: t('common.actions'),
        key: 'actions',
        width: 120,
        render: (_val, row) => (
          <Space size={4}>
            <Button
              size="small"
              icon={<EditOutlined />}
              data-testid={`guardrail-edit-${row.id}`}
              onClick={() => openEditRule(row)}
            />
            {!row.isBuiltIn ? (
              <Popconfirm
                title={t('common.delete')}
                onConfirm={() => deleteRuleMutation.mutate(row.id)}
              >
                <Button size="small" danger icon={<DeleteOutlined />} />
              </Popconfirm>
            ) : null}
          </Space>
        ),
      },
    ],
    // eslint-disable-next-line react-hooks/exhaustive-deps
    [t],
  );

  const logColumns = useMemo<ColumnsType<AgentGuardrailLogDto>>(
    () => [
      {
        title: t('common.createdAt'),
        dataIndex: 'createdAtUtc',
        key: 'createdAtUtc',
        width: 165,
        render: (v: string) => formatDateTime(v),
      },
      {
        title: t('agents.guardrailsColRule'),
        dataIndex: 'ruleNameSnapshot',
        key: 'ruleNameSnapshot',
        width: 210,
      },
      {
        title: t('agents.guardrailsColPhase'),
        key: 'phase',
        width: 185,
        render: (_v, row) => (
          <Space orientation="vertical" size={2}>
            <Tag color="blue">{row.phase}</Tag>
            <Typography.Text type="secondary" style={{ fontSize: 11.5 }}>
              {`${row.agentName}${row.toolName ? ` · ${row.toolName}` : ''}`}
            </Typography.Text>
          </Space>
        ),
      },
      {
        title: t('agents.guardrailsColVerdict'),
        key: 'verdict',
        width: 185,
        render: (_v, row) => (
          <Space size={4} wrap>
            <Tag color={verdictColor(row.verdict)}>{row.verdict}</Tag>
            <Tag color={row.wasEnforced ? 'red' : 'gold'}>
              {modeLabel(row.enforcementMode)}
            </Tag>
          </Space>
        ),
      },
      {
        title: t('agents.guardrailsColCondition'),
        dataIndex: 'matchedDetail',
        key: 'matchedDetail',
        ellipsis: true,
      },
    ],
    // eslint-disable-next-line react-hooks/exhaustive-deps
    [formatDateTime, t],
  );

  const verdictOptions = useMemo(
    () => [
      {
        label: t('agents.guardrailsVerdictAutoApprove'),
        value: 'AutoApprove',
        disabled: modalPhase !== 'PreToolCall',
      },
      {
        label: t('agents.guardrailsVerdictRequireApproval'),
        value: 'RequireApproval',
        disabled: modalPhase !== 'PreToolCall',
      },
      { label: t('agents.guardrailsVerdictDeny'), value: 'Deny' },
      { label: t('agents.guardrailsVerdictRedact'), value: 'Redact' },
    ],
    [modalPhase, t],
  );

  return (
    <PageContainer
      title={t('agents.guardrailsTitle')}
      subTitle={t('agents.guardrailsSubtitle')}
      extra={[
        <Button key="refresh" icon={<ReloadOutlined />} onClick={handleRefresh}>
          {t('common.refresh')}
        </Button>,
        <Button
          key="create"
          type="primary"
          icon={<PlusOutlined />}
          data-testid="guardrail-create-btn"
          onClick={openCreateRule}
        >
          {t('agents.guardrailsCreateRule')}
        </Button>,
      ]}
    >
      <Card styles={{ body: { paddingTop: 8 } }}>
        <Tabs
          activeKey={activeTab}
          onChange={setActiveTab}
          items={[
            {
              key: 'rules',
              label: `${t('agents.guardrailsTabRules')} (${rulesQuery.data?.length ?? 0})`,
              children: (
                <Table<AgentGuardrailRuleDto>
                  rowKey="id"
                  loading={rulesQuery.isLoading}
                  columns={ruleColumns}
                  dataSource={rulesQuery.data ?? []}
                  pagination={false}
                />
              ),
            },
            {
              key: 'simulator',
              label: t('agents.guardrailsTabSimulator'),
              children: (
                <Space orientation="vertical" style={{ width: '100%' }} size={16}>
                  <Form
                    form={simForm}
                    layout="vertical"
                    initialValues={{
                      phase: 'PreToolCall',
                      agentSlug: 'ops-troubleshooter',
                      toolName: 'evict_cache_region',
                      argumentsJson: '{"region":"auth"}',
                      text: '',
                    }}
                  >
                    <Row gutter={12}>
                      <Col xs={24} md={8}>
                        <Form.Item name="phase" label={t('agents.guardrailsFieldPhase')} rules={[{ required: true }]}>
                          <Select options={phaseOptions} />
                        </Form.Item>
                      </Col>
                      <Col xs={24} md={8}>
                        <Form.Item name="agentSlug" label={t('agents.guardrailsFieldTargetAgent')}>
                          <AutoComplete
                            allowClear
                            options={agentSlugOptions}
                            filterOption={(inputValue, option) =>
                              String(option?.label ?? option?.value ?? '')
                                .toLowerCase()
                                .includes(inputValue.toLowerCase())
                            }
                            placeholder={t('agents.guardrailsAgentSlugPlaceholder')}
                          />
                        </Form.Item>
                      </Col>
                      <Col xs={24} md={8}>
                        <Form.Item name="toolName" label={t('agents.guardrailsFieldToolPattern')}>
                          <AutoComplete
                            allowClear
                            options={toolPatternOptions}
                            filterOption={(inputValue, option) =>
                              String(option?.value ?? '')
                                .toLowerCase()
                                .includes(inputValue.toLowerCase())
                            }
                            placeholder={t('agents.guardrailsToolPatternPlaceholder')}
                          />
                        </Form.Item>
                      </Col>
                    </Row>
                    <Row gutter={12}>
                      <Col xs={24} md={12}>
                        <Form.Item name="argumentsJson" label={t('agents.guardrailsSimArgsLabel')}>
                          <Input.TextArea rows={3} placeholder={t('agents.guardrailsSimArgsPlaceholder')} />
                        </Form.Item>
                      </Col>
                      <Col xs={24} md={12}>
                        <Form.Item name="text" label={t('agents.guardrailsSimTextLabel')}>
                          <Input.TextArea rows={3} placeholder={t('agents.guardrailsSimTextPlaceholder')} />
                        </Form.Item>
                      </Col>
                    </Row>
                    <Button
                      type="primary"
                      icon={<ExperimentOutlined />}
                      loading={evaluateMutation.isPending}
                      data-testid="guardrail-sim-run-btn"
                      onClick={() => void handleRunSimulator()}
                    >
                      {t('agents.guardrailsSimRunBtn')}
                    </Button>
                  </Form>

                  {simResult ? (
                    <Alert
                      data-testid="guardrail-sim-result"
                      showIcon
                      type={
                        !simResult.matched
                          ? 'info'
                          : simResult.verdict === 'Deny'
                            ? 'error'
                            : simResult.verdict === 'AutoApprove'
                              ? 'success'
                              : 'warning'
                      }
                      title={
                        simResult.matched
                          ? t('agents.guardrailsSimMatched', {
                              rule: simResult.matchedRuleName ?? '-',
                              verdict: simResult.verdict ?? '-',
                              mode: simResult.enforcementMode ?? '-',
                            })
                          : t('agents.guardrailsSimUnmatched')
                      }
                      description={
                        simResult.matchedDetail || simResult.message ? (
                          <Space orientation="vertical" size={2}>
                            {simResult.matchedDetail ? (
                              <Typography.Text style={{ fontSize: 12.5 }}>
                                {simResult.matchedDetail}
                              </Typography.Text>
                            ) : null}
                            {simResult.message ? (
                              <Typography.Text type="secondary" style={{ fontSize: 12 }}>
                                {simResult.message}
                              </Typography.Text>
                            ) : null}
                          </Space>
                        ) : null
                      }
                    />
                  ) : null}
                </Space>
              ),
            },
            {
              key: 'logs',
              label: `${t('agents.guardrailsTabLogs')} (${logsQuery.data?.length ?? 0})`,
              children: (
                <Space orientation="vertical" style={{ width: '100%' }} size={12}>
                  <Space wrap>
                    <Select
                      allowClear
                      value={logPhaseFilter}
                      onChange={setLogPhaseFilter}
                      options={phaseOptions}
                      placeholder={t('agents.guardrailsFieldPhase')}
                      style={{ width: 220 }}
                    />
                    <Select
                      allowClear
                      value={logVerdictFilter}
                      onChange={setLogVerdictFilter}
                      options={[
                        { label: t('agents.guardrailsVerdictAutoApprove'), value: 'AutoApprove' },
                        { label: t('agents.guardrailsVerdictRequireApproval'), value: 'RequireApproval' },
                        { label: t('agents.guardrailsVerdictDeny'), value: 'Deny' },
                        { label: t('agents.guardrailsVerdictRedact'), value: 'Redact' },
                      ]}
                      placeholder={t('agents.guardrailsFieldVerdict')}
                      style={{ width: 240 }}
                    />
                  </Space>
                  <Table<AgentGuardrailLogDto>
                    rowKey="id"
                    loading={logsQuery.isLoading}
                    columns={logColumns}
                    dataSource={logsQuery.data ?? []}
                    pagination={{ pageSize: 15, hideOnSinglePage: true }}
                  />
                </Space>
              ),
            },
          ]}
        />
      </Card>

      <Modal
        open={ruleModalOpen}
        destroyOnHidden
        title={
          editingRule
            ? t('agents.guardrailsEditRule')
            : t('agents.guardrailsCreateRule')
        }
        confirmLoading={saveRuleMutation.isPending}
        onCancel={() => setRuleModalOpen(false)}
        onOk={() => void handleSaveRule()}
        width={700}
      >
        <Form
          form={ruleForm}
          layout="vertical"
          onValuesChange={(changed) => {
            if (changed.phase) {
              const nextPhase = changed.phase as AgentGuardrailPhase;
              setModalPhase(nextPhase);
              const currVerdict = ruleForm.getFieldValue('verdict') as AgentGuardrailVerdict;
              if (
                nextPhase !== 'PreToolCall'
                && (currVerdict === 'AutoApprove' || currVerdict === 'RequireApproval')
              ) {
                ruleForm.setFieldValue('verdict', 'Deny');
              }
            }
          }}
        >
          <Row gutter={12}>
            <Col span={16}>
              <Form.Item name="name" label={t('agents.guardrailsFieldName')} rules={[{ required: true }]}>
                <Input />
              </Form.Item>
            </Col>
            <Col span={8}>
              <Form.Item name="priority" label={t('agents.guardrailsFieldPriority')}>
                <InputNumber min={1} max={10000} style={{ width: '100%' }} />
              </Form.Item>
            </Col>
          </Row>
          <Form.Item name="description" label={t('agents.guardrailsFieldDesc')}>
            <Input.TextArea rows={2} />
          </Form.Item>
          <Row gutter={12}>
            <Col span={8}>
              <Form.Item name="phase" label={t('agents.guardrailsFieldPhase')} rules={[{ required: true }]}>
                <Select options={phaseOptions} />
              </Form.Item>
            </Col>
            <Col span={8}>
              <Form.Item name="verdict" label={t('agents.guardrailsFieldVerdict')} rules={[{ required: true }]}>
                <Select options={verdictOptions} />
              </Form.Item>
            </Col>
            <Col span={8}>
              <Form.Item name="enforcementMode" label={t('agents.guardrailsFieldEnforcement')} rules={[{ required: true }]}>
                <Select
                  options={[
                    { label: t('agents.guardrailsModeEnforce'), value: 'Enforce' },
                    { label: t('agents.guardrailsModeAuditOnly'), value: 'AuditOnly' },
                  ]}
                />
              </Form.Item>
            </Col>
          </Row>
          <Row gutter={12}>
            <Col span={12}>
              <Form.Item name="targetAgentSlug" label={t('agents.guardrailsFieldTargetAgent')}>
                <AutoComplete
                  allowClear
                  options={agentSlugOptions}
                  filterOption={(inputValue, option) =>
                    String(option?.label ?? option?.value ?? '')
                      .toLowerCase()
                      .includes(inputValue.toLowerCase())
                  }
                  placeholder={t('agents.guardrailsAgentSlugPlaceholder')}
                />
              </Form.Item>
            </Col>
            <Col span={12}>
              <Form.Item name="toolNamePattern" label={t('agents.guardrailsFieldToolPattern')}>
                <AutoComplete
                  allowClear
                  options={toolPatternOptions}
                  filterOption={(inputValue, option) =>
                    String(option?.value ?? '')
                      .toLowerCase()
                      .includes(inputValue.toLowerCase())
                  }
                  placeholder={t('agents.guardrailsToolPatternPlaceholder')}
                />
              </Form.Item>
            </Col>
          </Row>
          <Row gutter={12}>
            <Col span={8}>
              <Form.Item name="matchMode" label={t('agents.guardrailsFieldMatchMode')}>
                <Select
                  options={[
                    { label: t('agents.guardrailsMatchAll'), value: 'all' },
                    { label: t('agents.guardrailsMatchAny'), value: 'any' },
                  ]}
                />
              </Form.Item>
            </Col>
            <Col span={16}>
              <Form.Item name="textRegex" label={t('agents.guardrailsFieldRegex')}>
                <Input placeholder={t('agents.guardrailsRegexPlaceholder')} />
              </Form.Item>
            </Col>
          </Row>
          <Form.Item name="keywords" label={t('agents.guardrailsFieldKeywords')}>
            <Select mode="tags" tokenSeparators={[',']} />
          </Form.Item>

          <div style={{ marginBottom: 14 }}>
            <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', marginBottom: 8 }}>
              <Typography.Text style={{ fontSize: 13 }}>
                {t('agents.guardrailsFieldAssertions')}
              </Typography.Text>
              <Button
                size="small"
                icon={<PlusOutlined />}
                onClick={() =>
                  setAssertions((prev) => [...prev, { path: '', operator: '==', value: '' }])
                }
              >
                {t('agents.guardrailsAddAssertion')}
              </Button>
            </div>
            <Space orientation="vertical" style={{ width: '100%' }} size={6}>
              {assertions.map((a, idx) => (
                <Space key={idx} style={{ width: '100%' }}>
                  <Input
                    value={a.path}
                    placeholder={t('agents.guardrailsAssertionPathPlaceholder')}
                    onChange={(e) =>
                      setAssertions((prev) =>
                        prev.map((it, i) => (i === idx ? { ...it, path: e.target.value } : it)),
                      )
                    }
                    style={{ width: 200 }}
                  />
                  <Select
                    value={a.operator}
                    options={assertionOperators}
                    onChange={(val) =>
                      setAssertions((prev) =>
                        prev.map((it, i) => (i === idx ? { ...it, operator: val } : it)),
                      )
                    }
                    style={{ width: 140 }}
                  />
                  <Input
                    value={a.value ?? ''}
                    placeholder={t('agents.guardrailsAssertionValuePlaceholder')}
                    onChange={(e) =>
                      setAssertions((prev) =>
                        prev.map((it, i) => (i === idx ? { ...it, value: e.target.value } : it)),
                      )
                    }
                    style={{ width: 210 }}
                  />
                  <Button
                    size="small"
                    type="text"
                    danger
                    icon={<DeleteOutlined />}
                    onClick={() => setAssertions((prev) => prev.filter((_, i) => i !== idx))}
                  />
                </Space>
              ))}
            </Space>
          </div>

          <Row gutter={12}>
            <Col span={18}>
              <Form.Item name="messageTemplate" label={t('agents.guardrailsFieldMessage')}>
                <Input />
              </Form.Item>
            </Col>
            <Col span={6}>
              <Form.Item name="isEnabled" label={t('common.status')} valuePropName="checked">
                <Switch />
              </Form.Item>
            </Col>
          </Row>
        </Form>
      </Modal>
    </PageContainer>
  );
};

export default AgentGuardrailsPage;
