import React, { useMemo, useState } from 'react';
import {
  Alert,
  App as AntdApp,
  AutoComplete,
  Button,
  Card,
  Divider,
  Drawer,
  Form,
  Input,
  InputNumber,
  Select,
  Space,
  Switch,
  Tag,
  Typography,
} from 'antd';
import {
  ArrowDownOutlined,
  ArrowUpOutlined,
  DeleteOutlined,
  PlusOutlined,
} from '@ant-design/icons';
import { useMutation, useQuery } from '@tanstack/react-query';
import { ApiError } from '@/api/client';
import { useI18n } from '@/shared/i18n';
import { agentsApi } from '../api';
import { agentsKeys } from '../api/queryKeys';
import type {
  AgentCatalogItemDto,
  AgentProviderOptionDto,
  AgentWorkflowDetailDto,
  AgentWorkflowEdgeDto,
  AgentWorkflowNodeDto,
  AgentWorkflowPattern,
  CreateAgentWorkflowInput,
  UpdateAgentWorkflowInput,
} from '../types';
import { WorkflowGraphCanvas } from './WorkflowGraphCanvas';

export interface AgentWorkflowFormDrawerProps {
  open: boolean;
  editingWorkflow: AgentWorkflowDetailDto | null;
  agents: AgentCatalogItemDto[];
  providers?: AgentProviderOptionDto[];
  onClose: () => void;
  onSaved: (saved: AgentWorkflowDetailDto) => void;
}

interface FormValues {
  slug: string;
  displayName: string;
  description: string;
  pattern: AgentWorkflowPattern;
  maxIterations: number;
  requirePlanSignoff: boolean;
  maxStalls: number;
  publishAsAgent: boolean;
  requiredPermission?: string | null;
  sortOrder: number;
  isEnabled: boolean;
}

function buildDefaultNodes(
  agents: AgentCatalogItemDto[],
  defaultNode1Name: string,
  defaultNode2Name: string,
): AgentWorkflowNodeDto[] {
  const firstSlug = agents[0]?.name ?? 'ops-troubleshooter';
  const secondSlug = agents[1]?.name ?? firstSlug;
  return [
    {
      nodeId: 'stage_1',
      agentSlug: firstSlug,
      displayName: defaultNode1Name,
      instructionOverride: null,
      requireApprovalBefore: false,
      approvalPrompt: null,
    },
    {
      nodeId: 'stage_2',
      agentSlug: secondSlug,
      displayName: defaultNode2Name,
      instructionOverride: null,
      requireApprovalBefore: false,
      approvalPrompt: null,
    },
  ];
}

export const AgentWorkflowFormDrawer: React.FC<AgentWorkflowFormDrawerProps> = ({
  open,
  editingWorkflow,
  agents,
  providers = [],
  onClose,
  onSaved,
}) => {
  const { t } = useI18n();
  const { message } = AntdApp.useApp();
  const [form] = Form.useForm<FormValues>();
  const isEditing = Boolean(editingWorkflow);

  const [pattern, setPattern] = useState<AgentWorkflowPattern>(
    (editingWorkflow?.pattern as AgentWorkflowPattern) ?? 'Sequential',
  );
  const [requirePlanSignoff, setRequirePlanSignoff] = useState<boolean>(
    Boolean(editingWorkflow?.graph.requirePlanSignoff),
  );
  const [nodes, setNodes] = useState<AgentWorkflowNodeDto[]>(() =>
    editingWorkflow?.graph.nodes?.length
      ? editingWorkflow.graph.nodes.map((n) => ({ ...n }))
      : buildDefaultNodes(
          agents,
          t('agents.workflowsDefaultNode1'),
          t('agents.workflowsDefaultNode2'),
        ),
  );
  const [edges, setEdges] = useState<AgentWorkflowEdgeDto[]>(() =>
    editingWorkflow?.graph.edges?.length
      ? editingWorkflow.graph.edges.map((e) => ({ ...e }))
      : [],
  );

  const toolingCatalogQuery = useQuery({
    queryKey: agentsKeys.toolingCatalog,
    queryFn: ({ signal }) => agentsApi.getToolingCatalog(signal).catch(() => null),
    enabled: open,
    retry: false,
  });

  const permissionOptions = useMemo(() => {
    const codes = new Set<string>();
    for (const perm of toolingCatalogQuery.data?.permissions ?? []) {
      if (perm.code) codes.add(perm.code);
    }
    for (const agent of agents) {
      for (const tool of agent.availableTools ?? []) {
        if (tool.requiredPermission) codes.add(tool.requiredPermission);
      }
    }
    return Array.from(codes)
      .sort()
      .map((code) => ({ value: code, label: code }));
  }, [agents, toolingCatalogQuery.data?.permissions]);

  const initialValues = useMemo<FormValues>(
    () => ({
      slug: editingWorkflow?.slug ?? '',
      displayName: editingWorkflow?.displayName ?? '',
      description: editingWorkflow?.description ?? '',
      pattern: (editingWorkflow?.pattern as AgentWorkflowPattern) ?? 'Sequential',
      maxIterations: editingWorkflow?.graph.maxIterations ?? 6,
      requirePlanSignoff: Boolean(editingWorkflow?.graph.requirePlanSignoff),
      maxStalls: editingWorkflow?.graph.maxStalls ?? 3,
      publishAsAgent: Boolean(editingWorkflow?.publishAsAgent),
      requiredPermission: editingWorkflow?.requiredPermission ?? '',
      sortOrder: editingWorkflow?.sortOrder ?? 100,
      isEnabled: editingWorkflow?.isEnabled ?? true,
    }),
    [editingWorkflow],
  );

  const saveMutation = useMutation({
    mutationFn: async (values: FormValues) => {
      const graph = {
        nodes: nodes.map((n) => ({
          nodeId: n.nodeId.trim(),
          agentSlug: n.agentSlug,
          displayName: n.displayName.trim() || n.nodeId.trim(),
          instructionOverride: n.instructionOverride?.trim() || null,
          requireApprovalBefore: pattern === 'Sequential' && Boolean(n.requireApprovalBefore),
          approvalPrompt:
            pattern === 'Sequential' && n.requireApprovalBefore
              ? n.approvalPrompt?.trim() || null
              : null,
          providerId: n.providerId || null,
          model: n.model?.trim() || null,
          reasoningEffort: n.reasoningEffort?.trim() || null,
        })),
        edges:
          pattern === 'Handoff'
            ? edges
                .filter((e) => e.fromNodeId && e.toNodeId && e.fromNodeId !== e.toNodeId)
                .map((e) => ({
                  fromNodeId: e.fromNodeId,
                  toNodeId: e.toNodeId,
                  conditionLabel: e.conditionLabel?.trim() || null,
                }))
            : [],
        maxIterations: values.maxIterations ?? 6,
        requirePlanSignoff: pattern === 'Magentic' && Boolean(values.requirePlanSignoff),
        maxStalls: pattern === 'Magentic' ? (values.maxStalls ?? 3) : 3,
      };

      if (editingWorkflow) {
        const payload: UpdateAgentWorkflowInput = {
          displayName: values.displayName.trim(),
          description: values.description.trim(),
          pattern: values.pattern,
          graph,
          requiredPermission: values.requiredPermission?.trim() || null,
          isEnabled: values.isEnabled,
          sortOrder: values.sortOrder ?? 0,
          publishAsAgent: Boolean(values.publishAsAgent),
          rowVersion: editingWorkflow.rowVersion,
        };
        return agentsApi.updateWorkflow(editingWorkflow.id, payload);
      }

      const payload: CreateAgentWorkflowInput = {
        slug: values.slug.trim().toLowerCase(),
        displayName: values.displayName.trim(),
        description: values.description.trim(),
        pattern: values.pattern,
        graph,
        requiredPermission: values.requiredPermission?.trim() || null,
        isEnabled: values.isEnabled,
        sortOrder: values.sortOrder ?? 0,
        publishAsAgent: Boolean(values.publishAsAgent),
      };
      return agentsApi.createWorkflow(payload);
    },
    onSuccess: (saved) => {
      message.success(t('agents.workflowsSaveSuccess'));
      onSaved(saved);
    },
    onError: (err) => {
      message.error(err instanceof ApiError ? err.localizedMessage : t('agents.loadError'));
    },
  });

  const handleAddNode = () => {
    if (pattern === 'WriterCritic' && nodes.length >= 3) return;
    const nextIdx = nodes.length + 1;
    const defaultSlug = agents[0]?.name ?? 'ops-troubleshooter';
    setNodes((prev) => [
      ...prev,
      {
        nodeId: `stage_${nextIdx}`,
        agentSlug: defaultSlug,
        displayName: t('agents.workflowsDefaultNodeN', { index: nextIdx }),
        instructionOverride: null,
        requireApprovalBefore: false,
        approvalPrompt: null,
      },
    ]);
  };

  const resolveNodeRoleBadge = (index: number): { label: string; color: string } | null => {
    if (pattern === 'Magentic') {
      return index === 0
        ? { label: t('agents.workflowsRoleMagenticManager'), color: 'magenta' }
        : { label: t('agents.workflowsRoleMagenticSpecialist'), color: 'blue' };
    }
    if (pattern === 'WriterCritic') {
      if (index === 0) return { label: t('agents.workflowsRoleWriter'), color: 'blue' };
      if (index === 1) return { label: t('agents.workflowsRoleCritic'), color: 'gold' };
      return { label: t('agents.workflowsRoleSummary'), color: 'green' };
    }
    if (pattern === 'Handoff') {
      return index === 0
        ? { label: t('agents.workflowsRoleHandoffTriage'), color: 'purple' }
        : { label: t('agents.workflowsRoleHandoffTarget'), color: 'cyan' };
    }
    return null;
  };

  const patternRoleHint =
    pattern === 'Magentic'
      ? t('agents.workflowsPatternRoleHintMagentic')
      : pattern === 'WriterCritic'
        ? t('agents.workflowsPatternRoleHintWriterCritic')
        : pattern === 'Handoff'
          ? t('agents.workflowsPatternRoleHintHandoff')
          : null;

  const handleUpdateNode = (index: number, patch: Partial<AgentWorkflowNodeDto>) => {
    setNodes((prev) => prev.map((item, i) => (i === index ? { ...item, ...patch } : item)));
  };

  const handleMoveNode = (index: number, delta: -1 | 1) => {
    setNodes((prev) => {
      const target = index + delta;
      if (target < 0 || target >= prev.length) return prev;
      const copy = [...prev];
      const [moved] = copy.splice(index, 1);
      copy.splice(target, 0, moved!);
      return copy;
    });
  };

  const handleRemoveNode = (index: number) => {
    setNodes((prev) => prev.filter((_, i) => i !== index));
  };

  const handleAddEdge = () => {
    const fromNodeId = nodes[0]?.nodeId ?? '';
    const toNodeId = nodes[1]?.nodeId ?? nodes[0]?.nodeId ?? '';
    setEdges((prev) => [...prev, { fromNodeId, toNodeId, conditionLabel: '' }]);
  };

  const handleSubmit = async () => {
    const values = await form.validateFields();
    if (nodes.length === 0) {
      message.warning(t('agents.workflowsNodesTitle'));
      return;
    }
    saveMutation.mutate(values);
  };

  const previewGraph = useMemo(
    () => ({
      nodes,
      edges: pattern === 'Handoff' ? edges : [],
      maxIterations: 6,
      requirePlanSignoff: pattern === 'Magentic' && requirePlanSignoff,
    }),
    [edges, nodes, pattern, requirePlanSignoff],
  );

  const providerModelOptions = useMemo(
    () =>
      providers.flatMap((p) =>
        p.models.map((m) => ({
          label: `${p.name} · ${m}`,
          value: `${p.id}::${m}`,
        })),
      ),
    [providers],
  );

  const effortOptions = useMemo(
    () => [
      { label: t('agents.reasoningEffort.low'), value: 'low' },
      { label: t('agents.reasoningEffort.medium'), value: 'medium' },
      { label: t('agents.reasoningEffort.high'), value: 'high' },
    ],
    [t],
  );

  const agentOptions = useMemo(
    () =>
      agents.map((a) => ({
        label: `${a.displayName} (${a.name})`,
        value: a.name,
      })),
    [agents],
  );

  const nodeOptions = useMemo(
    () => nodes.map((n) => ({ label: `${n.displayName} (${n.nodeId})`, value: n.nodeId })),
    [nodes],
  );

  return (
    <Drawer
      open={open}
      onClose={onClose}
      size={720}
      destroyOnHidden
      title={isEditing ? t('agents.workflowsFormEditTitle') : t('agents.workflowsFormCreateTitle')}
      extra={
        <Space>
          <Button onClick={onClose}>{t('common.cancel')}</Button>
          <Button
            type="primary"
            loading={saveMutation.isPending}
            data-testid="workflow-save-btn"
            onClick={() => void handleSubmit()}
          >
            {t('common.save')}
          </Button>
        </Space>
      }
    >
      <Form
        form={form}
        layout="vertical"
        initialValues={initialValues}
        onValuesChange={(changed) => {
          if (changed.pattern) {
            setPattern(changed.pattern as AgentWorkflowPattern);
          }
          if (typeof changed.requirePlanSignoff === 'boolean') {
            setRequirePlanSignoff(changed.requirePlanSignoff);
          }
        }}
      >
        <Space style={{ width: '100%' }} size={12} align="start">
          <Form.Item
            name="slug"
            label={t('agents.workflowsFieldSlug')}
            rules={[{ required: true }]}
            style={{ flex: 1 }}
          >
            <Input
              disabled={isEditing}
              placeholder={t('agents.workflowsFieldSlugPlaceholder')}
            />
          </Form.Item>
          <Form.Item
            name="displayName"
            label={t('agents.workflowsFieldDisplayName')}
            rules={[{ required: true }]}
            style={{ flex: 1 }}
          >
            <Input />
          </Form.Item>
        </Space>

        <Form.Item
          name="description"
          label={t('agents.workflowsFieldDescription')}
          rules={[{ required: true }]}
        >
          <Input.TextArea rows={2} />
        </Form.Item>

        <Space style={{ width: '100%' }} size={12} align="start">
          <Form.Item
            name="pattern"
            label={t('agents.workflowsFieldPattern')}
            rules={[{ required: true }]}
            style={{ flex: 1.5 }}
          >
            <Select
              options={[
                { label: t('agents.workflowsPatternSequential'), value: 'Sequential' },
                { label: t('agents.workflowsPatternConcurrent'), value: 'Concurrent' },
                { label: t('agents.workflowsPatternHandoff'), value: 'Handoff' },
                { label: t('agents.workflowsPatternGroupChat'), value: 'GroupChat' },
                { label: t('agents.workflowsPatternMagentic'), value: 'Magentic' },
                { label: t('agents.workflowsPatternWriterCritic'), value: 'WriterCritic' },
              ]}
            />
          </Form.Item>
          <Form.Item
            name="maxIterations"
            label={t('agents.workflowsFieldMaxIterations')}
            style={{ width: 130 }}
          >
            <InputNumber min={1} max={20} style={{ width: '100%' }} />
          </Form.Item>
          <Form.Item
            name="sortOrder"
            label={t('agents.workflowsFieldSortOrder')}
            style={{ width: 110 }}
          >
            <InputNumber min={0} max={9999} style={{ width: '100%' }} />
          </Form.Item>
          <Form.Item
            name="isEnabled"
            label={t('agents.workflowsFieldEnabled')}
            valuePropName="checked"
          >
            <Switch />
          </Form.Item>
        </Space>

        <Space style={{ width: '100%' }} size={16} align="start" wrap>
          <Form.Item
            name="requiredPermission"
            label={t('agents.workflowsFieldPermission')}
            style={{ flex: 1, minWidth: 220 }}
          >
            <AutoComplete
              allowClear
              options={permissionOptions}
              filterOption={(inputValue, option) =>
                String(option?.value ?? '').toLowerCase().includes(inputValue.toLowerCase())
              }
              placeholder={t('agents.workflowsFieldPermissionPlaceholder')}
            />
          </Form.Item>
          <Form.Item
            name="publishAsAgent"
            label={t('agents.workflowsFieldPublishAsAgent')}
            valuePropName="checked"
          >
            <Switch />
          </Form.Item>
        </Space>

        {pattern === 'Magentic' ? (
          <Space style={{ width: '100%' }} size={16} align="start" wrap>
            <Form.Item
              name="requirePlanSignoff"
              label={t('agents.workflowsFieldRequirePlanSignoff')}
              valuePropName="checked"
            >
              <Switch />
            </Form.Item>
            <Form.Item
              name="maxStalls"
              label={t('agents.workflowsFieldMaxStalls')}
              style={{ width: 180 }}
            >
              <InputNumber min={1} max={10} style={{ width: '100%' }} />
            </Form.Item>
          </Space>
        ) : null}
      </Form>

      <Divider style={{ margin: '12px 0' }} />

      <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', marginBottom: 10 }}>
        <Typography.Text strong>{t('agents.workflowsNodesTitle')}</Typography.Text>
        <Button
          size="small"
          icon={<PlusOutlined />}
          disabled={pattern === 'WriterCritic' && nodes.length >= 3}
          onClick={handleAddNode}
          data-testid="workflow-add-node-btn"
        >
          {t('agents.workflowsAddNodeBtn')}
        </Button>
      </div>

      {patternRoleHint ? (
        <Alert
          type="info"
          showIcon
          title={patternRoleHint}
          style={{ marginBottom: 10 }}
        />
      ) : null}

      <Space orientation="vertical" style={{ width: '100%' }} size={10}>
        {nodes.map((node, index) => {
          const roleBadge = resolveNodeRoleBadge(index);
          return (
            <Card
              key={`${index}-${node.nodeId}`}
              size="small"
              title={
                <Space size={6} wrap>
                  <span>{`#${index + 1} · ${node.displayName || node.nodeId}`}</span>
                  {roleBadge ? <Tag color={roleBadge.color}>{roleBadge.label}</Tag> : null}
                </Space>
              }
            extra={
              <Space size={4}>
                <Button
                  size="small"
                  type="text"
                  icon={<ArrowUpOutlined />}
                  disabled={index === 0}
                  onClick={() => handleMoveNode(index, -1)}
                />
                <Button
                  size="small"
                  type="text"
                  icon={<ArrowDownOutlined />}
                  disabled={index === nodes.length - 1}
                  onClick={() => handleMoveNode(index, 1)}
                />
                <Button
                  size="small"
                  type="text"
                  danger
                  icon={<DeleteOutlined />}
                  disabled={nodes.length <= 1}
                  onClick={() => handleRemoveNode(index)}
                />
              </Space>
            }
          >
            <Space style={{ width: '100%', marginBottom: 8 }} size={8}>
              <Input
                value={node.nodeId}
                addonBefore={t('agents.workflowsNodeIdLabel')}
                onChange={(e) => handleUpdateNode(index, { nodeId: e.target.value })}
                style={{ width: 200 }}
              />
              <Input
                value={node.displayName}
                addonBefore={t('agents.workflowsNodeDisplayNameLabel')}
                onChange={(e) => handleUpdateNode(index, { displayName: e.target.value })}
                style={{ flex: 1 }}
              />
            </Space>
            <Space style={{ width: '100%', marginBottom: 8 }} size={8}>
              <Select
                value={node.agentSlug}
                options={agentOptions}
                onChange={(val) => handleUpdateNode(index, { agentSlug: val })}
                style={{ minWidth: 260 }}
                placeholder={t('agents.workflowsNodeAgentLabel')}
              />
              {pattern === 'Sequential' ? (
                <Space size={6}>
                  <Switch
                    size="small"
                    checked={Boolean(node.requireApprovalBefore)}
                    onChange={(checked) => handleUpdateNode(index, { requireApprovalBefore: checked })}
                  />
                  <Typography.Text style={{ fontSize: 12 }}>
                    {t('agents.workflowsNodeApprovalGate')}
                  </Typography.Text>
                </Space>
              ) : null}
            </Space>
            {pattern === 'Sequential' && node.requireApprovalBefore ? (
              <Input
                value={node.approvalPrompt ?? ''}
                placeholder={t('agents.workflowsNodeApprovalPrompt')}
                onChange={(e) => handleUpdateNode(index, { approvalPrompt: e.target.value })}
                style={{ marginBottom: 8 }}
              />
            ) : null}
            {providerModelOptions.length > 0 ? (
              <Space style={{ width: '100%', marginBottom: 8 }} size={8} wrap>
                <Select
                  allowClear
                  value={node.providerId && node.model ? `${node.providerId}::${node.model}` : undefined}
                  options={providerModelOptions}
                  placeholder={t('agents.workflowsNodeModelOverrideLabel')}
                  onChange={(val?: string) => {
                    if (!val) {
                      handleUpdateNode(index, { providerId: null, model: null });
                      return;
                    }
                    const sep = val.indexOf('::');
                    if (sep > 0) {
                      handleUpdateNode(index, {
                        providerId: val.slice(0, sep),
                        model: val.slice(sep + 2),
                      });
                    }
                  }}
                  style={{ minWidth: 280 }}
                />
                <Select
                  allowClear
                  value={node.reasoningEffort ?? undefined}
                  options={effortOptions}
                  placeholder={t('agents.workflowsNodeEffortOverrideLabel')}
                  onChange={(val?: string) => handleUpdateNode(index, { reasoningEffort: val ?? null })}
                  style={{ width: 170 }}
                />
              </Space>
            ) : null}
            <Input.TextArea
              rows={2}
              value={node.instructionOverride ?? ''}
              placeholder={t('agents.workflowsNodeInstructionLabel')}
              onChange={(e) => handleUpdateNode(index, { instructionOverride: e.target.value })}
            />
          </Card>
          );
        })}
      </Space>

      {pattern === 'Handoff' ? (
        <>
          <Divider style={{ margin: '14px 0' }} />
          <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', marginBottom: 8 }}>
            <Typography.Text strong>{t('agents.workflowsEdgesTitle')}</Typography.Text>
            <Button size="small" icon={<PlusOutlined />} onClick={handleAddEdge}>
              {t('agents.workflowsAddEdgeBtn')}
            </Button>
          </div>
          <Space orientation="vertical" style={{ width: '100%' }} size={8}>
            {edges.map((edge, idx) => (
              <Space key={idx} style={{ width: '100%' }}>
                <Select
                  value={edge.fromNodeId}
                  options={nodeOptions}
                  placeholder={t('agents.workflowsEdgeFrom')}
                  onChange={(val) =>
                    setEdges((prev) => prev.map((it, i) => (i === idx ? { ...it, fromNodeId: val } : it)))
                  }
                  style={{ width: 190 }}
                />
                <span>→</span>
                <Select
                  value={edge.toNodeId}
                  options={nodeOptions}
                  placeholder={t('agents.workflowsEdgeTo')}
                  onChange={(val) =>
                    setEdges((prev) => prev.map((it, i) => (i === idx ? { ...it, toNodeId: val } : it)))
                  }
                  style={{ width: 190 }}
                />
                <Input
                  value={edge.conditionLabel ?? ''}
                  placeholder={t('agents.workflowsEdgeCondition')}
                  onChange={(e) =>
                    setEdges((prev) =>
                      prev.map((it, i) => (i === idx ? { ...it, conditionLabel: e.target.value } : it)),
                    )
                  }
                  style={{ flex: 1 }}
                />
                <Button
                  size="small"
                  type="text"
                  danger
                  icon={<DeleteOutlined />}
                  onClick={() => setEdges((prev) => prev.filter((_, i) => i !== idx))}
                />
              </Space>
            ))}
          </Space>
        </>
      ) : null}

      <Divider style={{ margin: '14px 0' }} />
      <Typography.Text strong style={{ display: 'block', marginBottom: 8 }}>
        {t('agents.workflowsGraphPreview')}
      </Typography.Text>
      <WorkflowGraphCanvas pattern={pattern} graph={previewGraph} compact />
    </Drawer>
  );
};
