import React, { useMemo, useRef, useState } from 'react';
import { PageContainer } from '@ant-design/pro-components/layout';
import {
  Alert,
  App as AntdApp,
  AutoComplete,
  Button,
  Card,
  Col,
  Drawer,
  Empty,
  Form,
  Input,
  InputNumber,
  Modal,
  Popconfirm,
  Row,
  Select,
  Space,
  Statistic,
  Switch,
  Table,
  Tabs,
  Tag,
  Typography,
} from 'antd';
import type { ColumnsType } from 'antd/es/table';
import {
  CopyOutlined,
  DatabaseOutlined,
  DeleteOutlined,
  EditOutlined,
  EyeOutlined,
  FileTextOutlined,
  PlusOutlined,
  ReloadOutlined,
  SearchOutlined,
  SyncOutlined,
  UploadOutlined,
} from '@ant-design/icons';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { ApiError } from '@/api/client';
import { useAuth } from '@/app/providers/AuthContext';
import { useDisplayFormat } from '@/app/providers/UserPreferencesContext';
import { useI18n } from '@/shared/i18n';
import { agentsApi } from '../api';
import { agentsKeys } from '../api/queryKeys';
import type {
  AgentKnowledgeChunkDto,
  AgentKnowledgeCollectionDto,
  AgentKnowledgeDocumentDto,
  AgentKnowledgeSearchHitDto,
  CreateAgentKnowledgeCollectionInput,
  IngestAgentKnowledgeDocumentInput,
  UpdateAgentKnowledgeCollectionInput,
} from '../types';

interface CollectionFormValues {
  slug: string;
  name: string;
  description: string;
  embeddingProviderId?: string | null;
  embeddingModel: string;
  vectorDimensions: number;
  chunkSize: number;
  chunkOverlap: number;
  requiredPermission?: string | null;
  isEnabled: boolean;
}

interface DocumentFormValues {
  title: string;
  content: string;
}

export const AgentKnowledgePage: React.FC = () => {
  const { t } = useI18n();
  const { message } = AntdApp.useApp();
  const { hasPermission } = useAuth();
  const { formatDateTime } = useDisplayFormat();
  const qc = useQueryClient();

  const canManage = hasPermission('agents.manage');
  const [activeTab, setActiveTab] = useState<string>('collections');
  const [collectionForm] = Form.useForm<CollectionFormValues>();
  const [docForm] = Form.useForm<DocumentFormValues>();
  const fileInputRef = useRef<HTMLInputElement | null>(null);

  const [collectionModalOpen, setCollectionModalOpen] = useState(false);
  const [editingCollection, setEditingCollection] = useState<AgentKnowledgeCollectionDto | null>(null);
  const [activeCollection, setActiveCollection] = useState<AgentKnowledgeCollectionDto | null>(null);
  const [docModalOpen, setDocModalOpen] = useState(false);
  const [chunksDoc, setChunksDoc] = useState<AgentKnowledgeDocumentDto | null>(null);

  // Hybrid RRF Search Sandbox state
  const [searchQuery, setSearchQuery] = useState('');
  const [searchCollectionIds, setSearchCollectionIds] = useState<string[]>([]);
  const [searchTopK, setSearchTopK] = useState<number>(6);
  const [searchHits, setSearchHits] = useState<AgentKnowledgeSearchHitDto[] | null>(null);

  const statusQuery = useQuery({
    queryKey: agentsKeys.knowledgeStatus,
    queryFn: ({ signal }) => agentsApi.getKnowledgeStatus(false, signal),
  });

  const collectionsQuery = useQuery({
    queryKey: agentsKeys.knowledgeCollections,
    queryFn: ({ signal }) => agentsApi.listKnowledgeCollections(signal),
  });

  const catalogQuery = useQuery({
    queryKey: agentsKeys.catalog,
    queryFn: ({ signal }) => agentsApi.getCatalog(signal),
    enabled: canManage,
  });

  const toolingCatalogQuery = useQuery({
    queryKey: agentsKeys.toolingCatalog,
    queryFn: ({ signal }) => agentsApi.getToolingCatalog(signal).catch(() => null),
    enabled: canManage && collectionModalOpen,
    retry: false,
  });

  const permissionOptions = useMemo(() => {
    const codes = new Set<string>();
    for (const perm of toolingCatalogQuery.data?.permissions ?? []) {
      if (perm.code) codes.add(perm.code);
    }
    for (const col of collectionsQuery.data ?? []) {
      if (col.requiredPermission) codes.add(col.requiredPermission);
    }
    return Array.from(codes)
      .sort()
      .map((code) => ({ value: code, label: code }));
  }, [collectionsQuery.data, toolingCatalogQuery.data?.permissions]);

  const documentsQuery = useQuery({
    queryKey: agentsKeys.knowledgeDocuments(activeCollection?.id ?? ''),
    queryFn: ({ signal }) => agentsApi.listKnowledgeDocuments(activeCollection!.id, signal),
    enabled: Boolean(activeCollection?.id),
  });

  const chunksQuery = useQuery({
    queryKey: agentsKeys.knowledgeChunks(chunksDoc?.id ?? ''),
    queryFn: ({ signal }) => agentsApi.listKnowledgeChunks(chunksDoc!.id, signal),
    enabled: Boolean(chunksDoc?.id),
  });

  const invalidateKnowledge = async (collectionId?: string) => {
    const tasks: Promise<unknown>[] = [
      qc.invalidateQueries({ queryKey: agentsKeys.knowledgeStatus }),
      qc.invalidateQueries({ queryKey: agentsKeys.knowledgeCollections }),
    ];
    if (collectionId) {
      tasks.push(qc.invalidateQueries({ queryKey: agentsKeys.knowledgeDocuments(collectionId) }));
    }
    await Promise.all(tasks);
  };

  const refreshStatusMutation = useMutation({
    mutationFn: () => agentsApi.getKnowledgeStatus(true),
    onSuccess: (status) => {
      qc.setQueryData(agentsKeys.knowledgeStatus, status);
      void qc.invalidateQueries({ queryKey: agentsKeys.knowledgeCollections });
    },
    onError: (err) => {
      message.error(err instanceof ApiError ? err.localizedMessage : t('agents.loadError'));
    },
  });

  const saveCollectionMutation = useMutation({
    mutationFn: async (values: CollectionFormValues) => {
      if (editingCollection) {
        const input: UpdateAgentKnowledgeCollectionInput = {
          name: values.name.trim(),
          description: values.description?.trim() ?? '',
          embeddingProviderId: values.embeddingProviderId || null,
          embeddingModel: values.embeddingModel.trim(),
          vectorDimensions: values.vectorDimensions,
          chunkSize: values.chunkSize,
          chunkOverlap: values.chunkOverlap,
          requiredPermission: values.requiredPermission?.trim() || null,
          isEnabled: values.isEnabled,
        };
        return agentsApi.updateKnowledgeCollection(editingCollection.id, input);
      }
      const input: CreateAgentKnowledgeCollectionInput = {
        slug: values.slug.trim().toLowerCase(),
        name: values.name.trim(),
        description: values.description?.trim() ?? '',
        embeddingProviderId: values.embeddingProviderId || null,
        embeddingModel: values.embeddingModel.trim(),
        vectorDimensions: values.vectorDimensions,
        chunkSize: values.chunkSize,
        chunkOverlap: values.chunkOverlap,
        requiredPermission: values.requiredPermission?.trim() || null,
        isEnabled: values.isEnabled,
      };
      return agentsApi.createKnowledgeCollection(input);
    },
    onSuccess: async () => {
      message.success(t('agents.knowledgeSavedSuccess'));
      setCollectionModalOpen(false);
      setEditingCollection(null);
      collectionForm.resetFields();
      await invalidateKnowledge();
    },
    onError: (err) => {
      message.error(err instanceof ApiError ? err.localizedMessage : t('agents.loadError'));
    },
  });

  const deleteCollectionMutation = useMutation({
    mutationFn: (id: string) => agentsApi.deleteKnowledgeCollection(id),
    onSuccess: async (_data, id) => {
      message.success(t('agents.knowledgeDeletedSuccess'));
      if (activeCollection?.id === id) {
        setActiveCollection(null);
      }
      await invalidateKnowledge();
    },
    onError: (err) => {
      message.error(err instanceof ApiError ? err.localizedMessage : t('agents.loadError'));
    },
  });

  const syncDiagnosesMutation = useMutation({
    mutationFn: (collectionId: string) => agentsApi.syncKnowledgeDiagnoses(collectionId),
    onSuccess: async (res, collectionId) => {
      message.success(
        t('agents.knowledgeSyncSuccess', {
          synced: res.syncedCount,
          total: res.totalSucceededDiagnoses,
          chunks: res.totalChunksCreated,
        }),
      );
      await invalidateKnowledge(collectionId);
    },
    onError: (err) => {
      message.error(err instanceof ApiError ? err.localizedMessage : t('agents.loadError'));
    },
  });

  const ingestDocMutation = useMutation({
    mutationFn: ({ collectionId, input }: { collectionId: string; input: IngestAgentKnowledgeDocumentInput }) =>
      agentsApi.ingestKnowledgeDocument(collectionId, input),
    onSuccess: async (_doc, vars) => {
      message.success(t('agents.knowledgeDocIngestedSuccess'));
      setDocModalOpen(false);
      docForm.resetFields();
      await invalidateKnowledge(vars.collectionId);
    },
    onError: (err) => {
      message.error(err instanceof ApiError ? err.localizedMessage : t('agents.loadError'));
    },
  });

  const uploadDocMutation = useMutation({
    mutationFn: ({ collectionId, file }: { collectionId: string; file: File }) =>
      agentsApi.uploadKnowledgeDocument(collectionId, file),
    onSuccess: async (_doc, vars) => {
      message.success(t('agents.knowledgeDocIngestedSuccess'));
      await invalidateKnowledge(vars.collectionId);
    },
    onError: (err) => {
      message.error(err instanceof ApiError ? err.localizedMessage : t('agents.loadError'));
    },
  });

  const deleteDocMutation = useMutation({
    mutationFn: (docId: string) => agentsApi.deleteKnowledgeDocument(docId),
    onSuccess: async () => {
      message.success(t('agents.knowledgeDeletedSuccess'));
      await invalidateKnowledge(activeCollection?.id);
    },
    onError: (err) => {
      message.error(err instanceof ApiError ? err.localizedMessage : t('agents.loadError'));
    },
  });

  const searchMutation = useMutation({
    mutationFn: () =>
      agentsApi.searchKnowledge({
        query: searchQuery.trim(),
        collectionIds: searchCollectionIds.length > 0 ? searchCollectionIds : null,
        topK: searchTopK,
      }),
    onSuccess: (hits) => {
      setSearchHits(hits);
    },
    onError: (err) => {
      message.error(err instanceof ApiError ? err.localizedMessage : t('agents.loadError'));
    },
  });

  const openCreateCollection = () => {
    setEditingCollection(null);
    collectionForm.resetFields();
    collectionForm.setFieldsValue({
      slug: '',
      name: '',
      description: '',
      embeddingProviderId: null,
      embeddingModel: 'text-embedding-3-small',
      vectorDimensions: 1536,
      chunkSize: 800,
      chunkOverlap: 120,
      requiredPermission: null,
      isEnabled: true,
    });
    setCollectionModalOpen(true);
  };

  const openEditCollection = (col: AgentKnowledgeCollectionDto) => {
    setEditingCollection(col);
    collectionForm.setFieldsValue({
      slug: col.slug,
      name: col.name,
      description: col.description,
      embeddingProviderId: col.embeddingProviderId,
      embeddingModel: col.embeddingModel,
      vectorDimensions: col.vectorDimensions,
      chunkSize: col.chunkSize,
      chunkOverlap: col.chunkOverlap,
      requiredPermission: col.requiredPermission,
      isEnabled: col.isEnabled,
    });
    setCollectionModalOpen(true);
  };

  const handleSaveCollection = async () => {
    const values = await collectionForm.validateFields();
    saveCollectionMutation.mutate(values);
  };

  const handleIngestDocument = async () => {
    if (!activeCollection) return;
    const values = await docForm.validateFields();
    ingestDocMutation.mutate({
      collectionId: activeCollection.id,
      input: {
        title: values.title.trim(),
        content: values.content,
        sourceType: 'markdown',
      },
    });
  };

  const handleFileChange = (e: React.ChangeEvent<HTMLInputElement>) => {
    const file = e.target.files?.[0];
    e.target.value = '';
    if (!file || !activeCollection) return;
    uploadDocMutation.mutate({ collectionId: activeCollection.id, file });
  };

  const handleCopySql = async (sql: string) => {
    try {
      await navigator.clipboard.writeText(sql);
      message.success(t('common.done'));
    } catch {
      // Ignore clipboard failures in restricted environments
    }
  };

  const providerOptions = useMemo(
    () =>
      (catalogQuery.data?.providers ?? []).map((p) => ({
        label: `${p.name} (${p.providerType})`,
        value: p.id,
      })),
    [catalogQuery.data?.providers],
  );

  const collectionOptions = useMemo(
    () =>
      (collectionsQuery.data ?? []).map((c) => ({
        label: `${c.name} (${c.slug})`,
        value: c.id,
      })),
    [collectionsQuery.data],
  );

  const collectionColumns = useMemo<ColumnsType<AgentKnowledgeCollectionDto>>(
    () => [
      {
        title: t('agents.knowledgeColCollection'),
        dataIndex: 'name',
        key: 'name',
        render: (_val, row) => (
          <div>
            <Space size={6} wrap>
              <DatabaseOutlined />
              <Typography.Text strong>{row.name}</Typography.Text>
              <Typography.Text code style={{ fontSize: 11.5 }}>{row.slug}</Typography.Text>
              <Tag color={row.isEnabled ? 'success' : 'default'}>
                {row.isEnabled ? t('common.enabled') : t('common.disabled')}
              </Tag>
              {row.requiredPermission ? <Tag color="purple">{row.requiredPermission}</Tag> : null}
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
        title: t('agents.knowledgeColEmbedding'),
        key: 'embedding',
        width: 240,
        render: (_val, row) => (
          <Space orientation="vertical" size={0}>
            <Typography.Text style={{ fontSize: 12.5 }}>{row.embeddingModel}</Typography.Text>
            <Typography.Text type="secondary" style={{ fontSize: 11.5 }}>
              {`${row.embeddingProviderName ?? 'Default'} · ${row.vectorDimensions}d`}
            </Typography.Text>
          </Space>
        ),
      },
      {
        title: t('agents.knowledgeColChunking'),
        key: 'chunking',
        width: 140,
        render: (_val, row) => (
          <Typography.Text type="secondary" style={{ fontSize: 12 }}>
            {`${row.chunkSize} / ${row.chunkOverlap}`}
          </Typography.Text>
        ),
      },
      {
        title: t('agents.knowledgeColStats'),
        key: 'stats',
        width: 130,
        align: 'center',
        render: (_val, row) => (
          <Tag color="blue">{`${row.documentCount} / ${row.chunkCount}`}</Tag>
        ),
      },
      {
        title: t('common.updatedAt'),
        dataIndex: 'updatedAtUtc',
        key: 'updatedAtUtc',
        width: 165,
        render: (v: string) => formatDateTime(v),
      },
      {
        title: t('common.actions'),
        key: 'actions',
        width: 290,
        render: (_val, row) => (
          <Space size={4} wrap>
            <Button
              size="small"
              type="primary"
              ghost
              icon={<FileTextOutlined />}
              data-testid={`kb-docs-btn-${row.slug}`}
              onClick={() => setActiveCollection(row)}
            >
              {t('agents.knowledgeDocDrawerTitle')}
            </Button>
            {canManage ? (
              <>
                <Button
                  size="small"
                  icon={<SyncOutlined />}
                  loading={syncDiagnosesMutation.isPending}
                  data-testid={`kb-sync-btn-${row.slug}`}
                  onClick={() => syncDiagnosesMutation.mutate(row.id)}
                >
                  {t('agents.knowledgeSyncDiagnoses')}
                </Button>
                <Button
                  size="small"
                  icon={<EditOutlined />}
                  onClick={() => openEditCollection(row)}
                />
                <Popconfirm
                  title={t('common.delete')}
                  onConfirm={() => deleteCollectionMutation.mutate(row.id)}
                >
                  <Button size="small" danger icon={<DeleteOutlined />} />
                </Popconfirm>
              </>
            ) : null}
          </Space>
        ),
      },
    ],
    // eslint-disable-next-line react-hooks/exhaustive-deps
    [canManage, formatDateTime, syncDiagnosesMutation.isPending, t],
  );

  const documentColumns = useMemo<ColumnsType<AgentKnowledgeDocumentDto>>(
    () => [
      {
        title: t('agents.knowledgeDocTitleLabel'),
        dataIndex: 'title',
        key: 'title',
        render: (_val, row) => (
          <Space orientation="vertical" size={0}>
            <Typography.Text strong>{row.title}</Typography.Text>
            <Space size={6}>
              <Tag>{row.sourceType}</Tag>
              <Tag color={row.status === 'Ready' || row.status === 'Indexed' ? 'success' : row.status === 'Failed' ? 'error' : 'processing'}>
                {row.status}
              </Tag>
              <Typography.Text type="secondary" style={{ fontSize: 11.5 }}>
                {t('agents.knowledgeChunksCount', { count: row.chunkCount })}
              </Typography.Text>
            </Space>
          </Space>
        ),
      },
      {
        title: t('common.updatedAt'),
        dataIndex: 'updatedAtUtc',
        key: 'updatedAtUtc',
        width: 165,
        render: (v: string) => formatDateTime(v),
      },
      {
        title: t('common.actions'),
        key: 'actions',
        width: 165,
        render: (_val, row) => (
          <Space size={4}>
            <Button
              size="small"
              icon={<EyeOutlined />}
              onClick={() => setChunksDoc(row)}
            >
              {t('agents.knowledgeViewChunks')}
            </Button>
            {canManage ? (
              <Popconfirm
                title={t('common.delete')}
                onConfirm={() => deleteDocMutation.mutate(row.id)}
              >
                <Button size="small" danger icon={<DeleteOutlined />} />
              </Popconfirm>
            ) : null}
          </Space>
        ),
      },
    ],
    // eslint-disable-next-line react-hooks/exhaustive-deps
    [canManage, formatDateTime, t],
  );

  const status = statusQuery.data;
  const isPgVector = status?.vectorEngineMode === 'pgvector_hnsw';

  return (
    <PageContainer
      title={t('agents.knowledgeTitle')}
      subTitle={t('agents.knowledgeSubtitle')}
      extra={[
        <Button
          key="refresh"
          icon={<ReloadOutlined />}
          loading={refreshStatusMutation.isPending}
          onClick={() => refreshStatusMutation.mutate()}
        >
          {t('common.refresh')}
        </Button>,
        ...(canManage
          ? [
              <Button
                key="create"
                type="primary"
                icon={<PlusOutlined />}
                data-testid="kb-create-collection-btn"
                onClick={openCreateCollection}
              >
                {t('agents.knowledgeCreateCollection')}
              </Button>,
            ]
          : []),
      ]}
    >
      <Space orientation="vertical" style={{ width: '100%' }} size={16}>
        {status ? (
          <Card size="small" data-testid="kb-status-card">
            <Space orientation="vertical" style={{ width: '100%' }} size={12}>
              {status.isConnected && status.isPhysicallyIsolated ? (
                <Alert
                  type="success"
                  showIcon
                  title={t('agents.knowledgeIsolationOk', {
                    host: status.host ?? 'localhost',
                    db: status.databaseName ?? '-',
                  })}
                  description={
                    <Space wrap size={8} style={{ marginTop: 4 }}>
                      <Tag color={isPgVector ? 'green' : 'blue'}>
                        {isPgVector
                          ? t('agents.knowledgeEnginePgVector')
                          : t('agents.knowledgeEngineSimd')}
                      </Tag>
                      {status.dbaEnablePgVectorSql && !isPgVector ? (
                        <Space size={4}>
                          <Typography.Text type="secondary" style={{ fontSize: 12 }}>
                            {t('agents.knowledgeDbaSqlHint')}
                          </Typography.Text>
                          <Typography.Text code style={{ fontSize: 11.5 }}>
                            {status.dbaEnablePgVectorSql}
                          </Typography.Text>
                          <Button
                            size="small"
                            type="text"
                            icon={<CopyOutlined />}
                            onClick={() => void handleCopySql(status.dbaEnablePgVectorSql!)}
                          />
                        </Space>
                      ) : null}
                    </Space>
                  }
                />
              ) : (
                <Alert
                  type="warning"
                  showIcon
                  title={t('agents.knowledgeIsolationWarn', {
                    message: status.errorMessage ?? status.errorCode ?? t('agents.knowledgeStatusUnavailable'),
                  })}
                />
              )}

              <Row gutter={16}>
                <Col xs={8}>
                  <Statistic title={t('agents.knowledgeColCollection')} value={status.collectionCount} />
                </Col>
                <Col xs={8}>
                  <Statistic title={t('agents.knowledgeDocTitleLabel')} value={status.documentCount} />
                </Col>
                <Col xs={8}>
                  <Statistic title={t('agents.knowledgeColStats')} value={status.chunkCount} />
                </Col>
              </Row>
            </Space>
          </Card>
        ) : null}

        <Card styles={{ body: { paddingTop: 8 } }}>
          <Tabs
            activeKey={activeTab}
            onChange={setActiveTab}
            items={[
              {
                key: 'collections',
                label: `${t('agents.knowledgeTabCollections')} (${collectionsQuery.data?.length ?? 0})`,
                children: (
                  <Table<AgentKnowledgeCollectionDto>
                    rowKey="id"
                    loading={collectionsQuery.isLoading}
                    columns={collectionColumns}
                    dataSource={collectionsQuery.data ?? []}
                    pagination={false}
                  />
                ),
              },
              {
                key: 'sandbox',
                label: t('agents.knowledgeTabSandbox'),
                children: (
                  <Space orientation="vertical" style={{ width: '100%' }} size={14}>
                    <Space style={{ width: '100%' }} wrap align="start">
                      <Input
                        value={searchQuery}
                        onChange={(e) => setSearchQuery(e.target.value)}
                        onPressEnter={() => {
                          if (searchQuery.trim()) searchMutation.mutate();
                        }}
                        placeholder={t('agents.knowledgeSearchPlaceholder')}
                        style={{ minWidth: 360, flex: 1 }}
                        data-testid="kb-search-input"
                      />
                      <Select
                        mode="multiple"
                        allowClear
                        value={searchCollectionIds}
                        onChange={setSearchCollectionIds}
                        options={collectionOptions}
                        placeholder={t('agents.definitionsSelectKnowledgePlaceholder')}
                        style={{ minWidth: 220 }}
                      />
                      <InputNumber
                        min={1}
                        max={20}
                        value={searchTopK}
                        onChange={(v) => setSearchTopK(v ?? 6)}
                        prefix="TopK"
                        style={{ width: 110 }}
                      />
                      <Button
                        type="primary"
                        icon={<SearchOutlined />}
                        disabled={!searchQuery.trim()}
                        loading={searchMutation.isPending}
                        data-testid="kb-search-btn"
                        onClick={() => searchMutation.mutate()}
                      >
                        {t('agents.knowledgeSearchBtn')}
                      </Button>
                    </Space>

                    {searchHits === null ? null : searchHits.length === 0 ? (
                      <Empty description={t('agents.knowledgeSearchEmpty')} />
                    ) : (
                      <Space orientation="vertical" style={{ width: '100%' }} size={10}>
                        {searchHits.map((hit) => (
                          <Card
                            key={hit.chunkId}
                            size="small"
                            data-testid={`kb-hit-${hit.chunkId}`}
                            title={
                              <Space wrap size={6}>
                                <Typography.Text strong>{hit.documentTitle}</Typography.Text>
                                <Tag color="blue">{hit.collectionName}</Tag>
                                <Tag>{`#${hit.chunkIndex}`}</Tag>
                              </Space>
                            }
                            extra={
                              <Space size={6}>
                                <Tag color="purple">
                                  {t('agents.knowledgeScoreRrf', { score: hit.rrfScore.toFixed(4) })}
                                </Tag>
                                {hit.vectorSimilarity !== null ? (
                                  <Tag color="green">
                                    {t('agents.knowledgeScoreVec', { score: hit.vectorSimilarity.toFixed(3) })}
                                  </Tag>
                                ) : null}
                                {hit.keywordScore !== null ? (
                                  <Tag color="gold">
                                    {t('agents.knowledgeScoreKw', { score: hit.keywordScore.toFixed(3) })}
                                  </Tag>
                                ) : null}
                              </Space>
                            }
                          >
                            <Typography.Paragraph
                              style={{ marginBottom: 0, whiteSpace: 'pre-wrap', fontSize: 13 }}
                            >
                              {hit.content}
                            </Typography.Paragraph>
                          </Card>
                        ))}
                      </Space>
                    )}
                  </Space>
                ),
              },
            ]}
          />
        </Card>
      </Space>

      <Modal
        open={collectionModalOpen}
        destroyOnHidden
        title={
          editingCollection
            ? t('agents.knowledgeEditCollection')
            : t('agents.knowledgeCreateCollection')
        }
        confirmLoading={saveCollectionMutation.isPending}
        onCancel={() => setCollectionModalOpen(false)}
        onOk={() => void handleSaveCollection()}
        width={620}
      >
        <Form form={collectionForm} layout="vertical">
          <Row gutter={12}>
            <Col span={12}>
              <Form.Item
                name="slug"
                label={t('agents.knowledgeFieldSlug')}
                rules={[{ required: true }]}
              >
                <Input
                  disabled={Boolean(editingCollection)}
                  placeholder={t('agents.knowledgeSlugPlaceholder')}
                />
              </Form.Item>
            </Col>
            <Col span={12}>
              <Form.Item
                name="name"
                label={t('agents.knowledgeFieldName')}
                rules={[{ required: true }]}
              >
                <Input />
              </Form.Item>
            </Col>
          </Row>
          <Form.Item name="description" label={t('agents.knowledgeFieldDesc')}>
            <Input.TextArea rows={2} />
          </Form.Item>
          <Row gutter={12}>
            <Col span={12}>
              <Form.Item name="embeddingProviderId" label={t('agents.knowledgeFieldProvider')}>
                <Select allowClear options={providerOptions} />
              </Form.Item>
            </Col>
            <Col span={12}>
              <Form.Item
                name="embeddingModel"
                label={t('agents.knowledgeFieldModel')}
                rules={[{ required: true }]}
              >
                <Input placeholder={t('agents.knowledgeModelPlaceholder')} />
              </Form.Item>
            </Col>
          </Row>
          <Row gutter={12}>
            <Col span={8}>
              <Form.Item name="vectorDimensions" label={t('agents.knowledgeFieldDims')}>
                <InputNumber min={64} max={4096} style={{ width: '100%' }} />
              </Form.Item>
            </Col>
            <Col span={8}>
              <Form.Item name="chunkSize" label={t('agents.knowledgeFieldChunkSize')}>
                <InputNumber min={100} max={4000} style={{ width: '100%' }} />
              </Form.Item>
            </Col>
            <Col span={8}>
              <Form.Item name="chunkOverlap" label={t('agents.knowledgeFieldChunkOverlap')}>
                <InputNumber min={0} max={1000} style={{ width: '100%' }} />
              </Form.Item>
            </Col>
          </Row>
          <Row gutter={12}>
            <Col span={16}>
              <Form.Item name="requiredPermission" label={t('agents.knowledgeFieldPermission')}>
                <AutoComplete
                  allowClear
                  options={permissionOptions}
                  filterOption={(inputValue, option) =>
                    String(option?.value ?? '').toLowerCase().includes(inputValue.toLowerCase())
                  }
                  placeholder={t('agents.knowledgePermissionPlaceholder')}
                />
              </Form.Item>
            </Col>
            <Col span={8}>
              <Form.Item name="isEnabled" label={t('common.status')} valuePropName="checked">
                <Switch />
              </Form.Item>
            </Col>
          </Row>
        </Form>
      </Modal>

      <Drawer
        open={Boolean(activeCollection)}
        onClose={() => setActiveCollection(null)}
        size={760}
        destroyOnHidden
        title={`${t('agents.knowledgeDocDrawerTitle')}${activeCollection ? ` · ${activeCollection.name}` : ''}`}
        extra={
          canManage && activeCollection ? (
            <Space>
              <input
                ref={fileInputRef}
                type="file"
                accept=".md,.txt,.json,.log"
                style={{ display: 'none' }}
                onChange={handleFileChange}
              />
              <Button
                size="small"
                icon={<UploadOutlined />}
                loading={uploadDocMutation.isPending}
                onClick={() => fileInputRef.current?.click()}
              >
                {t('agents.knowledgeUploadFile')}
              </Button>
              <Button
                size="small"
                type="primary"
                icon={<PlusOutlined />}
                data-testid="kb-add-doc-btn"
                onClick={() => {
                  docForm.resetFields();
                  setDocModalOpen(true);
                }}
              >
                {t('agents.knowledgeAddDoc')}
              </Button>
            </Space>
          ) : null
        }
      >
        <Table<AgentKnowledgeDocumentDto>
          rowKey="id"
          loading={documentsQuery.isLoading}
          columns={documentColumns}
          dataSource={documentsQuery.data ?? []}
          pagination={{ pageSize: 15, hideOnSinglePage: true }}
        />
      </Drawer>

      <Modal
        open={docModalOpen}
        destroyOnHidden
        title={t('agents.knowledgeAddDoc')}
        confirmLoading={ingestDocMutation.isPending}
        onCancel={() => setDocModalOpen(false)}
        onOk={() => void handleIngestDocument()}
        width={640}
      >
        <Form form={docForm} layout="vertical">
          <Form.Item
            name="title"
            label={t('agents.knowledgeDocTitleLabel')}
            rules={[{ required: true }]}
          >
            <Input />
          </Form.Item>
          <Form.Item
            name="content"
            label={t('agents.knowledgeDocContentLabel')}
            rules={[{ required: true }]}
          >
            <Input.TextArea rows={10} />
          </Form.Item>
        </Form>
      </Modal>

      <Modal
        open={Boolean(chunksDoc)}
        destroyOnHidden
        footer={null}
        title={`${t('agents.knowledgeChunksModalTitle')}${chunksDoc ? ` · ${chunksDoc.title}` : ''}`}
        onCancel={() => setChunksDoc(null)}
        width={720}
      >
        <Table<AgentKnowledgeChunkDto>
          rowKey="id"
          size="small"
          loading={chunksQuery.isLoading}
          dataSource={chunksQuery.data ?? []}
          pagination={{ pageSize: 10, hideOnSinglePage: true }}
          columns={[
            {
              title: '#',
              dataIndex: 'chunkIndex',
              key: 'chunkIndex',
              width: 55,
            },
            {
              title: t('agents.knowledgeDocContentLabel'),
              dataIndex: 'content',
              key: 'content',
              render: (text: string) => (
                <Typography.Paragraph style={{ marginBottom: 0, whiteSpace: 'pre-wrap', fontSize: 12.5 }}>
                  {text}
                </Typography.Paragraph>
              ),
            },
            {
              title: t('agents.knowledgeColEmbedding'),
              key: 'meta',
              width: 135,
              render: (_v, row) => (
                <Space orientation="vertical" size={2}>
                  <Tag color={row.hasEmbedding ? 'green' : 'default'}>
                    {row.hasEmbedding
                      ? `${row.embeddingDimensions}d`
                      : t('agents.knowledgeKeywordOnlyTag')}
                  </Tag>
                  <Typography.Text type="secondary" style={{ fontSize: 11 }}>
                    {t('agents.knowledgeTokenCount', { count: row.tokenCount })}
                  </Typography.Text>
                </Space>
              ),
            },
          ]}
        />
      </Modal>
    </PageContainer>
  );
};

export default AgentKnowledgePage;
