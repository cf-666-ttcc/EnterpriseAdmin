import React, { useMemo, useState } from 'react';
import { PageContainer } from '@ant-design/pro-components/layout';
import {
  Alert,
  App as AntdApp,
  AutoComplete,
  Button,
  Card,
  Col,
  Empty,
  Form,
  Input,
  InputNumber,
  Modal,
  Popconfirm,
  Row,
  Segmented,
  Space,
  Switch,
  Table,
  Tag,
  Typography,
} from 'antd';
import type { ColumnsType } from 'antd/es/table';
import {
  BookOutlined,
  DeleteOutlined,
  EditOutlined,
  PlusOutlined,
  ReloadOutlined,
} from '@ant-design/icons';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { ApiError } from '@/api/client';
import { useDisplayFormat } from '@/app/providers/UserPreferencesContext';
import { useI18n } from '@/shared/i18n';
import { agentsApi } from '../api';
import { agentsKeys } from '../api/queryKeys';
import { AgentMarkdownViewer } from '../components/AgentMarkdownViewer';
import type {
  AgentSkillDto,
  CreateAgentSkillInput,
  UpdateAgentSkillInput,
} from '../types';

interface SkillFormValues {
  name: string;
  slug: string;
  category: string;
  description: string;
  contentMarkdown: string;
  requiredPermission?: string;
  sortOrder: number;
  isEnabled: boolean;
}

const SLUG_REGEX = /^[a-z0-9][a-z0-9_-]{1,63}$/;

export const AgentSkillsPage: React.FC = () => {
  const { message } = AntdApp.useApp();
  const { t } = useI18n();
  const { formatDateTime } = useDisplayFormat();
  const qc = useQueryClient();
  const [form] = Form.useForm<SkillFormValues>();

  const [modalOpen, setModalOpen] = useState(false);
  const [editing, setEditing] = useState<AgentSkillDto | null>(null);
  const [contentMode, setContentMode] = useState<'edit' | 'preview'>('edit');
  const watchedContent = Form.useWatch('contentMarkdown', form) ?? '';

  const skillsQuery = useQuery({
    queryKey: agentsKeys.skills,
    queryFn: ({ signal }) => agentsApi.listSkills(signal),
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
    for (const skill of skillsQuery.data ?? []) {
      if (skill.requiredPermission) codes.add(skill.requiredPermission);
    }
    return Array.from(codes)
      .sort()
      .map((code) => ({ value: code, label: code }));
  }, [skillsQuery.data, toolingCatalogQuery.data?.permissions]);

  const invalidateSkillQueries = async () => {
    await Promise.all([
      qc.invalidateQueries({ queryKey: agentsKeys.skills }),
      qc.invalidateQueries({ queryKey: agentsKeys.catalog }),
    ]);
  };

  const createMutation = useMutation({
    mutationFn: (input: CreateAgentSkillInput) => agentsApi.createSkill(input),
    onSuccess: async () => {
      message.success(t('agents.skillsCreateSuccess'));
      setModalOpen(false);
      setEditing(null);
      form.resetFields();
      await invalidateSkillQueries();
    },
    onError: (err) => {
      message.error(err instanceof ApiError ? err.localizedMessage : t('agents.loadError'));
    },
  });

  const updateMutation = useMutation({
    mutationFn: ({ id, input }: { id: string; input: UpdateAgentSkillInput }) =>
      agentsApi.updateSkill(id, input),
    onSuccess: async () => {
      message.success(t('agents.skillsUpdateSuccess'));
      setModalOpen(false);
      setEditing(null);
      form.resetFields();
      await invalidateSkillQueries();
    },
    onError: (err) => {
      message.error(err instanceof ApiError ? err.localizedMessage : t('agents.loadError'));
    },
  });

  const deleteMutation = useMutation({
    mutationFn: (id: string) => agentsApi.deleteSkill(id),
    onSuccess: async () => {
      message.success(t('agents.skillsDeleteSuccess'));
      await invalidateSkillQueries();
    },
    onError: (err) => {
      message.error(err instanceof ApiError ? err.localizedMessage : t('agents.loadError'));
    },
  });

  const openCreateModal = () => {
    setEditing(null);
    setContentMode('edit');
    form.resetFields();
    form.setFieldsValue({
      name: '',
      slug: '',
      category: 'operations',
      description: '',
      contentMarkdown: '',
      requiredPermission: '',
      sortOrder: (skillsQuery.data?.length ?? 0) * 10,
      isEnabled: true,
    });
    setModalOpen(true);
  };

  const openEditModal = (record: AgentSkillDto) => {
    setEditing(record);
    setContentMode('edit');
    form.resetFields();
    form.setFieldsValue({
      name: record.name,
      slug: record.slug,
      category: record.category,
      description: record.description,
      contentMarkdown: record.contentMarkdown,
      requiredPermission: record.requiredPermission ?? '',
      sortOrder: record.sortOrder,
      isEnabled: record.isEnabled,
    });
    setModalOpen(true);
  };

  const handleSubmit = async () => {
    const values = await form.validateFields();
    const requiredPermission = values.requiredPermission?.trim() || null;
    if (editing) {
      updateMutation.mutate({
        id: editing.id,
        input: {
          name: values.name.trim(),
          slug: values.slug.trim().toLowerCase(),
          category: values.category.trim(),
          description: values.description.trim(),
          contentMarkdown: values.contentMarkdown.trim(),
          requiredPermission,
          isEnabled: values.isEnabled,
          sortOrder: values.sortOrder ?? 0,
          rowVersion: editing.rowVersion,
        },
      });
    } else {
      createMutation.mutate({
        name: values.name.trim(),
        slug: values.slug.trim().toLowerCase(),
        category: values.category.trim(),
        description: values.description.trim(),
        contentMarkdown: values.contentMarkdown.trim(),
        requiredPermission,
        isEnabled: values.isEnabled,
        sortOrder: values.sortOrder ?? 0,
      });
    }
  };

  const columns: ColumnsType<AgentSkillDto> = [
    {
      title: t('agents.skillsColName'),
      dataIndex: 'name',
      key: 'name',
      render: (_, record) => (
        <Space orientation="vertical" size={2}>
          <Typography.Text strong>{record.name}</Typography.Text>
          <Space size={4} wrap>
            <Typography.Text code style={{ fontSize: 12 }}>
              {record.slug}
            </Typography.Text>
            <Tag>{record.category}</Tag>
          </Space>
        </Space>
      ),
    },
    {
      title: t('agents.skillsColDescription'),
      dataIndex: 'description',
      key: 'description',
      ellipsis: true,
    },
    {
      title: t('agents.skillsColPermission'),
      dataIndex: 'requiredPermission',
      key: 'requiredPermission',
      width: 180,
      render: (value: string | null) =>
        value ? <Tag color="blue">{value}</Tag> : <Typography.Text type="secondary">{t('agents.skillsPermPublic')}</Typography.Text>,
    },
    {
      title: t('agents.providersColStatus'),
      dataIndex: 'isEnabled',
      key: 'isEnabled',
      width: 100,
      render: (enabled: boolean) =>
        enabled ? (
          <Tag color="success">{t('agents.providersEnabledTag')}</Tag>
        ) : (
          <Tag color="default">{t('agents.providersDisabledTag')}</Tag>
        ),
    },
    {
      title: t('agents.digestsColCreatedAt'),
      dataIndex: 'updatedAtUtc',
      key: 'updatedAtUtc',
      width: 170,
      render: (value: string) => formatDateTime(value),
    },
    {
      title: t('agents.providersColActions'),
      key: 'actions',
      width: 160,
      render: (_, record) => (
        <Space size="small">
          <Button
            size="small"
            icon={<EditOutlined />}
            data-testid={`skill-edit-btn-${record.id}`}
            onClick={() => openEditModal(record)}
          >
            {t('agents.providersActionEdit')}
          </Button>
          <Popconfirm
            title={t('agents.skillsDeleteConfirm', { name: record.name })}
            okText={t('agents.providersActionDelete')}
            cancelText={t('agents.actionCancel')}
            onConfirm={() => deleteMutation.mutate(record.id)}
          >
            <Button
              size="small"
              danger
              icon={<DeleteOutlined />}
              data-testid={`skill-delete-btn-${record.id}`}
            >
              {t('agents.providersActionDelete')}
            </Button>
          </Popconfirm>
        </Space>
      ),
    },
  ];

  return (
    <PageContainer
      title={t('agents.skillsTitle')}
      subTitle={t('agents.skillsSubtitle')}
      extra={[
        <Button
          key="refresh"
          icon={<ReloadOutlined />}
          onClick={() => {
            void qc.invalidateQueries({ queryKey: agentsKeys.skills });
          }}
        >
          {t('agents.actionRefresh')}
        </Button>,
        <Button
          key="add"
          type="primary"
          icon={<PlusOutlined />}
          data-testid="skill-add-btn"
          onClick={openCreateModal}
        >
          {t('agents.skillsAdd')}
        </Button>,
      ]}
    >
      <Space orientation="vertical" size="middle" style={{ width: '100%' }}>
        <Alert
          type="info"
          showIcon
          icon={<BookOutlined />}
          title={t('agents.skillsPolicyBanner')}
        />

        <Card size="small">
          <Table<AgentSkillDto>
            rowKey="id"
            loading={skillsQuery.isLoading}
            columns={columns}
            dataSource={skillsQuery.data ?? []}
            pagination={false}
            locale={{ emptyText: <Empty description={t('agents.skillsEmpty')} /> }}
            scroll={{ x: 960 }}
          />
        </Card>
      </Space>

      <Modal
        title={editing ? t('agents.skillsEditTitle') : t('agents.skillsCreateTitle')}
        open={modalOpen}
        width={760}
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
        <Form<SkillFormValues> form={form} layout="vertical">
          <Row gutter={16}>
            <Col xs={24} sm={12}>
              <Form.Item
                name="name"
                label={t('agents.skillsFieldName')}
                rules={[{ required: true, message: t('agents.skillsFieldNameRequired') }]}
              >
                <Input maxLength={100} placeholder={t('agents.skillsFieldNamePlaceholder')} />
              </Form.Item>
            </Col>
            <Col xs={24} sm={12}>
              <Form.Item
                name="slug"
                label={t('agents.mcpFieldSlug')}
                rules={[
                  { required: true, message: t('agents.mcpFieldSlugRequired') },
                  { pattern: SLUG_REGEX, message: t('agents.skillsFieldSlugPattern') },
                ]}
              >
                <Input maxLength={64} placeholder={t('agents.skillsFieldSlugPlaceholder')} />
              </Form.Item>
            </Col>
          </Row>

          <Row gutter={16}>
            <Col xs={24} sm={8}>
              <Form.Item
                name="category"
                label={t('agents.skillsFieldCategory')}
                rules={[{ required: true }]}
              >
                <Input maxLength={48} placeholder={t('agents.skillsFieldCategoryPlaceholder')} />
              </Form.Item>
            </Col>
            <Col xs={24} sm={10}>
              <Form.Item
                name="requiredPermission"
                label={t('agents.mcpFieldRequiredPermission')}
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
            <Col xs={24} sm={6}>
              <Form.Item name="sortOrder" label={t('agents.providersFieldSortOrder')}>
                <InputNumber style={{ width: '100%' }} />
              </Form.Item>
            </Col>
          </Row>

          <Form.Item
            name="description"
            label={t('agents.skillsFieldDescription')}
            rules={[{ required: true, message: t('agents.skillsFieldDescriptionRequired') }]}
          >
            <Input maxLength={500} placeholder={t('agents.skillsFieldDescriptionPlaceholder')} />
          </Form.Item>

          <div style={{ display: 'flex', justifyContent: 'flex-end', marginBottom: 6 }}>
            <Segmented
              size="small"
              value={contentMode}
              data-testid="skill-content-mode-tabs"
              options={[
                { label: t('agents.skillsTabEdit'), value: 'edit' },
                { label: t('agents.skillsTabPreview'), value: 'preview' },
              ]}
              onChange={(val) => setContentMode(val as 'edit' | 'preview')}
            />
          </div>

          <Form.Item
            name="contentMarkdown"
            label={t('agents.skillsFieldContent')}
            hidden={contentMode === 'preview'}
            rules={[{ required: true, message: t('agents.skillsFieldContentRequired') }]}
          >
            <Input.TextArea
              rows={10}
              maxLength={40000}
              showCount
              placeholder={t('agents.skillsFieldContentPlaceholder')}
            />
          </Form.Item>

          {contentMode === 'preview' && (
            <Card
              size="small"
              className="aui-subtle-card"
              style={{ marginBottom: 24, maxHeight: 320, overflowY: 'auto' }}
              data-testid="skill-markdown-preview"
            >
              {watchedContent.trim() ? (
                <AgentMarkdownViewer content={watchedContent} />
              ) : (
                <Empty
                  image={Empty.PRESENTED_IMAGE_SIMPLE}
                  description={t('agents.skillsPreviewEmpty')}
                />
              )}
            </Card>
          )}

          <Form.Item name="isEnabled" label={t('agents.skillsFieldIsEnabled')} valuePropName="checked">
            <Switch />
          </Form.Item>
        </Form>
      </Modal>
    </PageContainer>
  );
};

export default AgentSkillsPage;
