import { PageContainer } from '@ant-design/pro-components/layout';
import { ProTable, type ProColumns } from '@ant-design/pro-components/table';
import { ModalForm } from '@ant-design/pro-components/form';
import React, { useCallback, useEffect, useMemo, useState } from 'react';
import {
  Alert,
  App as AntdApp,
  Button,
  Empty,
  Form,
  Input,
  InputNumber,
  Popconfirm,
  Select,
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
import { menusApi, permissionsApi } from './api';
import type { CreateMenuInput, MenuTreeNodeDto, UpdateMenuInput } from './types';
import type { MenuNodeType } from '@/api/types';
import { useAuth } from '@/app/AuthContext';
import { BUTTON_CODES } from './buttonCodes';
import { MENU_ICON_NAMES, renderMenuIcon } from '@/shared/iconRegistry';
import {
  MENU_TYPE_TAG,
  collectAllMenuIds,
  collectSubtreeIds,
  filterMenuTree,
  flattenMenuTree,
} from './menuTreeUtils';
import { menusKeys, rolesKeys } from './queryKeys';
import { applyApiFormError, formatApiErrorDescription } from '@/shared/formErrors';

import { useI18n } from '@/shared/i18n';
import { resolvePermissionName } from '@/shared/i18n/menuDefaults';

interface MenuFormValues {
  parentId?: string | null;
  type: MenuNodeType;
  code: string;
  title: string;
  path?: string;
  componentKey?: string;
  icon?: string;
  permissionCode?: string;
  sortOrder: number;
  isVisible: boolean;
  isActive: boolean;
  isPublic: boolean;
}

export const MenusPage: React.FC = () => {
  const { t, locale, translateMenuTitle } = useI18n();
  const { message } = AntdApp.useApp();
  const { hasPermission, hasButton, refreshUser } = useAuth();
  const qc = useQueryClient();

  const canManage = hasPermission('menus.manage');
  const canCreate = canManage && hasButton(BUTTON_CODES.MENUS_CREATE);
  const canEdit = canManage && hasButton(BUTTON_CODES.MENUS_EDIT);
  const canDelete = canManage && hasButton(BUTTON_CODES.MENUS_DELETE);

  const [keyword, setKeyword] = useState('');
  const [expandedKeys, setExpandedKeys] = useState<React.Key[] | null>(null);
  const [modalOpen, setModalOpen] = useState(false);
  const [editingNode, setEditingNode] = useState<MenuTreeNodeDto | null>(null);
  const [createParentNode, setCreateParentNode] = useState<MenuTreeNodeDto | null>(null);
  const [createDefaultSortOrder, setCreateDefaultSortOrder] = useState(10);
  const [formError, setFormError] = useState<string | null>(null);
  const [form] = Form.useForm<MenuFormValues>();
  const watchedType = Form.useWatch('type', form) ?? 'Menu';

  const treeQuery = useQuery({
    queryKey: menusKeys.tree,
    queryFn: ({ signal }) => menusApi.getTree(signal),
  });

  const catalogQuery = useQuery({
    queryKey: rolesKeys.catalog,
    queryFn: ({ signal }) => permissionsApi.getCatalog(signal),
    enabled: modalOpen,
    staleTime: Infinity,
  });

  const allNodes = useMemo(() => treeQuery.data ?? [], [treeQuery.data]);
  const allIds = useMemo(() => collectAllMenuIds(allNodes), [allNodes]);
  const flatOptions = useMemo(
    () => flattenMenuTree(allNodes, translateMenuTitle),
    [allNodes, translateMenuTitle],
  );
  const filteredTree = useMemo(
    () => filterMenuTree(allNodes, keyword, translateMenuTitle),
    [allNodes, keyword, translateMenuTitle],
  );

  const effectiveExpandedKeys = keyword.trim() ? allIds : expandedKeys ?? allIds;

  const excludedParentIds = useMemo(() => {
    if (!editingNode) return new Set<string>();
    return new Set(collectSubtreeIds(editingNode));
  }, [editingNode]);

  const parentSelectOptions = useMemo(() => {
    return flatOptions
      .filter(({ node }) => {
        if (excludedParentIds.has(node.id)) return false;
        if (watchedType === 'Directory') return node.type === 'Directory';
        if (watchedType === 'Menu') return node.type === 'Directory' || node.type === 'Menu';
        return node.type === 'Menu';
      })
      .map(({ node, label }) => ({
        value: node.id,
        label: `[${t(MENU_TYPE_TAG[node.type].label)}] ${label}`,
      }));
  }, [excludedParentIds, flatOptions, watchedType, t]);

  const permissionOptions = useMemo(
    () =>
      (catalogQuery.data ?? []).map((p) => ({
        value: p.code,
        label: `${p.code} — ${resolvePermissionName(p.code, p.displayName, locale)}${p.supportsDataScope ? ` (${t('permissions.supportsScope')})` : ''}`,
      })),
    [catalogQuery.data, locale, t],
  );

  const iconOptions = useMemo(
    () =>
      MENU_ICON_NAMES.map((name) => ({
        value: name,
        label: (
          <Space size={6}>
            {renderMenuIcon(name)}
            <span>{name}</span>
          </Space>
        ),
      })),
    [],
  );

  const syncAfterMutation = useCallback(async () => {
    await Promise.all([
      qc.invalidateQueries({ queryKey: menusKeys.all }),
      refreshUser(),
    ]);
  }, [qc, refreshUser]);

  const createMutation = useMutation({
    mutationFn: (input: CreateMenuInput) => menusApi.create(input),
    onSuccess: async () => {
      message.success(t('permissions.created'));
      setFormError(null);
      setModalOpen(false);
      setEditingNode(null);
      await syncAfterMutation();
    },
    onError: (err) => {
      const applied = applyApiFormError(form, err, { fallbackMessage: t('permissions.createFailed') });
      setFormError(applied.bannerMessage);
    },
  });

  const updateMutation = useMutation({
    mutationFn: ({ id, input }: { id: string; input: UpdateMenuInput }) =>
      menusApi.update(id, input),
    onSuccess: async () => {
      message.success(t('permissions.updated'));
      setFormError(null);
      setModalOpen(false);
      setEditingNode(null);
      await syncAfterMutation();
    },
    onError: (err) => {
      const applied = applyApiFormError(form, err, { fallbackMessage: t('permissions.updateFailed') });
      if (modalOpen) {
        setFormError(applied.bannerMessage);
      } else if (applied.bannerMessage) {
        message.error(applied.bannerMessage);
      }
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
      setFormError(null);
      setEditingNode(null);
      setCreateParentNode(parent ?? null);
      setCreateDefaultSortOrder(((parent?.children.length ?? allNodes.length) + 1) * 10);
      setModalOpen(true);
    },
    [allNodes.length],
  );

  const openEditModal = useCallback((node: MenuTreeNodeDto) => {
    setFormError(null);
    setCreateParentNode(null);
    setEditingNode(node);
    setModalOpen(true);
  }, []);

  // Safely populate Form fields after Modal mounts the Form instance (destroyOnHidden)
  useEffect(() => {
    if (!modalOpen) return;
    if (editingNode) {
      form.setFieldsValue({
        parentId: editingNode.parentId ?? null,
        type: editingNode.type,
        code: editingNode.code,
        title: editingNode.title,
        path: editingNode.path ?? undefined,
        componentKey: editingNode.componentKey ?? undefined,
        icon: editingNode.icon ?? undefined,
        permissionCode: editingNode.permissionCode ?? undefined,
        sortOrder: editingNode.sortOrder,
        isVisible: editingNode.isVisible,
        isActive: editingNode.isActive,
        isPublic: editingNode.isPublic,
      });
    } else {
      const defaultType: MenuNodeType =
        createParentNode?.type === 'Menu' ? 'Button' : 'Menu';
      form.setFieldsValue({
        parentId: createParentNode?.id ?? null,
        type: defaultType,
        code: '',
        title: '',
        path: defaultType === 'Menu' ? '/' : undefined,
        componentKey: undefined,
        icon: undefined,
        permissionCode: createParentNode?.permissionCode ?? undefined,
        sortOrder: createDefaultSortOrder,
        isVisible: defaultType !== 'Button',
        isActive: true,
        isPublic: false,
      });
    }
  }, [createDefaultSortOrder, createParentNode, editingNode, form, modalOpen]);

  const handleTypeChange = useCallback(
    (nextType: MenuNodeType) => {
      const currentParentId = form.getFieldValue('parentId') as string | null | undefined;
      if (currentParentId) {
        const parentNode = flatOptions.find((o) => o.node.id === currentParentId)?.node;
        const parentAllowed =
          parentNode &&
          ((nextType === 'Directory' && parentNode.type === 'Directory') ||
            (nextType === 'Menu' && (parentNode.type === 'Directory' || parentNode.type === 'Menu')) ||
            (nextType === 'Button' && parentNode.type === 'Menu'));
        if (!parentAllowed) {
          form.setFieldValue('parentId', null);
        }
      }
      if (nextType === 'Button' || nextType === 'Directory') {
        form.setFieldsValue({ path: undefined, componentKey: undefined });
      }
      form.setFieldValue('isVisible', nextType !== 'Button');
    },
    [flatOptions, form],
  );

  const handleToggleActive = useCallback(
    (node: MenuTreeNodeDto, nextActive: boolean) => {
      updateMutation.mutate({
        id: node.id,
        input: {
          isActive: nextActive,
          rowVersion: node.rowVersion,
        },
      });
    },
    [updateMutation],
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
              loading={updateMutation.isPending && updateMutation.variables?.id === record.id}
              onChange={(checked) => handleToggleActive(record, checked)}
            />
          ) : (
            <Tag color={record.isActive ? 'success' : 'error'}>{record.isActive ? t('common.enabled') : t('common.disabled')}</Tag>
          ),
      },
      {
        title: t('common.actions'),
        key: 'actions',
        width: 290,
        fixed: 'right',
        render: (_, record) => (
          <Space size={4}>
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
                onConfirm={() => deleteMutation.mutate(record.id)}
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
      deleteMutation,
      handleToggleActive,
      openCreateModal,
      openEditModal,
      updateMutation.isPending,
      updateMutation.variables?.id,
    ],
  );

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
        {treeQuery.isError && (
          <Alert
            type="error"
            showIcon
            title={t('permissions.treeFailed')}
            description={formatApiErrorDescription(treeQuery.error)}
            action={
              <Button size="small" onClick={() => void treeQuery.refetch()}>
                {t('common.retry')}
              </Button>
            }
          />
        )}

        <ProTable<MenuTreeNodeDto>
          headerTitle={t('permissions.tree')}
          search={false}
          options={{ reload: false }}
          rowKey="id"
          columns={columns}
          dataSource={filteredTree}
          loading={treeQuery.isLoading}
          pagination={false}
          size="small"
          scroll={{ x: 1575 }}
          expandable={{
            expandedRowKeys: effectiveExpandedKeys,
            onExpandedRowsChange: (keys) => setExpandedKeys([...keys]),
          }}
          locale={{ emptyText: <Empty description={t('permissions.empty')} /> }}
        />

        <ModalForm<MenuFormValues>
          title={editingNode ? t('permissions.editNode', { name: translateMenuTitle(editingNode.code, editingNode.title) }) : t('permissions.createNode')}
          open={modalOpen}
          form={form}
          width={620}
          modalProps={{
            destroyOnHidden: true,
            onCancel: () => {
              setModalOpen(false);
              setEditingNode(null);
            },
          }}
          submitter={{
            searchConfig: { submitText: t('common.save'), resetText: t('common.cancel') },
            submitButtonProps: { loading: createMutation.isPending || updateMutation.isPending },
          }}
          onFinish={async (vals) => {
            setFormError(null);
            if (editingNode) {
              updateMutation.mutate({
                id: editingNode.id,
                input: {
                  parentId: vals.parentId ?? null,
                  type: vals.type,
                  code: vals.code.trim(),
                  title: vals.title.trim(),
                  path: vals.type === 'Button' ? null : (vals.path?.trim() || null),
                  componentKey: vals.type === 'Button' ? null : (vals.componentKey?.trim() || null),
                  icon: vals.icon?.trim() || null,
                  permissionCode: vals.permissionCode?.trim() || null,
                  sortOrder: vals.sortOrder,
                  isVisible: vals.type !== 'Button' && vals.isVisible,
                  isActive: vals.isActive,
                  isPublic: vals.isPublic,
                  rowVersion: editingNode.rowVersion,
                },
              });
            } else {
              createMutation.mutate({
                parentId: vals.parentId ?? null,
                type: vals.type,
                code: vals.code.trim(),
                title: vals.title.trim(),
                path: vals.type === 'Button' ? null : (vals.path?.trim() || null),
                componentKey: vals.type === 'Button' ? null : (vals.componentKey?.trim() || null),
                icon: vals.icon?.trim() || null,
                permissionCode: vals.permissionCode?.trim() || null,
                sortOrder: vals.sortOrder,
                isVisible: vals.type !== 'Button' && vals.isVisible,
                isActive: vals.isActive,
                isPublic: vals.isPublic,
              });
            }
          }}
        >
          {formError && (
            <Alert type="error" showIcon title={formError} style={{ marginBottom: 16 }} />
          )}
          <Form.Item
            label={t('permissions.nodeType')}
            name="type"
            rules={[{ required: true, message: t('permissions.requireType') }]}
          >
            <Select
              disabled={Boolean(editingNode?.isSystemProtected)}
              onChange={handleTypeChange}
              options={[
                { value: 'Directory', label: t('permissions.directoryOption') },
                { value: 'Menu', label: t('permissions.menuOption') },
                { value: 'Button', label: t('permissions.buttonOption') },
              ]}
            />
          </Form.Item>

          <Form.Item
            label={t('permissions.parent')}
            name="parentId"
            rules={
              watchedType === 'Button'
                ? [{ required: true, message: t('permissions.requireParent') }]
                : []
            }
          >
            <Select
              allowClear={watchedType !== 'Button'}
              showSearch
              optionFilterProp="label"
              placeholder={watchedType === 'Button' ? t('permissions.pickParent') : t('permissions.root')}
              options={parentSelectOptions}
            />
          </Form.Item>

          <Space style={{ display: 'flex', width: '100%' }} size="middle" align="start">
            <Form.Item
              label={t('permissions.displayName')}
              name="title"
              style={{ flex: 1 }}
              rules={[{ required: true, message: t('permissions.requireName') }]}
            >
              <Input placeholder={t('permissions.nameHint')} maxLength={100} />
            </Form.Item>

            <Form.Item
              label={t('permissions.uniqueCode')}
              name="code"
              style={{ flex: 1 }}
              rules={[
                { required: true, message: t('permissions.requireCode') },
                {
                  pattern: /^[a-zA-Z0-9._:-]{2,100}$/,
                  message: t('permissions.codePattern'),
                },
              ]}
            >
              <Input
                disabled={Boolean(editingNode?.isSystemProtected)}
                placeholder={t('permissions.codeHint')}
                maxLength={100}
              />
            </Form.Item>
          </Space>

          {watchedType !== 'Button' && (
            <Space style={{ display: 'flex', width: '100%' }} size="middle" align="start">
              <Form.Item
                label={t('permissions.route')}
                name="path"
                style={{ flex: 1 }}
                rules={
                  watchedType === 'Menu'
                    ? [
                        { required: true, message: t('permissions.requirePath') },
                        {
                          pattern: /^\/[^\s]*$/,
                          message: t('permissions.pathPattern'),
                        },
                      ]
                    : []
                }
              >
                <Input
                  disabled={Boolean(editingNode?.isSystemProtected)}
                  placeholder={t('permissions.pathHint')}
                  maxLength={200}
                />
              </Form.Item>

              <Form.Item
                label={t('permissions.component')}
                name="componentKey"
                style={{ flex: 1 }}
              >
                <Input placeholder={t('permissions.componentHint')} maxLength={100} />
              </Form.Item>
            </Space>
          )}

          <Space style={{ display: 'flex', width: '100%' }} size="middle" align="start">
            {watchedType !== 'Button' && (
              <Form.Item label={t('permissions.icon')} name="icon" style={{ flex: 1 }}>
                <Select
                  allowClear
                  showSearch
                  optionFilterProp="value"
                  placeholder={t('permissions.iconHint')}
                  options={iconOptions}
                />
              </Form.Item>
            )}

            <Form.Item label={t('permissions.order')} name="sortOrder" style={{ width: 160 }}>
              <InputNumber style={{ width: '100%' }} min={0} max={9999} />
            </Form.Item>
          </Space>

          <Form.Item
            label={t('permissions.linkPermission')}
            name="permissionCode"
            extra={t('permissions.permissionHelp')}
          >
            <Select
              allowClear
              showSearch
              disabled={Boolean(editingNode?.isSystemProtected)}
              optionFilterProp="label"
              loading={catalogQuery.isLoading}
              placeholder={t('permissions.permissionHint')}
              options={permissionOptions}
            />
          </Form.Item>

          <Space size="large" wrap>
            {watchedType !== 'Button' && (
              <Form.Item label={t('permissions.visible')} name="isVisible" valuePropName="checked">
                <Switch checkedChildren={t('permissions.show')} unCheckedChildren={t('permissions.hide')} />
              </Form.Item>
            )}
            <Form.Item label={t('permissions.publicAccess')} name="isPublic" valuePropName="checked">
              <Switch checkedChildren={t('permissions.public')} unCheckedChildren={t('permissions.restricted')} />
            </Form.Item>
            <Form.Item label={t('permissions.active')} name="isActive" valuePropName="checked">
              <Switch
                disabled={Boolean(editingNode?.isSystemProtected)}
                checkedChildren={t('common.enabled')}
                unCheckedChildren={t('common.disabled')}
              />
            </Form.Item>
          </Space>
        </ModalForm>
      </div>
    </PageContainer>
  );
};
