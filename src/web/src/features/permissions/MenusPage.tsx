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
  collectAllMenuIds,
  collectSubtreeIds,
  filterMenuTree,
  flattenMenuTree,
} from './menuTreeUtils';
import { menusKeys, rolesKeys } from './queryKeys';
import { applyApiFormError, formatApiErrorDescription } from '@/shared/formErrors';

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

const TYPE_META: Record<MenuNodeType, { label: string; color: string }> = {
  Directory: { label: '目录', color: 'blue' },
  Menu: { label: '菜单', color: 'green' },
  Button: { label: '按钮', color: 'orange' },
};

export const MenusPage: React.FC = () => {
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
  const flatOptions = useMemo(() => flattenMenuTree(allNodes), [allNodes]);
  const filteredTree = useMemo(() => filterMenuTree(allNodes, keyword), [allNodes, keyword]);

  const effectiveExpandedKeys = expandedKeys ?? allIds;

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
        label: `[${TYPE_META[node.type].label}] ${label}`,
      }));
  }, [excludedParentIds, flatOptions, watchedType]);

  const permissionOptions = useMemo(
    () =>
      (catalogQuery.data ?? []).map((p) => ({
        value: p.code,
        label: `${p.code} — ${p.displayName}${p.supportsDataScope ? ' (支持数据范围)' : ''}`,
      })),
    [catalogQuery.data],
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
      message.success('菜单/按钮节点已创建');
      setFormError(null);
      setModalOpen(false);
      setEditingNode(null);
      await syncAfterMutation();
    },
    onError: (err) => {
      const applied = applyApiFormError(form, err, { fallbackMessage: '创建菜单节点失败' });
      setFormError(applied.bannerMessage);
    },
  });

  const updateMutation = useMutation({
    mutationFn: ({ id, input }: { id: string; input: UpdateMenuInput }) =>
      menusApi.update(id, input),
    onSuccess: async () => {
      message.success('菜单/按钮配置已更新');
      setFormError(null);
      setModalOpen(false);
      setEditingNode(null);
      await syncAfterMutation();
    },
    onError: (err) => {
      const applied = applyApiFormError(form, err, { fallbackMessage: '更新菜单节点失败' });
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
      message.success('节点已删除');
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
        title: '名称',
        dataIndex: 'title',
        key: 'title',
        width: 240,
        render: (_, record) => (
          <Space size={6}>
            {renderMenuIcon(record.icon)}
            <span style={{ fontWeight: record.type === 'Directory' ? 600 : 400 }}>{record.title}</span>
            {record.isSystemProtected && (
              <Tooltip title="受保护的系统核心节点，不可删除或停用">
                <Tag color="purple">核心</Tag>
              </Tooltip>
            )}
            {record.isPublic && <Tag color="cyan">公共</Tag>}
          </Space>
        ),
      },
      {
        title: '类型',
        dataIndex: 'type',
        key: 'type',
        width: 80,
        render: (_, { type }) => (
          <Tag color={TYPE_META[type].color}>{TYPE_META[type].label}</Tag>
        ),
      },
      {
        title: '资源编码',
        dataIndex: 'code',
        key: 'code',
        width: 190,
        render: (_, { code }) => <Typography.Text code>{code}</Typography.Text>,
      },
      {
        title: '路由路径',
        dataIndex: 'path',
        key: 'path',
        width: 180,
        render: (_, { path }) =>
          path ? <span>{path}</span> : <Typography.Text type="secondary">-</Typography.Text>,
      },
      {
        title: '绑定后端权限',
        dataIndex: 'permissionCode',
        key: 'permissionCode',
        width: 170,
        render: (_, record) =>
          record.permissionCode ? (
            <Space size={4}>
              <Tag>{record.permissionCode}</Tag>
              {record.supportsDataScope && <Tag color="geekblue">范围</Tag>}
            </Space>
          ) : (
            <Typography.Text type="secondary">-</Typography.Text>
          ),
      },
      {
        title: '排序',
        dataIndex: 'sortOrder',
        key: 'sortOrder',
        width: 70,
      },
      {
        title: '侧边栏',
        dataIndex: 'isVisible',
        key: 'isVisible',
        width: 80,
        render: (_, record) =>
          record.type === 'Button' ? (
            <Typography.Text type="secondary">-</Typography.Text>
          ) : (
            <Tag color={record.isVisible ? 'success' : 'default'}>{record.isVisible ? '显示' : '隐藏'}</Tag>
          ),
      },
      {
        title: '启用',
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
            <Tag color={record.isActive ? 'success' : 'error'}>{record.isActive ? '启用' : '停用'}</Tag>
          ),
      },
      {
        title: '操作',
        key: 'actions',
        width: 256,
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
                {record.type === 'Menu' ? '加按钮' : '加子项'}
              </Button>
            )}
            {canEdit && (
              <Button
                type="link"
                size="small"
                icon={<EditOutlined />}
                onClick={() => openEditModal(record)}
              >
                编辑
              </Button>
            )}
            {canDelete && (
              <Popconfirm
                title={`确认删除「${record.title}」？`}
                description="删除后该节点将从所有角色权限中移除。"
                okText="确认删除"
                cancelText="取消"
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
                  删除
                </Button>
              </Popconfirm>
            )}
          </Space>
        ),
      },
    ],
    [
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
      title={<h1>菜单与按钮管理</h1>}
      extra={
        <Space wrap>
          <Input
            allowClear
            placeholder="搜索名称 / 编码 / 路径 / 权限码"
            prefix={<SearchOutlined />}
            value={keyword}
            onChange={(e) => setKeyword(e.target.value)}
            style={{ width: 260 }}
          />
          <Button
            onClick={() =>
              setExpandedKeys(effectiveExpandedKeys.length > 0 ? [] : allIds)
            }
          >
            {effectiveExpandedKeys.length > 0 ? '全部折叠' : '全部展开'}
          </Button>
          <Button
            icon={<ReloadOutlined />}
            onClick={() => void treeQuery.refetch()}
            loading={treeQuery.isFetching}
          >
            刷新
          </Button>
          {canCreate && (
            <Button type="primary" icon={<PlusOutlined />} onClick={() => openCreateModal()}>
              新建节点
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
            title="菜单树加载失败"
            description={formatApiErrorDescription(treeQuery.error)}
            action={
              <Button size="small" onClick={() => void treeQuery.refetch()}>
                重试
              </Button>
            }
          />
        )}

        <ProTable<MenuTreeNodeDto>
          headerTitle="菜单树"
          search={false}
          options={{ reload: false }}
          rowKey="id"
          columns={columns}
          dataSource={filteredTree}
          loading={treeQuery.isLoading}
          pagination={false}
          size="small"
          scroll={{ x: 1250 }}
          expandable={{
            expandedRowKeys: effectiveExpandedKeys,
            onExpandedRowsChange: (keys) => setExpandedKeys([...keys]),
          }}
          locale={{ emptyText: <Empty description="暂无菜单或按钮配置" /> }}
        />

        <ModalForm<MenuFormValues>
          title={editingNode ? `编辑节点：${editingNode.title}` : '新建菜单 / 按钮节点'}
          open={modalOpen}
          form={form}
          width={620}
          modalProps={{
            okText: '保存',
            destroyOnHidden: true,
            onCancel: () => {
              setModalOpen(false);
              setEditingNode(null);
            },
          }}
          submitter={{ submitButtonProps: { loading: createMutation.isPending || updateMutation.isPending } }}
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
            label="节点类型"
            name="type"
            rules={[{ required: true, message: '请选择节点类型' }]}
          >
            <Select
              disabled={Boolean(editingNode?.isSystemProtected)}
              onChange={handleTypeChange}
              options={[
                { value: 'Directory', label: '目录 (Directory) — 侧边栏分组容器' },
                { value: 'Menu', label: '菜单 (Menu) — 页面路由入口' },
                { value: 'Button', label: '按钮 (Button) — 页面内操作权限点' },
              ]}
            />
          </Form.Item>

          <Form.Item
            label="上级节点"
            name="parentId"
            rules={
              watchedType === 'Button'
                ? [{ required: true, message: '按钮必须归属于一个页面菜单' }]
                : []
            }
          >
            <Select
              allowClear={watchedType !== 'Button'}
              showSearch
              optionFilterProp="label"
              placeholder={watchedType === 'Button' ? '选择所属页面菜单' : '留空表示顶级节点'}
              options={parentSelectOptions}
            />
          </Form.Item>

          <Space style={{ display: 'flex', width: '100%' }} size="middle" align="start">
            <Form.Item
              label="显示名称"
              name="title"
              style={{ flex: 1 }}
              rules={[{ required: true, message: '请输入显示名称' }]}
            >
              <Input placeholder="例如：用户管理 / 新建用户" maxLength={100} />
            </Form.Item>

            <Form.Item
              label="唯一编码 (Code)"
              name="code"
              style={{ flex: 1 }}
              rules={[
                { required: true, message: '请输入唯一编码' },
                {
                  pattern: /^[a-zA-Z0-9._:-]{2,100}$/,
                  message: '仅允许 2-100 位字母、数字、. _ : -',
                },
              ]}
            >
              <Input
                disabled={Boolean(editingNode?.isSystemProtected)}
                placeholder="例如：menu.reports / btn.reports.export"
                maxLength={100}
              />
            </Form.Item>
          </Space>

          {watchedType !== 'Button' && (
            <Space style={{ display: 'flex', width: '100%' }} size="middle" align="start">
              <Form.Item
                label="路由路径 (Path)"
                name="path"
                style={{ flex: 1 }}
                rules={
                  watchedType === 'Menu'
                    ? [
                        { required: true, message: '页面菜单必须填写以 / 开头的路由路径' },
                        {
                          pattern: /^\/[^\s]*$/,
                          message: '必须以 / 开头且不包含空格',
                        },
                      ]
                    : []
                }
              >
                <Input
                  disabled={Boolean(editingNode?.isSystemProtected)}
                  placeholder="例如：/system/reports 或 /custom/report"
                  maxLength={200}
                />
              </Form.Item>

              <Form.Item
                label="视图标识 (ComponentKey)"
                name="componentKey"
                style={{ flex: 1 }}
              >
                <Input placeholder="可选，如 CustomReportPage" maxLength={100} />
              </Form.Item>
            </Space>
          )}

          <Space style={{ display: 'flex', width: '100%' }} size="middle" align="start">
            {watchedType !== 'Button' && (
              <Form.Item label="图标 (Icon)" name="icon" style={{ flex: 1 }}>
                <Select
                  allowClear
                  showSearch
                  optionFilterProp="value"
                  placeholder="选择侧边栏图标"
                  options={iconOptions}
                />
              </Form.Item>
            )}

            <Form.Item label="排序值 (越小越靠前)" name="sortOrder" style={{ width: 160 }}>
              <InputNumber style={{ width: '100%' }} min={0} max={9999} />
            </Form.Item>
          </Space>

          <Form.Item
            label="关联后端 API 权限码 (可选)"
            name="permissionCode"
            extra="绑定后，后端接口鉴权与角色数据范围将自动联动此权限码；留空则仅作为前端菜单/按钮可见性控制。"
          >
            <Select
              allowClear
              showSearch
              disabled={Boolean(editingNode?.isSystemProtected)}
              optionFilterProp="label"
              loading={catalogQuery.isLoading}
              placeholder="选择已注册的后端权限码"
              options={permissionOptions}
            />
          </Form.Item>

          <Space size="large" wrap>
            {watchedType !== 'Button' && (
              <Form.Item label="侧边栏显示" name="isVisible" valuePropName="checked">
                <Switch checkedChildren="显示" unCheckedChildren="隐藏" />
              </Form.Item>
            )}
            <Form.Item label="登录即公开访问" name="isPublic" valuePropName="checked">
              <Switch checkedChildren="公共" unCheckedChildren="需授权" />
            </Form.Item>
            <Form.Item label="启用状态" name="isActive" valuePropName="checked">
              <Switch
                disabled={Boolean(editingNode?.isSystemProtected)}
                checkedChildren="启用"
                unCheckedChildren="停用"
              />
            </Form.Item>
          </Space>
        </ModalForm>
      </div>
    </PageContainer>
  );
};
