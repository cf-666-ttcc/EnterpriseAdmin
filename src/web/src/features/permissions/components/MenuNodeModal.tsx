import { ModalForm } from '@ant-design/pro-components/form';
import React, { useCallback, useMemo } from 'react';
import { App as AntdApp, Form, Input, InputNumber, Select, Space, Switch } from 'antd';
import { useMutation, useQuery } from '@tanstack/react-query';
import type { MenuNodeType } from '@/api/types';
import { useI18n } from '@/shared/i18n';
import { resolvePermissionName } from '@/shared/i18n/menuDefaults';
import { applyApiFormError } from '@/shared/utils/formErrors';
import { MENU_ICON_NAMES, renderMenuIcon } from '@/shared/utils/iconRegistry';
import { menusApi, permissionsApi } from '../api';
import { rolesKeys } from '../api/queryKeys';
import type { CreateMenuInput, MenuTreeNodeDto, UpdateMenuInput } from '../types';
import { MENU_TYPE_TAG, collectSubtreeIds, flattenMenuTree } from '../utils/menuTreeUtils';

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

export interface MenuNodeModalProps {
  editingNode: MenuTreeNodeDto | null;
  createParentNode: MenuTreeNodeDto | null;
  createDefaultSortOrder: number;
  allNodes: MenuTreeNodeDto[];
  onClose: () => void;
  onSaved: () => Promise<void>;
}

export const MenuNodeModal: React.FC<MenuNodeModalProps> = ({
  editingNode,
  createParentNode,
  createDefaultSortOrder,
  allNodes,
  onClose,
  onSaved,
}) => {
  const { t, locale, translateMenuTitle } = useI18n();
  const { message } = AntdApp.useApp();
  const [form] = Form.useForm<MenuFormValues>();
  const watchedType = Form.useWatch('type', form) ?? 'Menu';

  const initialValues = useMemo<MenuFormValues>(() => {
    if (editingNode) {
      return {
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
      };
    }
    const defaultType: MenuNodeType = createParentNode?.type === 'Menu' ? 'Button' : 'Menu';
    return {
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
    };
  }, [createDefaultSortOrder, createParentNode, editingNode]);

  const catalogQuery = useQuery({
    queryKey: rolesKeys.catalog,
    queryFn: ({ signal }) => permissionsApi.getCatalog(signal),
    staleTime: Infinity,
  });

  const flatOptions = useMemo(
    () => flattenMenuTree(allNodes, translateMenuTitle),
    [allNodes, translateMenuTitle],
  );

  const excludedParentIds = useMemo(() => {
    if (!editingNode) return new Set<string>();
    return new Set(collectSubtreeIds(editingNode));
  }, [editingNode]);

  const parentSelectOptions = useMemo(
    () =>
      flatOptions
        .filter(({ node }) => {
          if (excludedParentIds.has(node.id)) return false;
          if (watchedType === 'Directory') return node.type === 'Directory';
          if (watchedType === 'Menu') return node.type === 'Directory' || node.type === 'Menu';
          return node.type === 'Menu';
        })
        .map(({ node, label }) => ({
          value: node.id,
          label: `[${t(MENU_TYPE_TAG[node.type].label)}] ${label}`,
        })),
    [excludedParentIds, flatOptions, watchedType, t],
  );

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

  const createMutation = useMutation({
    mutationFn: (input: CreateMenuInput) => menusApi.create(input),
    onSuccess: async () => {
      message.success(t('permissions.created'));
      onClose();
      await onSaved();
    },
    onError: (err) => {
      applyApiFormError(form, err, { fallbackMessage: t('permissions.createFailed') });
    },
  });

  const updateMutation = useMutation({
    mutationFn: ({ id, input }: { id: string; input: UpdateMenuInput }) =>
      menusApi.update(id, input),
    onSuccess: async () => {
      message.success(t('permissions.updated'));
      onClose();
      await onSaved();
    },
    onError: (err) => {
      applyApiFormError(form, err, { fallbackMessage: t('permissions.updateFailed') });
    },
  });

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

  return (
    <ModalForm<MenuFormValues>
      title={
        editingNode
          ? t('permissions.editNode', { name: translateMenuTitle(editingNode.code, editingNode.title) })
          : t('permissions.createNode')
      }
      open
      form={form}
      width={620}
      initialValues={initialValues}
      modalProps={{ onCancel: onClose }}
      submitter={{
        searchConfig: { submitText: t('common.save'), resetText: t('common.cancel') },
        submitButtonProps: { loading: createMutation.isPending || updateMutation.isPending },
      }}
      onFinish={async (vals) => {
        const shared = {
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
        };
        if (editingNode) {
          updateMutation.mutate({
            id: editingNode.id,
            input: { ...shared, rowVersion: editingNode.rowVersion },
          });
        } else {
          createMutation.mutate(shared);
        }
      }}
    >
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
  );
};
