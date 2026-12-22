import React, { useMemo, useState } from 'react';
import {
  Alert,
  App as AntdApp,
  AutoComplete,
  Button,
  Card,
  Drawer,
  Empty,
  Form,
  Input,
  InputNumber,
  Modal,
  Popconfirm,
  Select,
  Space,
  Switch,
  Tabs,
  Tag,
  Typography,
} from 'antd';
import {
  DeleteOutlined,
  EditOutlined,
  PlusOutlined,
  PushpinFilled,
  PushpinOutlined,
  ReloadOutlined,
  StarFilled,
} from '@ant-design/icons';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { ApiError } from '@/api/client';
import { useAuth } from '@/app/providers/AuthContext';
import { useI18n } from '@/shared/i18n';
import { agentsApi } from '../api';
import { agentsKeys } from '../api/queryKeys';
import type {
  AgentMemoryCategory,
  AgentMemoryDto,
  AgentMemoryScope,
  CreateAgentMemoryInput,
  UpdateAgentMemoryInput,
} from '../types';

export interface AgentMemoriesDrawerProps {
  open: boolean;
  defaultModuleKey?: string | null;
  onClose: () => void;
}

interface MemoryFormValues {
  category: AgentMemoryCategory;
  content: string;
  keywords?: string;
  moduleKey?: string;
  requiredPermission?: string;
  importance: number;
  isPinned: boolean;
}

function categoryColor(cat: string): string {
  switch (cat) {
    case 'Preference':
      return 'blue';
    case 'Procedure':
      return 'green';
    case 'Constraint':
      return 'volcano';
    default:
      return 'geekblue';
  }
}

export const AgentMemoriesDrawer: React.FC<AgentMemoriesDrawerProps> = ({
  open,
  defaultModuleKey,
  onClose,
}) => {
  const { t } = useI18n();
  const { message } = AntdApp.useApp();
  const { hasPermission } = useAuth();
  const qc = useQueryClient();
  const [form] = Form.useForm<MemoryFormValues>();

  const canManageShared = hasPermission('agents.manage');
  const [activeScope, setActiveScope] = useState<AgentMemoryScope>('User');
  const [categoryFilter, setCategoryFilter] = useState<string | undefined>(undefined);
  const [keywordFilter, setKeywordFilter] = useState('');
  const [modalOpen, setModalOpen] = useState(false);
  const [editing, setEditing] = useState<AgentMemoryDto | null>(null);

  const memoriesQuery = useQuery({
    queryKey: agentsKeys.memories(activeScope, categoryFilter, keywordFilter.trim() || null),
    queryFn: ({ signal }) =>
      agentsApi.listMemories(
        {
          scope: activeScope,
          category: categoryFilter ?? null,
          keyword: keywordFilter.trim() || null,
        },
        signal,
      ),
    enabled: open,
  });

  const toolingCatalogQuery = useQuery({
    queryKey: agentsKeys.toolingCatalog,
    queryFn: ({ signal }) => agentsApi.getToolingCatalog(signal).catch(() => null),
    enabled: modalOpen && canManageShared,
    retry: false,
  });

  const moduleOptions = useMemo(() => {
    const keys = new Set<string>([
      'agents',
      'monitoring',
      'audit',
      'jobs',
      'users',
      'roles',
      'departments',
      'expenses',
      'transfers',
      'announcements',
      'notifications',
    ]);
    if (defaultModuleKey) keys.add(defaultModuleKey);
    for (const perm of toolingCatalogQuery.data?.permissions ?? []) {
      if (perm.module) keys.add(perm.module);
    }
    for (const item of memoriesQuery.data ?? []) {
      if (item.moduleKey) keys.add(item.moduleKey);
    }
    return Array.from(keys)
      .sort()
      .map((key) => ({ value: key, label: key }));
  }, [defaultModuleKey, memoriesQuery.data, toolingCatalogQuery.data?.permissions]);

  const permissionOptions = useMemo(() => {
    const codes = new Set<string>();
    for (const perm of toolingCatalogQuery.data?.permissions ?? []) {
      if (perm.code) codes.add(perm.code);
    }
    for (const item of memoriesQuery.data ?? []) {
      if (item.requiredPermission) codes.add(item.requiredPermission);
    }
    return Array.from(codes)
      .sort()
      .map((code) => ({ value: code, label: code }));
  }, [memoriesQuery.data, toolingCatalogQuery.data?.permissions]);

  const invalidateMemories = async () => {
    await qc.invalidateQueries({ queryKey: ['agents', 'memories'] });
  };

  const createMutation = useMutation({
    mutationFn: (input: CreateAgentMemoryInput) => agentsApi.createMemory(input),
    onSuccess: async () => {
      message.success(t('agents.memoriesSavedSuccess'));
      setModalOpen(false);
      setEditing(null);
      form.resetFields();
      await invalidateMemories();
    },
    onError: (err) => {
      message.error(err instanceof ApiError ? err.localizedMessage : t('agents.loadError'));
    },
  });

  const updateMutation = useMutation({
    mutationFn: ({ id, input }: { id: string; input: UpdateAgentMemoryInput }) =>
      agentsApi.updateMemory(id, input),
    onSuccess: async () => {
      message.success(t('agents.memoriesSavedSuccess'));
      setModalOpen(false);
      setEditing(null);
      form.resetFields();
      await invalidateMemories();
    },
    onError: (err) => {
      message.error(err instanceof ApiError ? err.localizedMessage : t('agents.loadError'));
    },
  });

  const deleteMutation = useMutation({
    mutationFn: (id: string) => agentsApi.deleteMemory(id),
    onSuccess: async () => {
      message.success(t('agents.memoriesDeletedSuccess'));
      await invalidateMemories();
    },
    onError: (err) => {
      message.error(err instanceof ApiError ? err.localizedMessage : t('agents.loadError'));
    },
  });

  const categoryOptions = useMemo(
    () => [
      { value: 'Preference', label: t('agents.memoriesCatPreference') },
      { value: 'Fact', label: t('agents.memoriesCatFact') },
      { value: 'Procedure', label: t('agents.memoriesCatProcedure') },
      { value: 'Constraint', label: t('agents.memoriesCatConstraint') },
    ],
    [t],
  );

  const canEditCurrentScope = activeScope === 'User' || canManageShared;

  const openCreate = () => {
    setEditing(null);
    form.resetFields();
    form.setFieldsValue({
      category: 'Fact',
      content: '',
      keywords: '',
      moduleKey: defaultModuleKey ?? '',
      requiredPermission: '',
      importance: 3,
      isPinned: false,
    });
    setModalOpen(true);
  };

  const openEdit = (item: AgentMemoryDto) => {
    setEditing(item);
    form.resetFields();
    form.setFieldsValue({
      category: (item.category as AgentMemoryCategory) || 'Fact',
      content: item.content,
      keywords: item.keywords,
      moduleKey: item.moduleKey ?? '',
      requiredPermission: item.requiredPermission ?? '',
      importance: item.importance,
      isPinned: item.isPinned,
    });
    setModalOpen(true);
  };

  const handleTogglePin = (item: AgentMemoryDto) => {
    updateMutation.mutate({
      id: item.id,
      input: {
        category: item.category,
        content: item.content,
        keywords: item.keywords,
        moduleKey: item.moduleKey,
        requiredPermission: item.requiredPermission,
        importance: item.importance,
        isPinned: !item.isPinned,
        rowVersion: item.rowVersion,
      },
    });
  };

  const handleSave = async () => {
    const values = await form.validateFields();
    if (editing) {
      updateMutation.mutate({
        id: editing.id,
        input: {
          category: values.category,
          content: values.content.trim(),
          keywords: values.keywords?.trim() || null,
          moduleKey: values.moduleKey?.trim() || null,
          requiredPermission:
            activeScope === 'Shared' ? values.requiredPermission?.trim() || null : null,
          importance: values.importance ?? 3,
          isPinned: Boolean(values.isPinned),
          rowVersion: editing.rowVersion,
        },
      });
    } else {
      createMutation.mutate({
        scope: activeScope,
        category: values.category,
        content: values.content.trim(),
        keywords: values.keywords?.trim() || null,
        moduleKey: values.moduleKey?.trim() || null,
        requiredPermission:
          activeScope === 'Shared' ? values.requiredPermission?.trim() || null : null,
        importance: values.importance ?? 3,
        isPinned: Boolean(values.isPinned),
      });
    }
  };

  const items = memoriesQuery.data ?? [];

  return (
    <>
      <Drawer
        open={open}
        onClose={onClose}
        size={560}
        title={t('agents.memoriesDrawerTitle')}
        extra={
          <Space>
            <Button
              size="small"
              icon={<ReloadOutlined />}
              onClick={() => void invalidateMemories()}
            />
            {canEditCurrentScope ? (
              <Button
                size="small"
                type="primary"
                icon={<PlusOutlined />}
                data-testid="agent-memory-add-btn"
                onClick={openCreate}
              >
                {t('agents.memoriesAddBtn')}
              </Button>
            ) : null}
          </Space>
        }
      >
        <Space orientation="vertical" size={12} style={{ width: '100%' }}>
          <Alert type="info" showIcon title={t('agents.memoriesBanner')} />

          <Tabs
            activeKey={activeScope}
            onChange={(key) => setActiveScope(key as AgentMemoryScope)}
            items={[
              { key: 'User', label: t('agents.memoriesTabPersonal') },
              { key: 'Shared', label: t('agents.memoriesTabShared') },
            ]}
          />

          <Space style={{ width: '100%' }} wrap>
            <Input.Search
              allowClear
              value={keywordFilter}
              onChange={(e) => setKeywordFilter(e.target.value)}
              placeholder={t('agents.memoriesFieldKeywords')}
              style={{ width: 250 }}
            />
            <Select
              allowClear
              value={categoryFilter}
              onChange={setCategoryFilter}
              placeholder={t('agents.memoriesFieldCategory')}
              options={categoryOptions}
              style={{ width: 220 }}
            />
          </Space>

          {items.length === 0 && !memoriesQuery.isLoading ? (
            <Empty description={t('agents.memoriesEmpty')} />
          ) : (
            <Space orientation="vertical" size={10} style={{ width: '100%' }}>
              {items.map((item) => (
                <Card
                  key={item.id}
                  size="small"
                  styles={{ body: { padding: '10px 12px' } }}
                  title={
                    <Space size={6} wrap>
                      <Tag color={categoryColor(item.category)}>{item.category}</Tag>
                      <Tag color="gold" icon={<StarFilled />}>
                        P{item.importance}
                      </Tag>
                      {item.isPinned ? <Tag color="magenta">{t('agents.memoriesPinnedTag')}</Tag> : null}
                      {item.moduleKey ? <Tag>{item.moduleKey}</Tag> : null}
                    </Space>
                  }
                  extra={
                    canEditCurrentScope ? (
                      <Space size={4}>
                        <Button
                          size="small"
                          type="text"
                          icon={item.isPinned ? <PushpinFilled style={{ color: '#eb2f96' }} /> : <PushpinOutlined />}
                          onClick={() => handleTogglePin(item)}
                        />
                        <Button
                          size="small"
                          type="text"
                          icon={<EditOutlined />}
                          onClick={() => openEdit(item)}
                        />
                        <Popconfirm
                          title={t('agents.actionDelete')}
                          onConfirm={() => deleteMutation.mutate(item.id)}
                        >
                          <Button size="small" type="text" danger icon={<DeleteOutlined />} />
                        </Popconfirm>
                      </Space>
                    ) : null
                  }
                >
                  <Typography.Paragraph style={{ marginBottom: 4, whiteSpace: 'pre-wrap' }}>
                    {item.content}
                  </Typography.Paragraph>
                  {item.keywords ? (
                    <Typography.Text type="secondary" style={{ fontSize: 11.5 }}>
                      #{item.keywords}
                    </Typography.Text>
                  ) : null}
                </Card>
              ))}
            </Space>
          )}
        </Space>
      </Drawer>

      <Modal
        open={modalOpen}
        title={editing ? t('agents.memoriesEditTitle') : t('agents.memoriesCreateTitle')}
        okText={t('agents.actionSaveTitle')}
        cancelText={t('agents.actionCancel')}
        confirmLoading={createMutation.isPending || updateMutation.isPending}
        onCancel={() => {
          setModalOpen(false);
          setEditing(null);
        }}
        onOk={() => void handleSave()}
      >
        <Form<MemoryFormValues> form={form} layout="vertical">
          <Form.Item
            name="category"
            label={t('agents.memoriesFieldCategory')}
            rules={[{ required: true }]}
          >
            <Select options={categoryOptions} />
          </Form.Item>
          <Form.Item
            name="content"
            label={t('agents.memoriesFieldContent')}
            rules={[{ required: true }]}
          >
            <Input.TextArea rows={3} maxLength={2000} showCount />
          </Form.Item>
          <Form.Item name="keywords" label={t('agents.memoriesFieldKeywords')}>
            <Input maxLength={400} />
          </Form.Item>
          <Form.Item name="moduleKey" label={t('agents.memoriesFieldModule')}>
            <AutoComplete
              allowClear
              options={moduleOptions}
              filterOption={(inputValue, option) =>
                String(option?.value ?? '').toLowerCase().includes(inputValue.toLowerCase())
              }
            />
          </Form.Item>
          {activeScope === 'Shared' ? (
            <Form.Item name="requiredPermission" label={t('agents.workflowsFieldPermission')}>
              <AutoComplete
                allowClear
                options={permissionOptions}
                filterOption={(inputValue, option) =>
                  String(option?.value ?? '').toLowerCase().includes(inputValue.toLowerCase())
                }
                placeholder={t('agents.workflowsFieldPermissionPlaceholder')}
              />
            </Form.Item>
          ) : null}
          <Space size={24}>
            <Form.Item name="importance" label={t('agents.memoriesFieldImportance')}>
              <InputNumber min={1} max={5} />
            </Form.Item>
            <Form.Item
              name="isPinned"
              label={t('agents.memoriesFieldPinned')}
              valuePropName="checked"
            >
              <Switch />
            </Form.Item>
          </Space>
        </Form>
      </Modal>
    </>
  );
};
