import React, { useMemo, useState } from 'react';
import { PageContainer } from '@ant-design/pro-components/layout';
import {
  Alert,
  App as AntdApp,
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
  ApiOutlined,
  CheckCircleOutlined,
  CloudDownloadOutlined,
  DeleteOutlined,
  EditOutlined,
  KeyOutlined,
  PlusOutlined,
  ReloadOutlined,
  StarOutlined,
} from '@ant-design/icons';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { ApiError } from '@/api/client';
import { useI18n } from '@/shared/i18n';
import { agentsApi } from '../api';
import { agentsKeys } from '../api/queryKeys';
import type {
  AgentProviderDto,
  AgentProviderType,
  CreateAgentProviderInput,
  UpdateAgentProviderInput,
} from '../types';

interface ProviderFormValues {
  name: string;
  providerType: AgentProviderType;
  endpoint?: string;
  apiKey?: string;
  clearApiKey?: boolean;
  organizationId?: string;
  models: string[];
  defaultModel: string;
  requestTimeoutSeconds?: number | null;
  temperature?: number | null;
  maxOutputTokens?: number | null;
  contextWindowTokens?: number | null;
  sortOrder: number;
  isEnabled: boolean;
  isDefault: boolean;
}

export const AgentProvidersPage: React.FC = () => {
  const { message } = AntdApp.useApp();
  const { t } = useI18n();
  const qc = useQueryClient();
  const [form] = Form.useForm<ProviderFormValues>();

  const [modalOpen, setModalOpen] = useState(false);
  const [editing, setEditing] = useState<AgentProviderDto | null>(null);
  const [testingId, setTestingId] = useState<string | null>(null);
  const [fetchingModels, setFetchingModels] = useState(false);
  const [discoveredModels, setDiscoveredModels] = useState<string[]>([]);

  const providersQuery = useQuery({
    queryKey: agentsKeys.providers,
    queryFn: ({ signal }) => agentsApi.listProviders(signal),
  });

  const watchedType = Form.useWatch('providerType', form) ?? 'OpenAICompatible';
  const watchedModels = Form.useWatch('models', form);
  const watchedEnabled = Form.useWatch('isEnabled', form) ?? true;
  const watchedClearApiKey = Form.useWatch('clearApiKey', form) ?? false;

  const modelOptions = useMemo(
    () =>
      (watchedModels ?? [])
        .map((m) => m.trim())
        .filter((m, idx, arr) => m.length > 0 && arr.indexOf(m) === idx)
        .map((m) => ({ label: m, value: m })),
    [watchedModels],
  );

  const discoveredModelOptions = useMemo(() => {
    const merged = [...discoveredModels, ...(watchedModels ?? [])]
      .map((m) => m.trim())
      .filter((m, idx, arr) => m.length > 0 && arr.indexOf(m) === idx);
    return merged.map((m) => ({ label: m, value: m }));
  }, [discoveredModels, watchedModels]);

  const invalidateAllAgentQueries = async () => {
    await Promise.all([
      qc.invalidateQueries({ queryKey: agentsKeys.providers }),
      qc.invalidateQueries({ queryKey: agentsKeys.catalog }),
      qc.invalidateQueries({ queryKey: agentsKeys.sessions }),
    ]);
  };

  const createMutation = useMutation({
    mutationFn: (input: CreateAgentProviderInput) => agentsApi.createProvider(input),
    onSuccess: async () => {
      message.success(t('agents.providersCreateSuccess'));
      setModalOpen(false);
      setEditing(null);
      form.resetFields();
      await invalidateAllAgentQueries();
    },
    onError: (err) => {
      message.error(err instanceof ApiError ? err.localizedMessage : t('agents.loadError'));
    },
  });

  const updateMutation = useMutation({
    mutationFn: ({ id, input }: { id: string; input: UpdateAgentProviderInput }) =>
      agentsApi.updateProvider(id, input),
    onSuccess: async () => {
      message.success(t('agents.providersUpdateSuccess'));
      setModalOpen(false);
      setEditing(null);
      form.resetFields();
      await invalidateAllAgentQueries();
    },
    onError: (err) => {
      message.error(err instanceof ApiError ? err.localizedMessage : t('agents.loadError'));
    },
  });

  const setDefaultMutation = useMutation({
    mutationFn: (record: AgentProviderDto) =>
      agentsApi.setDefaultProvider(record.id, { rowVersion: record.rowVersion }),
    onSuccess: async () => {
      message.success(t('agents.providersSetDefaultSuccess'));
      await invalidateAllAgentQueries();
    },
    onError: (err) => {
      message.error(err instanceof ApiError ? err.localizedMessage : t('agents.loadError'));
    },
  });

  const deleteMutation = useMutation({
    mutationFn: (id: string) => agentsApi.deleteProvider(id),
    onSuccess: async () => {
      message.success(t('agents.providersDeleteSuccess'));
      await invalidateAllAgentQueries();
    },
    onError: (err) => {
      message.error(err instanceof ApiError ? err.localizedMessage : t('agents.loadError'));
    },
  });

  const handleTest = async (record: AgentProviderDto) => {
    setTestingId(record.id);
    try {
      const res = await agentsApi.testProvider(record.id, { model: record.defaultModel });
      if (res.succeeded) {
        message.success(
          t('agents.providersTestSuccess', {
            model: res.model,
            ms: res.latencyMs,
            message: res.message,
          }),
        );
      } else {
        message.error(
          t('agents.providersTestFailed', {
            model: res.model,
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

  const handleFetchModels = async () => {
    const values = await form.validateFields(['providerType', 'endpoint']);
    const endpoint = (form.getFieldValue('endpoint') as string | undefined)?.trim() || null;
    const apiKey = (form.getFieldValue('apiKey') as string | undefined)?.trim() || null;
    const organizationId = (form.getFieldValue('organizationId') as string | undefined)?.trim() || null;

    setFetchingModels(true);
    try {
      const res = await agentsApi.discoverProviderModels({
        providerId: editing?.id ?? null,
        providerType: values.providerType,
        endpoint,
        apiKey,
        organizationId,
      });

      if (!res.succeeded) {
        message.error(t('agents.providersFetchModelsFailed', { message: res.message }));
        return;
      }

      if (res.models.length === 0) {
        message.warning(t('agents.providersFetchModelsEmpty'));
        return;
      }

      setDiscoveredModels(res.models);
      const currentModels = ((form.getFieldValue('models') as string[] | undefined) ?? [])
        .map((m) => m.trim())
        .filter(Boolean);

      if (currentModels.length === 0 && res.models.length <= 50) {
        form.setFieldsValue({
          models: res.models,
          defaultModel: res.models[0] ?? '',
        });
        message.success(
          t('agents.providersFetchModelsAutoFilled', {
            count: res.models.length,
            ms: res.latencyMs,
          }),
        );
      } else {
        message.success(
          t('agents.providersFetchModelsSuccess', {
            count: res.models.length,
            ms: res.latencyMs,
          }),
        );
      }
    } catch (err) {
      message.error(
        err instanceof ApiError
          ? err.localizedMessage
          : err instanceof Error && err.message
            ? err.message
            : t('agents.loadError'),
      );
    } finally {
      setFetchingModels(false);
    }
  };

  const openCreateModal = () => {
    setEditing(null);
    setDiscoveredModels([]);
    const isEmptyList = (providersQuery.data?.length ?? 0) === 0;
    form.resetFields();
    form.setFieldsValue({
      name: '',
      providerType: 'OpenAICompatible',
      endpoint: '',
      apiKey: '',
      clearApiKey: false,
      organizationId: '',
      models: [],
      defaultModel: '',
      requestTimeoutSeconds: null,
      temperature: null,
      maxOutputTokens: null,
      contextWindowTokens: null,
      sortOrder: (providersQuery.data?.length ?? 0) * 10,
      isEnabled: true,
      isDefault: isEmptyList,
    });
    setModalOpen(true);
  };

  const openEditModal = (record: AgentProviderDto) => {
    setEditing(record);
    setDiscoveredModels([]);
    form.resetFields();
    form.setFieldsValue({
      name: record.name,
      providerType: record.providerType as AgentProviderType,
      endpoint: record.endpoint ?? '',
      apiKey: '',
      clearApiKey: false,
      organizationId: record.organizationId ?? '',
      models: record.models,
      defaultModel: record.defaultModel,
      requestTimeoutSeconds: record.requestTimeoutSeconds,
      temperature: record.temperature,
      maxOutputTokens: record.maxOutputTokens,
      contextWindowTokens: record.contextWindowTokens,
      sortOrder: record.sortOrder,
      isEnabled: record.isEnabled,
      isDefault: record.isDefault,
    });
    setModalOpen(true);
  };

  const handleSubmit = async () => {
    const values = await form.validateFields();
    const cleanedModels = values.models
      .map((m) => m.trim())
      .filter((m, idx, arr) => m.length > 0 && arr.indexOf(m) === idx);
    const trimmedEndpoint = values.endpoint?.trim() || null;
    const trimmedOrgId = values.organizationId?.trim() || null;
    const trimmedApiKey = values.apiKey?.trim() || null;

    if (editing) {
      updateMutation.mutate({
        id: editing.id,
        input: {
          name: values.name.trim(),
          providerType: values.providerType,
          endpoint: trimmedEndpoint,
          apiKey: trimmedApiKey,
          clearApiKey: Boolean(values.clearApiKey) && !trimmedApiKey,
          organizationId: trimmedOrgId,
          models: cleanedModels,
          defaultModel: values.defaultModel.trim(),
          requestTimeoutSeconds: values.requestTimeoutSeconds ?? null,
          temperature: values.temperature ?? null,
          maxOutputTokens: values.maxOutputTokens ?? null,
          contextWindowTokens: values.contextWindowTokens ?? null,
          isEnabled: values.isEnabled,
          isDefault: values.isEnabled && values.isDefault,
          sortOrder: values.sortOrder ?? 0,
          rowVersion: editing.rowVersion,
        },
      });
    } else {
      createMutation.mutate({
        name: values.name.trim(),
        providerType: values.providerType,
        endpoint: trimmedEndpoint,
        apiKey: trimmedApiKey,
        organizationId: trimmedOrgId,
        models: cleanedModels,
        defaultModel: values.defaultModel.trim(),
        requestTimeoutSeconds: values.requestTimeoutSeconds ?? null,
        temperature: values.temperature ?? null,
        maxOutputTokens: values.maxOutputTokens ?? null,
        contextWindowTokens: values.contextWindowTokens ?? null,
        isEnabled: values.isEnabled,
        isDefault: values.isEnabled && values.isDefault,
        sortOrder: values.sortOrder ?? 0,
      });
    }
  };

  const endpointHint =
    watchedType === 'OpenAI'
      ? t('agents.providersFieldEndpointHintOpenAI')
      : watchedType === 'AzureOpenAI'
        ? t('agents.providersFieldEndpointHintAzure')
        : watchedType === 'Anthropic'
          ? t('agents.providersFieldEndpointHintAnthropic')
          : watchedType === 'GoogleGemini'
            ? t('agents.providersFieldEndpointHintGoogleGemini')
            : t('agents.providersFieldEndpointHintCompatible');

  const columns: ColumnsType<AgentProviderDto> = [
    {
      title: t('agents.providersColName'),
      dataIndex: 'name',
      key: 'name',
      render: (_, record) => (
        <Space size={6} wrap>
          <Typography.Text strong>{record.name}</Typography.Text>
          {record.isDefault && <Tag color="blue">{t('agents.providersDefaultTag')}</Tag>}
        </Space>
      ),
    },
    {
      title: t('agents.providersColType'),
      dataIndex: 'providerType',
      key: 'providerType',
      render: (type: string) => <Tag>{type}</Tag>,
    },
    {
      title: t('agents.providersColEndpoint'),
      dataIndex: 'endpoint',
      key: 'endpoint',
      render: (_, record) => (
        <Typography.Text code ellipsis style={{ maxWidth: 260 }}>
          {record.endpoint ?? record.endpointHost ?? '-'}
        </Typography.Text>
      ),
    },
    {
      title: t('agents.providersColModels'),
      dataIndex: 'models',
      key: 'models',
      render: (_, record) => (
        <Space wrap size={4}>
          {record.models.map((model) => (
            <Tag
              key={model}
              color={model === record.defaultModel ? 'processing' : 'default'}
            >
              {model}
            </Tag>
          ))}
          {record.contextWindowTokens != null && (
            <Tag color="cyan">
              {t('agents.providersContextWindowTag', {
                tokens: record.contextWindowTokens.toLocaleString(),
              })}
            </Tag>
          )}
        </Space>
      ),
    },
    {
      title: t('agents.providersColApiKey'),
      dataIndex: 'apiKeyMask',
      key: 'apiKeyMask',
      render: (_, record) =>
        record.hasApiKey ? (
          <Tag icon={<KeyOutlined />} color="green">
            {record.apiKeyMask ?? t('agents.providersKeyConfigured')}
          </Tag>
        ) : (
          <Typography.Text type="secondary">{t('agents.providersKeyNone')}</Typography.Text>
        ),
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
            data-testid={`provider-test-btn-${record.id}`}
            onClick={() => {
              void handleTest(record);
            }}
          >
            {t('agents.providersActionTest')}
          </Button>
          {record.isEnabled && !record.isDefault && (
            <Button
              size="small"
              icon={<StarOutlined />}
              loading={setDefaultMutation.isPending}
              data-testid={`provider-default-btn-${record.id}`}
              onClick={() => setDefaultMutation.mutate(record)}
            >
              {t('agents.providersActionSetDefault')}
            </Button>
          )}
          <Button
            size="small"
            icon={<EditOutlined />}
            data-testid={`provider-edit-btn-${record.id}`}
            onClick={() => openEditModal(record)}
          >
            {t('agents.providersActionEdit')}
          </Button>
          <Popconfirm
            title={t('agents.providersDeleteConfirm', { name: record.name })}
            okText={t('agents.providersActionDelete')}
            cancelText={t('agents.actionCancel')}
            onConfirm={() => deleteMutation.mutate(record.id)}
          >
            <Button
              size="small"
              danger
              icon={<DeleteOutlined />}
              data-testid={`provider-delete-btn-${record.id}`}
            >
              {t('agents.providersActionDelete')}
            </Button>
          </Popconfirm>
        </Space>
      ),
    },
  ];

  const rows = providersQuery.data ?? [];

  return (
    <PageContainer
      title={t('agents.providersTitle')}
      subTitle={t('agents.providersSubtitle')}
      extra={[
        <Button
          key="refresh"
          icon={<ReloadOutlined />}
          onClick={() => {
            void qc.invalidateQueries({ queryKey: agentsKeys.providers });
          }}
        >
          {t('agents.actionRefresh')}
        </Button>,
        <Button
          key="add"
          type="primary"
          icon={<PlusOutlined />}
          data-testid="provider-add-btn"
          onClick={openCreateModal}
        >
          {t('agents.providersAdd')}
        </Button>,
      ]}
    >
      <Space orientation="vertical" size="middle" style={{ width: '100%' }}>
        <Alert
          type="info"
          showIcon
          icon={<ApiOutlined />}
          title={t('agents.providersPolicyBanner')}
        />

        <Card size="small">
          <Table<AgentProviderDto>
            rowKey="id"
            loading={providersQuery.isLoading}
            columns={columns}
            dataSource={rows}
            pagination={false}
            locale={{
              emptyText: <Empty description={t('agents.providersEmpty')} />,
            }}
            scroll={{ x: 960 }}
          />
        </Card>
      </Space>

      <Modal
        title={editing ? t('agents.providersEditTitle') : t('agents.providersCreateTitle')}
        open={modalOpen}
        width={680}
        okText={t('agents.actionSaveTitle')}
        cancelText={t('agents.actionCancel')}
        confirmLoading={createMutation.isPending || updateMutation.isPending}
        onCancel={() => {
          setModalOpen(false);
          setEditing(null);
          setDiscoveredModels([]);
        }}
        onOk={() => {
          void handleSubmit();
        }}
      >
        <Form<ProviderFormValues>
          form={form}
          layout="vertical"
          onValuesChange={(changed) => {
            if ('models' in changed) {
              const nextModels = ((changed.models as string[] | undefined) ?? [])
                .map((m) => m.trim())
                .filter(Boolean);
              const currentDefault = form.getFieldValue('defaultModel') as string | undefined;
              if (nextModels.length > 0 && (!currentDefault || !nextModels.includes(currentDefault))) {
                form.setFieldValue('defaultModel', nextModels[0]);
              } else if (nextModels.length === 0) {
                form.setFieldValue('defaultModel', '');
              }
            }
            if ('isEnabled' in changed && changed.isEnabled === false) {
              form.setFieldValue('isDefault', false);
            }
          }}
        >
          <Row gutter={16}>
            <Col xs={24} sm={12}>
              <Form.Item
                name="name"
                label={t('agents.providersFieldName')}
                rules={[{ required: true, message: t('agents.providersFieldNameRequired') }]}
              >
                <Input
                  maxLength={100}
                  placeholder={t('agents.providersFieldNamePlaceholder')}
                />
              </Form.Item>
            </Col>
            <Col xs={24} sm={12}>
              <Form.Item
                name="providerType"
                label={t('agents.providersFieldType')}
                rules={[{ required: true }]}
              >
                <Select
                  options={[
                    { value: 'OpenAICompatible', label: t('agents.providersFieldTypeOpenAICompatible') },
                    { value: 'OpenAI', label: t('agents.providersFieldTypeOpenAI') },
                    { value: 'AzureOpenAI', label: t('agents.providersFieldTypeAzureOpenAI') },
                    { value: 'Anthropic', label: t('agents.providersFieldTypeAnthropic') },
                    { value: 'GoogleGemini', label: t('agents.providersFieldTypeGoogleGemini') },
                  ]}
                />
              </Form.Item>
            </Col>
          </Row>

          <Form.Item
            name="endpoint"
            label={t('agents.providersFieldEndpoint')}
            extra={endpointHint}
            rules={
              watchedType === 'OpenAI' || watchedType === 'Anthropic' || watchedType === 'GoogleGemini'
                ? []
                : [{ required: true, message: t('agents.providersFieldEndpointRequired') }]
            }
          >
            <Input maxLength={500} placeholder={endpointHint} />
          </Form.Item>

          <Row gutter={16}>
            <Col xs={24} sm={14}>
              <Form.Item
                name="apiKey"
                label={t('agents.providersFieldApiKey')}
              >
                <Input.Password
                  maxLength={512}
                  disabled={watchedClearApiKey}
                  autoComplete="new-password"
                  placeholder={
                    editing
                      ? editing.hasApiKey
                        ? t('agents.providersFieldApiKeyPlaceholderEdit', {
                            mask: editing.apiKeyMask ?? '****',
                          })
                        : t('agents.providersFieldApiKeyPlaceholderEditEmpty')
                      : t('agents.providersFieldApiKeyPlaceholderCreate')
                  }
                />
              </Form.Item>
            </Col>
            <Col xs={24} sm={10}>
              <Form.Item
                name="organizationId"
                label={t('agents.providersFieldOrgId')}
              >
                <Input
                  maxLength={128}
                  placeholder={t('agents.providersFieldOrgIdPlaceholder')}
                />
              </Form.Item>
            </Col>
          </Row>

          {editing?.hasApiKey && watchedType === 'OpenAICompatible' && (
            <Form.Item name="clearApiKey" valuePropName="checked" style={{ marginTop: -8 }}>
              <Checkbox>{t('agents.providersFieldClearApiKey')}</Checkbox>
            </Form.Item>
          )}

          <Row gutter={16}>
            <Col xs={24} sm={14}>
              <Form.Item
                name="models"
                label={
                  <Space size={8}>
                    <span>{t('agents.providersFieldModels')}</span>
                    <Button
                      size="small"
                      type="link"
                      icon={<CloudDownloadOutlined />}
                      loading={fetchingModels}
                      style={{ paddingInline: 0, height: 'auto' }}
                      data-testid="provider-fetch-models-btn"
                      onClick={() => {
                        void handleFetchModels();
                      }}
                    >
                      {t('agents.providersActionFetchModels')}
                    </Button>
                  </Space>
                }
                rules={[{ required: true, message: t('agents.providersFieldModelsRequired') }]}
              >
                <Select
                  mode="tags"
                  tokenSeparators={[',', ' ']}
                  options={discoveredModelOptions}
                  placeholder={t('agents.providersFieldModelsPlaceholder')}
                />
              </Form.Item>
            </Col>
            <Col xs={24} sm={10}>
              <Form.Item
                name="defaultModel"
                label={t('agents.providersFieldDefaultModel')}
                rules={[{ required: true, message: t('agents.providersFieldDefaultModelRequired') }]}
              >
                <Select
                  options={modelOptions}
                  placeholder={t('agents.providersFieldDefaultModelPlaceholder')}
                />
              </Form.Item>
            </Col>
          </Row>

          <Row gutter={16}>
            <Col xs={24} sm={6}>
              <Form.Item name="requestTimeoutSeconds" label={t('agents.providersFieldTimeout')}>
                <InputNumber min={10} max={600} style={{ width: '100%' }} />
              </Form.Item>
            </Col>
            <Col xs={24} sm={6}>
              <Form.Item
                name="temperature"
                label={t('agents.providersFieldTemperature')}
                tooltip={t('agents.providersFieldTemperatureHint')}
              >
                <InputNumber min={0} max={2} step={0.1} style={{ width: '100%' }} />
              </Form.Item>
            </Col>
            <Col xs={24} sm={6}>
              <Form.Item name="maxOutputTokens" label={t('agents.providersFieldMaxTokens')}>
                <InputNumber min={128} max={32768} step={128} style={{ width: '100%' }} />
              </Form.Item>
            </Col>
            <Col xs={24} sm={6}>
              <Form.Item name="sortOrder" label={t('agents.providersFieldSortOrder')}>
                <InputNumber style={{ width: '100%' }} />
              </Form.Item>
            </Col>
          </Row>

          <Form.Item
            name="contextWindowTokens"
            label={t('agents.providersFieldContextWindow')}
            extra={t('agents.providersFieldContextWindowExtra')}
          >
            <InputNumber
              min={4096}
              max={2000000}
              step={1024}
              placeholder={t('agents.providersFieldContextWindowPlaceholder')}
              style={{ width: '100%' }}
            />
          </Form.Item>

          <Space size="large">
            <Form.Item name="isEnabled" label={t('agents.providersFieldIsEnabled')} valuePropName="checked">
              <Switch />
            </Form.Item>
            <Form.Item name="isDefault" label={t('agents.providersFieldIsDefault')} valuePropName="checked">
              <Switch disabled={!watchedEnabled} />
            </Form.Item>
          </Space>
        </Form>
      </Modal>
    </PageContainer>
  );
};

export default AgentProvidersPage;
