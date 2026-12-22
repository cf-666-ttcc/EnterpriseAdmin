import React, { useMemo, useState } from 'react';
import { PageContainer } from '@ant-design/pro-components/layout';
import {
  Alert,
  App as AntdApp,
  AutoComplete,
  Button,
  Card,
  Checkbox,
  Col,
  Empty,
  Form,
  Input,
  InputNumber,
  Modal,
  Popconfirm,
  Popover,
  Row,
  Select,
  Space,
  Switch,
  Table,
  Tag,
  Typography,
} from 'antd';
import type { ColumnsType } from 'antd/es/table';
import {
  CheckCircleOutlined,
  ClusterOutlined,
  DeleteOutlined,
  EditOutlined,
  KeyOutlined,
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
  AgentMcpAuthType,
  AgentMcpServerDto,
  AgentMcpTransportType,
  CreateAgentMcpServerInput,
  UpdateAgentMcpServerInput,
} from '../types';

interface McpServerFormValues {
  name: string;
  slug: string;
  description?: string;
  transportType: AgentMcpTransportType;
  endpoint: string;
  authType: AgentMcpAuthType;
  authHeaderName?: string;
  authSecret?: string;
  clearAuthSecret?: boolean;
  allowedTools: string[];
  readOnlyTools: string[];
  requireApprovalForAllTools: boolean;
  requiredPermission?: string;
  timeoutSeconds: number;
  sortOrder: number;
  isEnabled: boolean;
}

const SLUG_REGEX = /^[a-z0-9][a-z0-9_-]{1,47}$/;

export const AgentMcpServersPage: React.FC = () => {
  const { message } = AntdApp.useApp();
  const { t } = useI18n();
  const { formatDateTime } = useDisplayFormat();
  const qc = useQueryClient();
  const [form] = Form.useForm<McpServerFormValues>();

  const [modalOpen, setModalOpen] = useState(false);
  const [editing, setEditing] = useState<AgentMcpServerDto | null>(null);
  const [testingId, setTestingId] = useState<string | null>(null);

  const serversQuery = useQuery({
    queryKey: agentsKeys.mcpServers,
    queryFn: ({ signal }) => agentsApi.listMcpServers(signal),
  });

  const toolingCatalogQuery = useQuery({
    queryKey: agentsKeys.toolingCatalog,
    queryFn: ({ signal }) => agentsApi.getToolingCatalog(signal).catch(() => null),
    enabled: modalOpen,
    retry: false,
  });

  const permissionOptions = useMemo(() => {
    const codes = new Set<string>();
    for (const perm of toolingCatalogQuery.data?.permissions ?? []) {
      if (perm.code) codes.add(perm.code);
    }
    for (const srv of serversQuery.data ?? []) {
      if (srv.requiredPermission) codes.add(srv.requiredPermission);
    }
    return Array.from(codes)
      .sort()
      .map((code) => ({ value: code, label: code }));
  }, [serversQuery.data, toolingCatalogQuery.data?.permissions]);

  const watchedAuthType = Form.useWatch('authType', form) ?? 'None';
  const watchedClearSecret = Form.useWatch('clearAuthSecret', form) ?? false;
  const watchedRequireApprovalAll = Form.useWatch('requireApprovalForAllTools', form) ?? true;

  const discoveredToolOptions = useMemo(
    () =>
      (editing?.discoveredTools ?? []).map((tool) => ({
        value: tool.rawName,
        label: tool.description ? `${tool.rawName} — ${tool.description}` : tool.rawName,
      })),
    [editing],
  );

  const invalidateMcpQueries = async () => {
    await Promise.all([
      qc.invalidateQueries({ queryKey: agentsKeys.mcpServers }),
      qc.invalidateQueries({ queryKey: agentsKeys.catalog }),
    ]);
  };

  const createMutation = useMutation({
    mutationFn: (input: CreateAgentMcpServerInput) => agentsApi.createMcpServer(input),
    onSuccess: async () => {
      message.success(t('agents.mcpCreateSuccess'));
      setModalOpen(false);
      setEditing(null);
      form.resetFields();
      await invalidateMcpQueries();
    },
    onError: (err) => {
      message.error(err instanceof ApiError ? err.localizedMessage : t('agents.loadError'));
    },
  });

  const updateMutation = useMutation({
    mutationFn: ({ id, input }: { id: string; input: UpdateAgentMcpServerInput }) =>
      agentsApi.updateMcpServer(id, input),
    onSuccess: async () => {
      message.success(t('agents.mcpUpdateSuccess'));
      setModalOpen(false);
      setEditing(null);
      form.resetFields();
      await invalidateMcpQueries();
    },
    onError: (err) => {
      message.error(err instanceof ApiError ? err.localizedMessage : t('agents.loadError'));
    },
  });

  const deleteMutation = useMutation({
    mutationFn: (id: string) => agentsApi.deleteMcpServer(id),
    onSuccess: async () => {
      message.success(t('agents.mcpDeleteSuccess'));
      await invalidateMcpQueries();
    },
    onError: (err) => {
      message.error(err instanceof ApiError ? err.localizedMessage : t('agents.loadError'));
    },
  });

  const handleTestAndSync = async (record: AgentMcpServerDto) => {
    setTestingId(record.id);
    try {
      const res = await agentsApi.testMcpServer(record.id);
      if (res.succeeded) {
        message.success(
          t('agents.mcpTestSuccess', {
            count: res.toolCount,
            ms: res.latencyMs,
          }),
        );
        await invalidateMcpQueries();
      } else {
        message.error(
          t('agents.mcpTestFailed', {
            ms: res.latencyMs,
            message: res.message,
          }),
        );
      }
    } catch (err) {
      message.error(err instanceof ApiError ? err.localizedMessage : t('agents.loadError'));
    } finally {
      setTestingId(null);
    }
  };

  const openCreateModal = () => {
    setEditing(null);
    form.resetFields();
    form.setFieldsValue({
      name: '',
      slug: '',
      description: '',
      transportType: 'StreamableHttp',
      endpoint: '',
      authType: 'None',
      authHeaderName: '',
      authSecret: '',
      clearAuthSecret: false,
      allowedTools: [],
      readOnlyTools: [],
      requireApprovalForAllTools: true,
      requiredPermission: '',
      timeoutSeconds: 30,
      sortOrder: (serversQuery.data?.length ?? 0) * 10,
      isEnabled: true,
    });
    setModalOpen(true);
  };

  const openEditModal = (record: AgentMcpServerDto) => {
    setEditing(record);
    form.resetFields();
    form.setFieldsValue({
      name: record.name,
      slug: record.slug,
      description: record.description ?? '',
      transportType: record.transportType as AgentMcpTransportType,
      endpoint: record.endpoint,
      authType: record.authType as AgentMcpAuthType,
      authHeaderName: record.authHeaderName ?? '',
      authSecret: '',
      clearAuthSecret: false,
      allowedTools: record.allowedTools,
      readOnlyTools: record.readOnlyTools,
      requireApprovalForAllTools: record.requireApprovalForAllTools,
      requiredPermission: record.requiredPermission ?? '',
      timeoutSeconds: record.timeoutSeconds,
      sortOrder: record.sortOrder,
      isEnabled: record.isEnabled,
    });
    setModalOpen(true);
  };

  const normalizeTagList = (values?: string[]): string[] =>
    (values ?? [])
      .map((item) => item.trim())
      .filter((item, idx, arr) => item.length > 0 && arr.indexOf(item) === idx);

  const handleSubmit = async () => {
    const values = await form.validateFields();
    const cleanedAllowed = normalizeTagList(values.allowedTools);
    const cleanedReadOnly = normalizeTagList(values.readOnlyTools);
    const trimmedDesc = values.description?.trim() || null;
    const trimmedHeader =
      values.authType === 'ApiKeyHeader' ? values.authHeaderName?.trim() || null : null;
    const trimmedSecret = values.authType === 'None' ? null : values.authSecret?.trim() || null;
    const trimmedPerm = values.requiredPermission?.trim() || null;

    if (editing) {
      updateMutation.mutate({
        id: editing.id,
        input: {
          name: values.name.trim(),
          slug: values.slug.trim().toLowerCase(),
          description: trimmedDesc,
          transportType: values.transportType,
          endpoint: values.endpoint.trim(),
          authType: values.authType,
          authHeaderName: trimmedHeader,
          authSecret: trimmedSecret,
          clearAuthSecret:
            values.authType === 'None' || (Boolean(values.clearAuthSecret) && !trimmedSecret),
          allowedTools: cleanedAllowed,
          readOnlyTools: cleanedReadOnly,
          requireApprovalForAllTools: values.requireApprovalForAllTools,
          requiredPermission: trimmedPerm,
          timeoutSeconds: values.timeoutSeconds ?? 30,
          isEnabled: values.isEnabled,
          sortOrder: values.sortOrder ?? 0,
          rowVersion: editing.rowVersion,
        },
      });
    } else {
      createMutation.mutate({
        name: values.name.trim(),
        slug: values.slug.trim().toLowerCase(),
        description: trimmedDesc,
        transportType: values.transportType,
        endpoint: values.endpoint.trim(),
        authType: values.authType,
        authHeaderName: trimmedHeader,
        authSecret: trimmedSecret,
        allowedTools: cleanedAllowed,
        readOnlyTools: cleanedReadOnly,
        requireApprovalForAllTools: values.requireApprovalForAllTools,
        requiredPermission: trimmedPerm,
        timeoutSeconds: values.timeoutSeconds ?? 30,
        isEnabled: values.isEnabled,
        sortOrder: values.sortOrder ?? 0,
      });
    }
  };

  const columns: ColumnsType<AgentMcpServerDto> = [
    {
      title: t('agents.mcpColName'),
      dataIndex: 'name',
      key: 'name',
      render: (_, record) => (
        <Space orientation="vertical" size={2}>
          <Typography.Text strong>{record.name}</Typography.Text>
          <Space size={4} wrap>
            <Typography.Text code style={{ fontSize: 12 }}>
              {t('agents.mcpNamespacePattern', { slug: record.slug })}
            </Typography.Text>
            <Tag>{record.transportType}</Tag>
          </Space>
        </Space>
      ),
    },
    {
      title: t('agents.mcpColEndpoint'),
      dataIndex: 'endpoint',
      key: 'endpoint',
      render: (_, record) => (
        <Typography.Text code ellipsis style={{ maxWidth: 260 }}>
          {record.endpoint}
        </Typography.Text>
      ),
    },
    {
      title: t('agents.mcpColAuth'),
      dataIndex: 'authType',
      key: 'authType',
      render: (_, record) => (
        <Space orientation="vertical" size={2}>
          <Tag>{record.authType}</Tag>
          {record.hasAuthSecret ? (
            <Tag icon={<KeyOutlined />} color="green">
              {record.authSecretMask ?? t('agents.providersKeyConfigured')}
            </Tag>
          ) : (
            <Typography.Text type="secondary" style={{ fontSize: 12 }}>
              {t('agents.mcpAuthNoSecret')}
            </Typography.Text>
          )}
        </Space>
      ),
    },
    {
      title: t('agents.mcpColPolicy'),
      key: 'policy',
      render: (_, record) => (
        <Space orientation="vertical" size={2}>
          {record.requireApprovalForAllTools ? (
            <Tag color="warning" icon={<SafetyCertificateOutlined />}>
              {t('agents.mcpApprovalAllTag')}
            </Tag>
          ) : (
            <Tag color="blue">
              {t('agents.mcpReadOnlyCountTag', { count: record.readOnlyTools.length })}
            </Tag>
          )}
          {record.requiredPermission && (
            <Typography.Text type="secondary" style={{ fontSize: 12 }}>
              {t('agents.toolPermissionLabel', { permission: record.requiredPermission })}
            </Typography.Text>
          )}
        </Space>
      ),
    },
    {
      title: t('agents.mcpColTools'),
      key: 'discoveredTools',
      render: (_, record) => {
        const countNode = (
          <Typography.Text
            strong
            style={
              record.discoveredTools.length > 0
                ? { cursor: 'pointer', textDecoration: 'underline', textUnderlineOffset: 3 }
                : undefined
            }
            data-testid={`mcp-tools-count-${record.id}`}
          >
            {t('agents.mcpToolCountLabel', { count: record.discoveredTools.length })}
          </Typography.Text>
        );
        return (
          <Space orientation="vertical" size={2}>
            {record.discoveredTools.length > 0 ? (
              <Popover
                trigger="click"
                title={t('agents.mcpDiscoveredToolsTitle')}
                content={
                  <Space
                    orientation="vertical"
                    size={6}
                    style={{ maxWidth: 380, maxHeight: 280, overflowY: 'auto' }}
                  >
                    {record.discoveredTools.map((tool) => {
                      const isReadOnly =
                        !record.requireApprovalForAllTools
                        && record.readOnlyTools.includes(tool.rawName);
                      return (
                        <div key={tool.namespacedName}>
                          <Space size={6} wrap>
                            <Typography.Text code style={{ fontSize: 12 }}>
                              {tool.namespacedName}
                            </Typography.Text>
                            <Tag color={isReadOnly ? 'success' : 'warning'} style={{ margin: 0 }}>
                              {isReadOnly
                                ? t('agents.toolReadOnlyTag')
                                : t('agents.toolRequiresApprovalTag')}
                            </Tag>
                          </Space>
                          {tool.description ? (
                            <div>
                              <Typography.Text type="secondary" style={{ fontSize: 12 }}>
                                {tool.description}
                              </Typography.Text>
                            </div>
                          ) : null}
                        </div>
                      );
                    })}
                  </Space>
                }
              >
                {countNode}
              </Popover>
            ) : (
              countNode
            )}
            <Typography.Text type="secondary" style={{ fontSize: 12 }}>
              {record.lastSyncedAtUtc
                ? t('agents.mcpLastSyncedAt', { time: formatDateTime(record.lastSyncedAtUtc) })
                : t('agents.mcpNeverSynced')}
            </Typography.Text>
          </Space>
        );
      },
    },
    {
      title: t('agents.providersColStatus'),
      dataIndex: 'isEnabled',
      key: 'isEnabled',
      render: (enabled: boolean) =>
        enabled ? (
          <Tag color="success">{t('agents.providersEnabledTag')}</Tag>
        ) : (
          <Tag color="default">{t('agents.providersDisabledTag')}</Tag>
        ),
    },
    {
      title: t('agents.providersColActions'),
      key: 'actions',
      render: (_, record) => (
        <Space size="small" wrap>
          <Button
            size="small"
            icon={<CheckCircleOutlined />}
            loading={testingId === record.id}
            data-testid={`mcp-test-btn-${record.id}`}
            onClick={() => {
              void handleTestAndSync(record);
            }}
          >
            {t('agents.mcpActionTestSync')}
          </Button>
          <Button
            size="small"
            icon={<EditOutlined />}
            data-testid={`mcp-edit-btn-${record.id}`}
            onClick={() => openEditModal(record)}
          >
            {t('agents.providersActionEdit')}
          </Button>
          <Popconfirm
            title={t('agents.mcpDeleteConfirm', { name: record.name })}
            okText={t('agents.providersActionDelete')}
            cancelText={t('agents.actionCancel')}
            onConfirm={() => deleteMutation.mutate(record.id)}
          >
            <Button
              size="small"
              danger
              icon={<DeleteOutlined />}
              data-testid={`mcp-delete-btn-${record.id}`}
            >
              {t('agents.providersActionDelete')}
            </Button>
          </Popconfirm>
        </Space>
      ),
    },
  ];

  const rows = serversQuery.data ?? [];

  return (
    <PageContainer
      title={t('agents.mcpTitle')}
      subTitle={t('agents.mcpSubtitle')}
      extra={[
        <Button
          key="refresh"
          icon={<ReloadOutlined />}
          onClick={() => {
            void qc.invalidateQueries({ queryKey: agentsKeys.mcpServers });
          }}
        >
          {t('agents.actionRefresh')}
        </Button>,
        <Button
          key="add"
          type="primary"
          icon={<PlusOutlined />}
          data-testid="mcp-add-btn"
          onClick={openCreateModal}
        >
          {t('agents.mcpAdd')}
        </Button>,
      ]}
    >
      <Space orientation="vertical" size="middle" style={{ width: '100%' }}>
        <Alert
          type="info"
          showIcon
          icon={<ClusterOutlined />}
          title={t('agents.mcpPolicyBanner')}
        />

        <Card size="small">
          <Table<AgentMcpServerDto>
            rowKey="id"
            loading={serversQuery.isLoading}
            columns={columns}
            dataSource={rows}
            pagination={false}
            locale={{
              emptyText: <Empty description={t('agents.mcpEmpty')} />,
            }}
            scroll={{ x: 1080 }}
          />
        </Card>
      </Space>

      <Modal
        title={editing ? t('agents.mcpEditTitle') : t('agents.mcpCreateTitle')}
        open={modalOpen}
        width={720}
        okText={t('agents.actionSaveTitle')}
        cancelText={t('agents.actionCancel')}
        confirmLoading={createMutation.isPending || updateMutation.isPending}
        onCancel={() => {
          setModalOpen(false);
          setEditing(null);
        }}
        onOk={() => {
          void handleSubmit();
        }}
      >
        <Form<McpServerFormValues> form={form} layout="vertical">
          <Row gutter={16}>
            <Col xs={24} sm={12}>
              <Form.Item
                name="name"
                label={t('agents.mcpFieldName')}
                rules={[{ required: true, message: t('agents.mcpFieldNameRequired') }]}
              >
                <Input maxLength={100} placeholder={t('agents.mcpFieldNamePlaceholder')} />
              </Form.Item>
            </Col>
            <Col xs={24} sm={12}>
              <Form.Item
                name="slug"
                label={t('agents.mcpFieldSlug')}
                extra={t('agents.mcpFieldSlugHint')}
                rules={[
                  { required: true, message: t('agents.mcpFieldSlugRequired') },
                  { pattern: SLUG_REGEX, message: t('agents.mcpFieldSlugPattern') },
                ]}
              >
                <Input maxLength={48} placeholder={t('agents.mcpFieldSlugPlaceholder')} />
              </Form.Item>
            </Col>
          </Row>

          <Form.Item name="description" label={t('agents.mcpFieldDescription')}>
            <Input maxLength={500} placeholder={t('agents.mcpFieldDescriptionPlaceholder')} />
          </Form.Item>

          <Row gutter={16}>
            <Col xs={24} sm={8}>
              <Form.Item
                name="transportType"
                label={t('agents.mcpFieldTransport')}
                rules={[{ required: true }]}
              >
                <Select
                  options={[
                    { value: 'StreamableHttp', label: t('agents.mcpTransportStreamableHttp') },
                    { value: 'Sse', label: t('agents.mcpTransportSse') },
                  ]}
                />
              </Form.Item>
            </Col>
            <Col xs={24} sm={16}>
              <Form.Item
                name="endpoint"
                label={t('agents.mcpFieldEndpoint')}
                extra={t('agents.mcpFieldEndpointHint')}
                rules={[{ required: true, message: t('agents.mcpFieldEndpointRequired') }]}
              >
                <Input maxLength={500} placeholder={t('agents.mcpFieldEndpointPlaceholder')} />
              </Form.Item>
            </Col>
          </Row>

          <Row gutter={16}>
            <Col xs={24} sm={8}>
              <Form.Item
                name="authType"
                label={t('agents.mcpFieldAuthType')}
                rules={[{ required: true }]}
              >
                <Select
                  options={[
                    { value: 'None', label: t('agents.mcpAuthTypeNone') },
                    { value: 'Bearer', label: t('agents.mcpAuthTypeBearer') },
                    { value: 'ApiKeyHeader', label: t('agents.mcpAuthTypeApiKeyHeader') },
                  ]}
                />
              </Form.Item>
            </Col>
            {watchedAuthType === 'ApiKeyHeader' && (
              <Col xs={24} sm={8}>
                <Form.Item
                  name="authHeaderName"
                  label={t('agents.mcpFieldAuthHeaderName')}
                  rules={[{ required: true, message: t('agents.mcpFieldAuthHeaderRequired') }]}
                >
                  <Input maxLength={64} placeholder={t('agents.mcpFieldAuthHeaderPlaceholder')} />
                </Form.Item>
              </Col>
            )}
            {watchedAuthType !== 'None' && (
              <Col xs={24} sm={watchedAuthType === 'ApiKeyHeader' ? 8 : 16}>
                <Form.Item name="authSecret" label={t('agents.mcpFieldAuthSecret')}>
                  <Input.Password
                    maxLength={512}
                    disabled={watchedClearSecret}
                    autoComplete="new-password"
                    placeholder={
                      editing?.hasAuthSecret
                        ? t('agents.providersFieldApiKeyPlaceholderEdit', {
                            mask: editing.authSecretMask ?? '****',
                          })
                        : t('agents.mcpFieldAuthSecretPlaceholder')
                    }
                  />
                </Form.Item>
              </Col>
            )}
          </Row>

          {editing?.hasAuthSecret && watchedAuthType !== 'None' && (
            <Form.Item name="clearAuthSecret" valuePropName="checked" style={{ marginTop: -8 }}>
              <Checkbox>{t('agents.mcpFieldClearSecret')}</Checkbox>
            </Form.Item>
          )}

          <Row gutter={16}>
            <Col xs={24} sm={12}>
              <Form.Item
                name="allowedTools"
                label={t('agents.mcpFieldAllowedTools')}
                extra={t('agents.mcpFieldAllowedToolsHint')}
              >
                <Select
                  mode="tags"
                  tokenSeparators={[',', ' ']}
                  options={discoveredToolOptions}
                  placeholder={t('agents.mcpFieldAllowedToolsPlaceholder')}
                />
              </Form.Item>
            </Col>
            <Col xs={24} sm={12}>
              <Form.Item
                name="readOnlyTools"
                label={t('agents.mcpFieldReadOnlyTools')}
                extra={t('agents.mcpFieldReadOnlyToolsHint')}
              >
                <Select
                  mode="tags"
                  disabled={watchedRequireApprovalAll}
                  tokenSeparators={[',', ' ']}
                  options={discoveredToolOptions}
                  placeholder={t('agents.mcpFieldReadOnlyToolsPlaceholder')}
                />
              </Form.Item>
            </Col>
          </Row>

          <Row gutter={16}>
            <Col xs={24} sm={10}>
              <Form.Item
                name="requiredPermission"
                label={t('agents.mcpFieldRequiredPermission')}
                extra={t('agents.mcpFieldRequiredPermissionHint')}
              >
                <AutoComplete
                  allowClear
                  options={permissionOptions}
                  filterOption={(inputValue, option) =>
                    String(option?.value ?? '').toLowerCase().includes(inputValue.toLowerCase())
                  }
                  placeholder={t('agents.mcpFieldRequiredPermissionPlaceholder')}
                />
              </Form.Item>
            </Col>
            <Col xs={24} sm={7}>
              <Form.Item name="timeoutSeconds" label={t('agents.mcpFieldTimeout')}>
                <InputNumber min={5} max={120} style={{ width: '100%' }} />
              </Form.Item>
            </Col>
            <Col xs={24} sm={7}>
              <Form.Item name="sortOrder" label={t('agents.providersFieldSortOrder')}>
                <InputNumber style={{ width: '100%' }} />
              </Form.Item>
            </Col>
          </Row>

          <Space size="large" wrap>
            <Form.Item
              name="requireApprovalForAllTools"
              label={t('agents.mcpFieldRequireApprovalAll')}
              valuePropName="checked"
            >
              <Switch />
            </Form.Item>
            <Form.Item
              name="isEnabled"
              label={t('agents.mcpFieldIsEnabled')}
              valuePropName="checked"
            >
              <Switch />
            </Form.Item>
          </Space>
        </Form>
      </Modal>
    </PageContainer>
  );
};

export default AgentMcpServersPage;
