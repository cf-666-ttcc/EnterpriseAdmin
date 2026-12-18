import { PageContainer } from '@ant-design/pro-components/layout';
import { ProTable, type ProColumns } from '@ant-design/pro-components/table';
import React, { useCallback, useDeferredValue, useMemo, useState } from 'react';
import {
  App as AntdApp,
  Button,
  Empty,
  Input,
  Popconfirm,
  Space,
  Switch,
  Tag,
  Tooltip,
  Typography,
} from 'antd';
import {
  DeleteOutlined,
  EditOutlined,
  PlusOutlined,
  ReloadOutlined,
  SearchOutlined,
} from '@ant-design/icons';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { menusApi } from '../api';
import type { MenuTreeNodeDto, UpdateMenuInput } from '../types';
import { useAuth } from '@/app/providers/AuthContext';
import { BUTTON_CODES } from '../constants/buttonCodes';
import { renderMenuIcon } from '@/shared/utils/iconRegistry';
import {
  MENU_TYPE_TAG,
  collectAllMenuIds,
  filterMenuTree,
} from '../utils/menuTreeUtils';
import { menusKeys } from '../api/queryKeys';
import { useResizableColumns } from '@/shared/hooks/useResizableColumns';
import { MenuNodeModal } from '../components/MenuNodeModal';

import { useI18n } from '@/shared/i18n';

export const MenusPage: React.FC = () => {
  const { t, translateMenuTitle } = useI18n();
  const { message } = AntdApp.useApp();
  const { hasPermission, hasButton, refreshUser } = useAuth();
  const qc = useQueryClient();

  const canManage = hasPermission('menus.manage');
  const canCreate = canManage && hasButton(BUTTON_CODES.MENUS_CREATE);
  const canEdit = canManage && hasButton(BUTTON_CODES.MENUS_EDIT);
  const canDelete = canManage && hasButton(BUTTON_CODES.MENUS_DELETE);

  const [keyword, setKeyword] = useState('');
  const deferredKeyword = useDeferredValue(keyword);
  const [expandedKeys, setExpandedKeys] = useState<React.Key[] | null>(null);
  const [modalOpen, setModalOpen] = useState(false);
  const [editingNode, setEditingNode] = useState<MenuTreeNodeDto | null>(null);
  const [createParentNode, setCreateParentNode] = useState<MenuTreeNodeDto | null>(null);
  const [createDefaultSortOrder, setCreateDefaultSortOrder] = useState(10);

  const treeQuery = useQuery({
    queryKey: menusKeys.tree,
    queryFn: ({ signal }) => menusApi.getTree(signal),
  });

  const allNodes = useMemo(() => treeQuery.data ?? [], [treeQuery.data]);
  const allIds = useMemo(() => collectAllMenuIds(allNodes), [allNodes]);
  const filteredTree = useMemo(
    () => filterMenuTree(allNodes, deferredKeyword, translateMenuTitle),
    [allNodes, deferredKeyword, translateMenuTitle],
  );

  const effectiveExpandedKeys = deferredKeyword.trim() ? allIds : expandedKeys ?? allIds;

  const syncAfterMutation = useCallback(async () => {
    await Promise.all([
      qc.invalidateQueries({ queryKey: menusKeys.all }),
      refreshUser(),
    ]);
  }, [qc, refreshUser]);

  const updateMutation = useMutation({
    mutationFn: ({ id, input }: { id: string; input: UpdateMenuInput }) =>
      menusApi.update(id, input),
    onSuccess: async () => {
      message.success(t('permissions.updated'));
      await syncAfterMutation();
    },
  });

  const deleteMutation = useMutation({
    mutationFn: (id: string) => menusApi.delete(id),
    onSuccess: async () => {
      message.success(t('permissions.deleted'));
      await syncAfterMutation();
    },
  });

  const openCreateModal = useCallback(
    (parent?: MenuTreeNodeDto) => {
      setEditingNode(null);
      setCreateParentNode(parent ?? null);
      setCreateDefaultSortOrder(((parent?.children.length ?? allNodes.length) + 1) * 10);
      setModalOpen(true);
    },
    [allNodes.length],
  );

  const openEditModal = useCallback((node: MenuTreeNodeDto) => {
    setCreateParentNode(null);
    setEditingNode(node);
    setModalOpen(true);
  }, []);

  const updateMenu = updateMutation.mutate;
  const updatePendingId = updateMutation.isPending ? updateMutation.variables?.id : undefined;
  const deleteMenu = deleteMutation.mutate;

  const handleToggleActive = useCallback(
    (node: MenuTreeNodeDto, nextActive: boolean) => {
      updateMenu({
        id: node.id,
        input: {
          isActive: nextActive,
          rowVersion: node.rowVersion,
        },
      });
    },
    [updateMenu],
  );

  const columns = useMemo<ProColumns<MenuTreeNodeDto>[]>(
    () => [
      {
        title: t('permissions.name'),
        dataIndex: 'title',
        key: 'title',
        width: 300,
        render: (_, record) => (
          <Space size={6}>
            {renderMenuIcon(record.icon)}
            <span style={{ fontWeight: record.type === 'Directory' ? 600 : 400 }}>{translateMenuTitle(record.code, record.title)}</span>
            {record.isSystemProtected && (
              <Tooltip title={t('permissions.protected')}>
                <Tag color="purple">{t('permissions.core')}</Tag>
              </Tooltip>
            )}
            {record.isPublic && <Tag color="cyan">{t('permissions.public')}</Tag>}
          </Space>
        ),
      },
      {
        title: t('permissions.type'),
        dataIndex: 'type',
        key: 'type',
        width: 100,
        render: (_, { type }) => (
          <Tag color={MENU_TYPE_TAG[type].color}>{t(MENU_TYPE_TAG[type].label)}</Tag>
        ),
      },
      {
        title: t('permissions.code'),
        dataIndex: 'code',
        key: 'code',
        width: 190,
        render: (_, { code }) => <Typography.Text code>{code}</Typography.Text>,
      },
      {
        title: t('permissions.path'),
        dataIndex: 'path',
        key: 'path',
        width: 180,
        render: (_, { path }) =>
          path ? <span>{path}</span> : <Typography.Text type="secondary">-</Typography.Text>,
      },
      {
        title: t('permissions.permission'),
        dataIndex: 'permissionCode',
        key: 'permissionCode',
        width: 230,
        render: (_, record) =>
          record.permissionCode ? (
            <Space size={4}>
              <Tag>{record.permissionCode}</Tag>
              {record.supportsDataScope && <Tag color="geekblue">{t('permissions.scope')}</Tag>}
            </Space>
          ) : (
            <Typography.Text type="secondary">-</Typography.Text>
          ),
      },
      {
        title: t('common.sortOrder'),
        dataIndex: 'sortOrder',
        key: 'sortOrder',
        width: 100,
      },
      {
        title: t('permissions.sidebar'),
        dataIndex: 'isVisible',
        key: 'isVisible',
        width: 100,
        render: (_, record) =>
          record.type === 'Button' ? (
            <Typography.Text type="secondary">-</Typography.Text>
          ) : (
            <Tag color={record.isVisible ? 'success' : 'default'}>{record.isVisible ? t('permissions.show') : t('permissions.hide')}</Tag>
          ),
      },
      {
        title: t('common.enabled'),
        dataIndex: 'isActive',
        key: 'isActive',
        width: 85,
        render: (_, record) =>
          canEdit ? (
            <Switch
              size="small"
              checked={record.isActive}
              disabled={record.isSystemProtected}
              loading={updatePendingId === record.id}
              onChange={(checked) => handleToggleActive(record, checked)}
            />
          ) : (
            <Tag color={record.isActive ? 'success' : 'error'}>{record.isActive ? t('common.enabled') : t('common.disabled')}</Tag>
          ),
      },
      {
        title: t('common.actions'),
        key: 'actions',
        fixed: 'right',
        render: (_, record) => (
          <Space className="table-row-actions" size={2}>
            {canCreate && record.type !== 'Button' && (
              <Button
                type="link"
                size="small"
                icon={<PlusOutlined />}
                onClick={() => openCreateModal(record)}
              >
                {record.type === 'Menu' ? t('permissions.addButton') : t('permissions.addChild')}
              </Button>
            )}
            {canEdit && (
              <Button
                type="link"
                size="small"
                icon={<EditOutlined />}
                onClick={() => openEditModal(record)}
              >
                {t('common.edit')}
              </Button>
            )}
            {canDelete && (
              <Popconfirm
                title={t('permissions.deleteTitle', { name: translateMenuTitle(record.code, record.title) })}
                description={t('permissions.deleteDescription')}
                okText={t('permissions.confirmDelete')}
                cancelText={t('common.cancel')}
                disabled={record.isSystemProtected || record.children.length > 0}
                onConfirm={() => deleteMenu(record.id)}
              >
                <Button
                  type="link"
                  size="small"
                  danger
                  icon={<DeleteOutlined />}
                  disabled={record.isSystemProtected || record.children.length > 0}
                >
                  {t('common.delete')}
                </Button>
              </Popconfirm>
            )}
          </Space>
        ),
      },
    ],
    [
      t,
      translateMenuTitle,
      canCreate,
      canDelete,
      canEdit,
      deleteMenu,
      handleToggleActive,
      openCreateModal,
      openEditModal,
      updatePendingId,
    ],
  );

  const { columns: resizableColumns, components: tableComponents } = useResizableColumns(columns, {
    tableKey: 'permissions.menus',
  });

  return (
    <PageContainer
      title={<h1>{t('permissions.menusTitle')}</h1>}
      extra={
        <Space wrap>
          <Input
            allowClear
            placeholder={t('permissions.searchMenu')}
            prefix={<SearchOutlined />}
            value={keyword}
            onChange={(e) => setKeyword(e.target.value)}
            style={{ width: 310, maxWidth: '100%' }}
          />
          <Button
            disabled={Boolean(keyword.trim())}
            onClick={() =>
              setExpandedKeys(effectiveExpandedKeys.length > 0 ? [] : allIds)
            }
          >
            {effectiveExpandedKeys.length > 0 ? t('permissions.collapse') : t('permissions.expand')}
          </Button>
          <Button
            icon={<ReloadOutlined />}
            onClick={() => void treeQuery.refetch()}
            loading={treeQuery.isFetching}
          >
            {t('common.refresh')}
          </Button>
          {canCreate && (
            <Button type="primary" icon={<PlusOutlined />} onClick={() => openCreateModal()}>
              {t('permissions.newNode')}
            </Button>
          )}
        </Space>
      }
    >
      <div className="page-stack">
        <ProTable<MenuTreeNodeDto>
          headerTitle={t('permissions.tree')}
          search={false}
          options={{ reload: false }}
          rowKey="id"
          columns={resizableColumns}
          components={tableComponents}
          dataSource={filteredTree}
          loading={treeQuery.isLoading}
          pagination={false}
          size="small"
          scroll={{ x: 'max-content' }}
          expandable={{
            expandedRowKeys: effectiveExpandedKeys,
            onExpandedRowsChange: (keys) => setExpandedKeys([...keys]),
          }}
          locale={{ emptyText: <Empty description={t('permissions.empty')} /> }}
        />

        {modalOpen && (
          <MenuNodeModal
            key={editingNode ? editingNode.id : `create:${createParentNode?.id ?? 'root'}`}
            editingNode={editingNode}
            createParentNode={createParentNode}
            createDefaultSortOrder={createDefaultSortOrder}
            allNodes={allNodes}
            onClose={() => {
              setModalOpen(false);
              setEditingNode(null);
            }}
            onSaved={syncAfterMutation}
          />
        )}
      </div>
    </PageContainer>
  );
};
