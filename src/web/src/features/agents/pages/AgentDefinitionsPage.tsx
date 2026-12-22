import React, { useMemo, useRef, useState } from 'react';
import { PageContainer } from '@ant-design/pro-components/layout';
import {
  Alert,
  App as AntdApp,
  Button,
  Card,
  Dropdown,
  Input,
  Modal,
  Popconfirm,
  Radio,
  Select,
  Space,
  Table,
  Tag,
  Tooltip,
  Typography,
} from 'antd';
import type { ColumnsType } from 'antd/es/table';
import {
  CopyOutlined,
  DeleteOutlined,
  DownloadOutlined,
  EditOutlined,
  HistoryOutlined,
  MoreOutlined,
  PlayCircleOutlined,
  PlusOutlined,
  ReloadOutlined,
  RollbackOutlined,
  UploadOutlined,
} from '@ant-design/icons';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import dayjs from 'dayjs';
import { useNavigate } from 'react-router-dom';
import { ApiError } from '@/api/client';
import { useI18n } from '@/shared/i18n';
import { renderMenuIcon } from '@/shared/utils/iconRegistry';
import { agentsApi } from '../api';
import { agentsKeys } from '../api/queryKeys';
import { AgentDefinitionFormDrawer } from '../components/AgentDefinitionFormDrawer';
import { AgentDefinitionRevisionsDrawer } from '../components/AgentDefinitionRevisionsDrawer';
import type {
  AgentDefinitionDetailDto,
  AgentDefinitionExportDto,
  AgentDefinitionSummaryDto,
  CreateAgentDefinitionInput,
  UpdateAgentDefinitionInput,
} from '../types';

const { Text } = Typography;

export const AgentDefinitionsPage: React.FC = () => {
  const { t } = useI18n();
  const { message } = AntdApp.useApp();
  const navigate = useNavigate();
  const qc = useQueryClient();

  const [keyword, setKeyword] = useState('');
  const [sourceFilter, setSourceFilter] = useState<'all' | 'builtin' | 'custom'>('all');
  const [statusFilter, setStatusFilter] = useState<'all' | 'enabled' | 'disabled'>('all');

  const [drawerOpen, setDrawerOpen] = useState(false);
  const [editingDetail, setEditingDetail] = useState<AgentDefinitionDetailDto | null>(null);
  const [revisionsTarget, setRevisionsTarget] = useState<AgentDefinitionSummaryDto | null>(null);

  const [importModalOpen, setImportModalOpen] = useState(false);
  const [importJsonText, setImportJsonText] = useState('');
  const [importMode, setImportMode] = useState<'create' | 'overwrite'>('create');
  const [importOverrideSlug, setImportOverrideSlug] = useState('');
  const [importOverrideName, setImportOverrideName] = useState('');
  const importFileRef = useRef<HTMLInputElement | null>(null);

  const definitionsQuery = useQuery({
    queryKey: agentsKeys.definitions,
    queryFn: ({ signal }) => agentsApi.listDefinitions(signal),
  });

  const toolingCatalogQuery = useQuery({
    queryKey: agentsKeys.toolingCatalog,
    queryFn: ({ signal }) => agentsApi.getToolingCatalog(signal),
  });

  const invalidateAll = async () => {
    await Promise.all([
      qc.invalidateQueries({ queryKey: agentsKeys.definitions }),
      qc.invalidateQueries({ queryKey: agentsKeys.toolingCatalog }),
      qc.invalidateQueries({ queryKey: agentsKeys.catalog }),
    ]);
  };

  const createMutation = useMutation({
    mutationFn: (input: CreateAgentDefinitionInput) => agentsApi.createDefinition(input),
    onSuccess: async () => {
      message.success(t('agents.definitionsCreateSuccess'));
      setDrawerOpen(false);
      setEditingDetail(null);
      await invalidateAll();
    },
    onError: (err) => {
      message.error(err instanceof ApiError ? err.localizedMessage : t('agents.loadError'));
    },
  });

  const updateMutation = useMutation({
    mutationFn: ({ id, input }: { id: string; input: UpdateAgentDefinitionInput }) =>
      agentsApi.updateDefinition(id, input),
    onSuccess: async () => {
      message.success(t('agents.definitionsUpdateSuccess'));
      setDrawerOpen(false);
      setEditingDetail(null);
      await invalidateAll();
    },
    onError: (err) => {
      message.error(err instanceof ApiError ? err.localizedMessage : t('agents.loadError'));
    },
  });

  const cloneMutation = useMutation({
    mutationFn: (id: string) => agentsApi.cloneDefinition(id),
    onSuccess: async (cloned) => {
      message.success(t('agents.definitionsCloneSuccess', { name: cloned.displayName }));
      await invalidateAll();
    },
    onError: (err) => {
      message.error(err instanceof ApiError ? err.localizedMessage : t('agents.loadError'));
    },
  });

  const resetMutation = useMutation({
    mutationFn: ({ id, rowVersion }: { id: string; rowVersion: string }) =>
      agentsApi.resetBuiltInDefinition(id, { rowVersion }),
    onSuccess: async () => {
      message.success(t('agents.definitionsResetSuccess'));
      await invalidateAll();
    },
    onError: (err) => {
      message.error(err instanceof ApiError ? err.localizedMessage : t('agents.loadError'));
    },
  });

  const deleteMutation = useMutation({
    mutationFn: (id: string) => agentsApi.deleteDefinition(id),
    onSuccess: async () => {
      message.success(t('agents.definitionsDeleteSuccess'));
      await invalidateAll();
    },
    onError: (err) => {
      message.error(err instanceof ApiError ? err.localizedMessage : t('agents.loadError'));
    },
  });

  const rollbackMutation = useMutation({
    mutationFn: ({
      id,
      targetVersion,
      rowVersion,
    }: {
      id: string;
      targetVersion: number;
      rowVersion: string;
    }) => agentsApi.rollbackDefinition(id, targetVersion, { rowVersion }),
    onSuccess: async (updated) => {
      message.success(t('agents.definitionsRollbackSuccess', { version: updated.currentVersion }));
      setRevisionsTarget(null);
      await invalidateAll();
    },
    onError: (err) => {
      message.error(err instanceof ApiError ? err.localizedMessage : t('agents.loadError'));
    },
  });

  const importMutation = useMutation({
    mutationFn: async () => {
      let parsed: AgentDefinitionExportDto;
      try {
        parsed = JSON.parse(importJsonText) as AgentDefinitionExportDto;
      } catch {
        throw new Error(t('agents.definitionsImportInvalidJson'));
      }
      return agentsApi.importDefinition({
        definition: parsed,
        mode: importMode,
        overrideSlug: importOverrideSlug.trim() || null,
        overrideDisplayName: importOverrideName.trim() || null,
      });
    },
    onSuccess: async (result) => {
      message.success(
        result.overwritten
          ? t('agents.definitionsImportOverwrittenSuccess', { name: result.definition.displayName })
          : t('agents.definitionsImportCreatedSuccess', { name: result.definition.displayName }),
      );
      if (result.warnings.length > 0) {
        message.warning(result.warnings.join('; '));
      }
      setImportModalOpen(false);
      setImportJsonText('');
      setImportOverrideSlug('');
      setImportOverrideName('');
      await invalidateAll();
    },
    onError: (err) => {
      if (err instanceof ApiError) {
        message.error(err.localizedMessage);
      } else if (err instanceof Error) {
        message.error(err.message);
      } else {
        message.error(t('agents.loadError'));
      }
    },
  });

  const handleOpenEdit = async (row: AgentDefinitionSummaryDto) => {
    try {
      const detail = await agentsApi.getDefinition(row.id);
      setEditingDetail(detail);
      setDrawerOpen(true);
    } catch (err) {
      message.error(err instanceof ApiError ? err.localizedMessage : t('agents.loadError'));
    }
  };

  const handleExport = async (row: AgentDefinitionSummaryDto) => {
    try {
      const exported = await agentsApi.exportDefinition(row.id);
      const text = JSON.stringify(exported, null, 2);
      const blob = new Blob([text], { type: 'application/json;charset=utf-8' });
      const url = URL.createObjectURL(blob);
      const anchor = document.createElement('a');
      anchor.href = url;
      anchor.download = `agent-${exported.slug}.json`;
      anchor.click();
      URL.revokeObjectURL(url);
      message.success(t('agents.definitionsExportSuccess', { slug: exported.slug }));
    } catch (err) {
      message.error(err instanceof ApiError ? err.localizedMessage : t('agents.loadError'));
    }
  };

  const filteredRows = useMemo(() => {
    const q = keyword.trim().toLowerCase();
    return (definitionsQuery.data ?? []).filter((row) => {
      if (sourceFilter === 'builtin' && !row.isBuiltIn) return false;
      if (sourceFilter === 'custom' && row.isBuiltIn) return false;
      if (statusFilter === 'enabled' && !row.isEnabled) return false;
      if (statusFilter === 'disabled' && row.isEnabled) return false;
      if (!q) return true;
      return (
        row.displayName.toLowerCase().includes(q)
        || row.slug.toLowerCase().includes(q)
        || row.description.toLowerCase().includes(q)
        || row.category.toLowerCase().includes(q)
      );
    });
  }, [definitionsQuery.data, keyword, sourceFilter, statusFilter]);

  const columns: ColumnsType<AgentDefinitionSummaryDto> = [
    {
      title: t('agents.definitionsColName'),
      key: 'name',
      width: 280,
      render: (_, row) => (
        <Space align="start" size={10}>
          <span style={{ fontSize: 18, marginTop: 2 }}>
            {renderMenuIcon(row.icon) ?? renderMenuIcon('RobotOutlined')}
          </span>
          <div>
            <Space size={6} wrap>
              <Text strong>{row.displayName}</Text>
              <Tag color={row.isBuiltIn ? 'blue' : 'purple'}>
                {row.isBuiltIn ? t('agents.definitionsBuiltInTag') : t('agents.definitionsCustomTag')}
              </Tag>
              <Tag>{row.category}</Tag>
            </Space>
            <div>
              <Text code style={{ fontSize: 11.5 }}>{row.slug}</Text>
              <Text type="secondary" style={{ fontSize: 11.5, marginLeft: 8 }}>
                v{row.currentVersion}
              </Text>
            </div>
            <Text type="secondary" style={{ fontSize: 12 }} ellipsis={{ tooltip: row.description }}>
              {row.description}
            </Text>
          </div>
        </Space>
      ),
    },
    {
      title: t('agents.definitionsColBindings'),
      key: 'bindings',
      width: 240,
      render: (_, row) => (
        <Space size={[4, 4]} wrap>
          <Tag color="geekblue">
            {t('agents.definitionsToolsBadge', { count: row.allowedBuiltinToolCount })}
          </Tag>
          <Tag color={row.mcpBindingMode === 'None' ? 'default' : 'cyan'}>
            {t('agents.definitionsMcpBadge', {
              value:
                row.mcpBindingMode === 'All'
                  ? t('agents.definitionsModeAll')
                  : row.mcpBindingMode === 'Selected'
                    ? String(row.allowedMcpServerCount)
                    : t('agents.definitionsModeNone'),
            })}
          </Tag>
          <Tag color={row.skillBindingMode === 'None' ? 'default' : 'green'}>
            {t('agents.definitionsSkillsShort')}: {row.skillBindingMode === 'All'
              ? t('agents.definitionsModeAll')
              : row.skillBindingMode === 'Selected'
                ? row.allowedSkillCount
                : t('agents.definitionsModeNone')}
          </Tag>
          {row.subAgentCount > 0 && (
            <Tag color="gold">
              {t('agents.definitionsSubAgentsBadge', { count: row.subAgentCount })}
            </Tag>
          )}
          {row.knowledgeBindingMode && row.knowledgeBindingMode !== 'None' && (
            <Tag color="magenta">
              {t('agents.definitionsKnowledgeBadge', {
                value:
                  row.knowledgeBindingMode === 'All'
                    ? t('agents.definitionsModeAll')
                    : String(row.allowedKnowledgeCollectionCount ?? 0),
              })}
            </Tag>
          )}
          {row.allowLongTermMemory !== false && (
            <Tag color="lime">{t('agents.definitionsMemoryTag')}</Tag>
          )}
        </Space>
      ),
    },
    {
      title: t('agents.definitionsColDefaults'),
      key: 'defaults',
      width: 200,
      render: (_, row) => (
        <Space orientation="vertical" size={2}>
          <Text style={{ fontSize: 12 }}>
            {row.defaultProviderName
              ? `${row.defaultProviderName} · ${row.defaultModel ?? '-'}`
              : t('agents.definitionsInheritGlobalProvider')}
          </Text>
          {row.defaultReasoningEffort && (
            <Tag style={{ width: 'fit-content' }}>
              {t('agents.reasoningEffortLabel')}: {t(`agents.reasoningEffort.${row.defaultReasoningEffort}`)}
            </Tag>
          )}
        </Space>
      ),
    },
    {
      title: t('agents.definitionsColStatus'),
      key: 'status',
      width: 140,
      render: (_, row) => (
        <Space orientation="vertical" size={2}>
          <Tag color={row.isEnabled ? 'success' : 'default'}>
            {row.isEnabled
              ? t('agents.definitionsStatusEnabled')
              : t('agents.definitionsStatusDisabled')}
          </Tag>
          <Text type="secondary" style={{ fontSize: 11.5 }}>
            {t('agents.definitionsSessionCount', { count: row.sessionCount })}
          </Text>
          <Text type="secondary" style={{ fontSize: 11 }}>
            {dayjs(row.updatedAtUtc).format('YYYY-MM-DD HH:mm')}
          </Text>
        </Space>
      ),
    },
    {
      title: t('agents.providersColActions'),
      key: 'actions',
      width: 230,
      render: (_, row) => (
        <Space size={4} wrap>
          <Tooltip title={t('agents.definitionsActionTryRun')}>
            <Button
              size="small"
              type="primary"
              ghost
              icon={<PlayCircleOutlined />}
              disabled={!row.isEnabled}
              data-testid={`agent-def-try-${row.slug}`}
              onClick={() => navigate(`/agents?agent=${encodeURIComponent(row.slug)}`)}
            >
              {t('agents.definitionsActionTryRunShort')}
            </Button>
          </Tooltip>

          <Button
            size="small"
            icon={<EditOutlined />}
            data-testid={`agent-def-edit-${row.slug}`}
            onClick={() => {
              void handleOpenEdit(row);
            }}
          >
            {t('agents.providersActionEdit')}
          </Button>

          <Tooltip title={t('agents.definitionsActionRevisions')}>
            <Button
              size="small"
              icon={<HistoryOutlined />}
              data-testid={`agent-def-revisions-${row.slug}`}
              onClick={() => setRevisionsTarget(row)}
            />
          </Tooltip>

          <Dropdown
            menu={{
              items: [
                {
                  key: 'clone',
                  icon: <CopyOutlined />,
                  label: t('agents.definitionsActionClone'),
                  onClick: () => cloneMutation.mutate(row.id),
                },
                {
                  key: 'export',
                  icon: <DownloadOutlined />,
                  label: t('agents.definitionsActionExport'),
                  onClick: () => {
                    void handleExport(row);
                  },
                },
                ...(row.isBuiltIn
                  ? [
                      {
                        key: 'reset',
                        icon: <RollbackOutlined />,
                        label: t('agents.definitionsActionResetBuiltIn'),
                        onClick: () => {
                          Modal.confirm({
                            title: t('agents.definitionsResetConfirm', { name: row.displayName }),
                            onOk: () =>
                              resetMutation.mutateAsync({
                                id: row.id,
                                rowVersion: row.rowVersion,
                              }),
                          });
                        },
                      },
                    ]
                  : []),
              ],
            }}
          >
            <Button size="small" icon={<MoreOutlined />} aria-label={t('agents.definitionsMoreActions')} />
          </Dropdown>

          {!row.isBuiltIn && (
            <Popconfirm
              title={t('agents.definitionsDeleteConfirm', { name: row.displayName })}
              onConfirm={() => deleteMutation.mutate(row.id)}
            >
              <Button
                size="small"
                danger
                icon={<DeleteOutlined />}
                data-testid={`agent-def-delete-${row.slug}`}
              />
            </Popconfirm>
          )}
        </Space>
      ),
    },
  ];

  return (
    <PageContainer
      title={t('agents.definitionsTitle')}
      subTitle={t('agents.definitionsSubtitle')}
      extra={[
        <Button
          key="refresh"
          icon={<ReloadOutlined />}
          onClick={() => {
            void definitionsQuery.refetch();
            void toolingCatalogQuery.refetch();
          }}
        >
          {t('agents.actionRefresh')}
        </Button>,
        <Button
          key="import"
          icon={<UploadOutlined />}
          data-testid="agent-def-import-btn"
          onClick={() => setImportModalOpen(true)}
        >
          {t('agents.definitionsActionImport')}
        </Button>,
        <Button
          key="create"
          type="primary"
          icon={<PlusOutlined />}
          data-testid="agent-def-create-btn"
          onClick={() => {
            setEditingDetail(null);
            setDrawerOpen(true);
          }}
        >
          {t('agents.definitionsActionCreate')}
        </Button>,
      ]}
    >
      <Space orientation="vertical" size="middle" style={{ width: '100%' }}>
        <Alert type="info" showIcon title={t('agents.definitionsPolicyBanner')} />

      <Card size="small">
        <Space style={{ marginBottom: 12 }} wrap>
          <Input.Search
            allowClear
            style={{ width: 260 }}
            value={keyword}
            placeholder={t('agents.definitionsSearchPlaceholder')}
            onChange={(e) => setKeyword(e.target.value)}
          />
          <Select
            style={{ width: 130 }}
            value={sourceFilter}
            onChange={setSourceFilter}
            options={[
              { value: 'all', label: t('agents.definitionsFilterSourceAll') },
              { value: 'builtin', label: t('agents.definitionsBuiltInTag') },
              { value: 'custom', label: t('agents.definitionsCustomTag') },
            ]}
          />
          <Select
            style={{ width: 130 }}
            value={statusFilter}
            onChange={setStatusFilter}
            options={[
              { value: 'all', label: t('agents.definitionsFilterStatusAll') },
              { value: 'enabled', label: t('agents.definitionsStatusEnabled') },
              { value: 'disabled', label: t('agents.definitionsStatusDisabled') },
            ]}
          />
        </Space>

        <Table<AgentDefinitionSummaryDto>
          rowKey="id"
          loading={definitionsQuery.isLoading}
          dataSource={filteredRows}
          columns={columns}
          pagination={false}
          scroll={{ x: 980 }}
        />
      </Card>

      <AgentDefinitionFormDrawer
        open={drawerOpen}
        editing={editingDetail}
        catalog={toolingCatalogQuery.data}
        saving={createMutation.isPending || updateMutation.isPending}
        onClose={() => {
          setDrawerOpen(false);
          setEditingDetail(null);
        }}
        onCreate={async (input) => {
          await createMutation.mutateAsync(input);
        }}
        onUpdate={async (id, input) => {
          await updateMutation.mutateAsync({ id, input });
        }}
      />

      <AgentDefinitionRevisionsDrawer
        target={revisionsTarget}
        rollingBack={rollbackMutation.isPending}
        onClose={() => setRevisionsTarget(null)}
        onRollback={async (id, targetVersion, rowVersion) => {
          await rollbackMutation.mutateAsync({ id, targetVersion, rowVersion });
        }}
      />

      <Modal
        title={t('agents.definitionsImportTitle')}
        open={importModalOpen}
        width={620}
        okText={t('agents.definitionsActionImportConfirm')}
        cancelText={t('agents.actionCancel')}
        confirmLoading={importMutation.isPending}
        okButtonProps={{ disabled: !importJsonText.trim() }}
        onCancel={() => setImportModalOpen(false)}
        onOk={() => {
          importMutation.mutate();
        }}
      >
        <Space orientation="vertical" size="middle" style={{ width: '100%' }}>
          <input
            ref={importFileRef}
            type="file"
            accept=".json,application/json"
            style={{ display: 'none' }}
            onChange={(e) => {
              const file = e.target.files?.[0];
              e.target.value = '';
              if (!file) return;
              void file.text().then((text) => setImportJsonText(text));
            }}
          />

          <Space wrap>
            <Button
              size="small"
              icon={<UploadOutlined />}
              onClick={() => importFileRef.current?.click()}
            >
              {t('agents.definitionsImportPickFile')}
            </Button>
            <Radio.Group
              size="small"
              value={importMode}
              onChange={(e) => setImportMode(e.target.value as 'create' | 'overwrite')}
              optionType="button"
            >
              <Radio.Button value="create">{t('agents.definitionsImportModeCreate')}</Radio.Button>
              <Radio.Button value="overwrite">{t('agents.definitionsImportModeOverwrite')}</Radio.Button>
            </Radio.Group>
          </Space>

          <Space.Compact style={{ width: '100%' }}>
            <Input
              value={importOverrideSlug}
              onChange={(e) => setImportOverrideSlug(e.target.value)}
              placeholder={t('agents.definitionsImportOverrideSlug')}
            />
            <Input
              value={importOverrideName}
              onChange={(e) => setImportOverrideName(e.target.value)}
              placeholder={t('agents.definitionsImportOverrideName')}
            />
          </Space.Compact>

          <Input.TextArea
            rows={10}
            value={importJsonText}
            data-testid="agent-def-import-textarea"
            onChange={(e) => setImportJsonText(e.target.value)}
            placeholder={t('agents.definitionsImportPlaceholder')}
            style={{ fontFamily: 'ui-monospace, SFMono-Regular, Menlo, Consolas, monospace', fontSize: 12 }}
          />
        </Space>
      </Modal>
      </Space>
    </PageContainer>
  );
};

export default AgentDefinitionsPage;
