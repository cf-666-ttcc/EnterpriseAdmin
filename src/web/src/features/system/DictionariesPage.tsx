import { PageContainer } from '@ant-design/pro-components/layout';
import { ProList } from '@ant-design/pro-components/list';
import { ProTable, type ProColumns } from '@ant-design/pro-components/table';
import { ModalForm } from '@ant-design/pro-components/form';
import React, { useEffect, useMemo, useState } from 'react';
import {
  Alert,
  App as AntdApp,
  Button,
  Col,
  Empty,
  Form,
  Input,
  InputNumber,
  Row,
  Space,
  Switch,
  Tag,
} from 'antd';
import { EditOutlined, PlusOutlined, ReloadOutlined } from '@ant-design/icons';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { ApiError } from '@/api/client';
import { useAuth } from '@/app/AuthContext';
import { applyApiFormError, formatApiErrorDescription } from '@/shared/formErrors';
import { useDirtyGuard } from '@/shared/hooks/useDirtyGuard';
import { useI18n } from '@/shared/i18n';
import { systemApi } from './api';
import { BUTTON_CODES } from './buttonCodes';
import { dictionariesKeys } from './queryKeys';
import type { DictionaryItemDto, DictionaryTypeDto } from './types';

interface ItemFormValues {
  value: string;
  label: string;
  sortOrder: number;
  isActive: boolean;
}

export const DictionariesPage: React.FC = () => {
  const { message } = AntdApp.useApp();
  const { t } = useI18n();
  const { hasPermission, hasButton } = useAuth();
  const canManage =
    hasPermission('dictionaries.manage') && hasButton(BUTTON_CODES.DICTIONARIES_MANAGE);
  const qc = useQueryClient();

  const [selectedCode, setSelectedCode] = useState<string | null>(null);
  const [typeModalOpen, setTypeModalOpen] = useState(false);
  const [itemModalOpen, setItemModalOpen] = useState(false);
  const [editingItem, setEditingItem] = useState<DictionaryItemDto | null>(null);
  const [typeFormError, setTypeFormError] = useState<string | null>(null);
  const [itemFormError, setItemFormError] = useState<string | null>(null);
  const [itemConflict, setItemConflict] = useState<string | null>(null);
  const [isTypeDirty, setIsTypeDirty] = useState(false);
  const [isItemDirty, setIsItemDirty] = useState(false);

  const [typeForm] = Form.useForm<{ code: string; name: string; description?: string }>();
  const [itemForm] = Form.useForm<ItemFormValues>();
  const watchedIsActive = Form.useWatch('isActive', itemForm);

  useDirtyGuard((typeModalOpen && isTypeDirty) || (itemModalOpen && isItemDirty));

  const query = useQuery({
    queryKey: dictionariesKeys.all,
    queryFn: ({ signal }) => systemApi.listDictionaries(signal),
  });

  const types = query.data ?? [];
  const activeType: DictionaryTypeDto | undefined =
    types.find((type) => type.code === selectedCode) ?? types[0];

  const isDeactivating = Boolean(editingItem && editingItem.isActive && watchedIsActive === false);

  const referencesQuery = useQuery({
    queryKey: dictionariesKeys.references(activeType?.code ?? null, editingItem?.id ?? null),
    queryFn: ({ signal }) =>
      systemApi.getDictionaryItemReferences(activeType!.code, editingItem!.id, signal),
    enabled: itemModalOpen && Boolean(activeType?.code && editingItem?.id && editingItem.isActive),
    staleTime: 10_000,
    retry: false,
  });

  useEffect(() => {
    if (!itemModalOpen) return;
    if (editingItem) {
      itemForm.setFieldsValue({
        value: editingItem.value,
        label: editingItem.label,
        sortOrder: editingItem.sortOrder,
        isActive: editingItem.isActive,
      });
    } else {
      itemForm.setFieldsValue({
        value: '',
        label: '',
        sortOrder: 0,
        isActive: true,
      });
    }
  }, [itemModalOpen, editingItem, itemForm]);

  const createTypeMutation = useMutation({
    mutationFn: (vals: { code: string; name: string; description?: string }) =>
      systemApi.createDictionary(vals),
    onSuccess: async (created) => {
      message.success(t('system.dictTypeCreated'));
      setTypeFormError(null);
      setIsTypeDirty(false);
      setSelectedCode(created.code);
      setTypeModalOpen(false);
      typeForm.resetFields();
      await qc.invalidateQueries({ queryKey: dictionariesKeys.all });
    },
    onError: (err) => {
      const applied = applyApiFormError(typeForm, err, {
        validFields: new Set(['code', 'name', 'description']),
        fallbackMessage: t('system.dictTypeCreateFailed'),
      });
      setTypeFormError(applied.bannerMessage);
    },
  });

  const saveItemMutation = useMutation({
    mutationFn: ({
      typeCode,
      item,
      vals,
    }: {
      typeCode: string;
      item: DictionaryItemDto | null;
      vals: ItemFormValues;
    }) =>
      item
        ? systemApi.updateDictionaryItem(typeCode, item.id, {
            rowVersion: item.rowVersion,
            label: vals.label,
            sortOrder: vals.sortOrder,
            isActive: vals.isActive,
          })
        : systemApi.createDictionaryItem(typeCode, vals),
    onSuccess: async (_, variables) => {
      message.success(variables.item ? t('system.dictItemUpdated') : t('system.dictItemCreated'));
      setItemFormError(null);
      setItemConflict(null);
      setIsItemDirty(false);
      setItemModalOpen(false);
      setEditingItem(null);
      itemForm.resetFields();
      await qc.invalidateQueries({ queryKey: dictionariesKeys.all });
    },
    onError: (err) => {
      if (err instanceof ApiError && err.status === 409) {
        setItemConflict(err.localizedMessage || t('system.dictConflictDesc'));
        return;
      }
      const applied = applyApiFormError(itemForm, err, {
        validFields: new Set(['value', 'label', 'sortOrder', 'isActive']),
        fallbackMessage: t('system.dictItemSaveFailed'),
      });
      setItemFormError(applied.bannerMessage);
    },
  });

  const handleReloadItemConflict = async () => {
    const result = await query.refetch();
    setItemConflict(null);
    setItemFormError(null);
    if (!activeType || !editingItem) return;
    const latestType = result.data?.find((d) => d.code === activeType.code);
    const latestItem = latestType?.items.find((i) => i.id === editingItem.id) ?? null;
    if (latestItem) {
      setEditingItem(latestItem);
    }
  };

  const itemColumns = useMemo<ProColumns<DictionaryItemDto>[]>(
    () => [
      { title: t('system.dictColCode'), dataIndex: 'value', key: 'value', width: 150 },
      { title: t('system.dictColLabel'), dataIndex: 'label', key: 'label' },
      { title: t('common.sortOrder'), dataIndex: 'sortOrder', key: 'sortOrder', width: 90 },
      {
        title: t('common.status'),
        dataIndex: 'isActive',
        key: 'isActive',
        width: 100,
        render: (_, { isActive: active }) => (
          <Tag color={active ? 'success' : 'default'}>
            {active ? t('system.dictStatusActive') : t('system.dictStatusInactive')}
          </Tag>
        ),
      },
      ...(canManage
        ? [
            {
              title: t('common.actions'),
              key: 'actions',
              width: 100,
              render: (_: unknown, record: DictionaryItemDto) => (
                <Button
                  type="link"
                  size="small"
                  icon={<EditOutlined />}
                  data-testid={`dict-edit-item-${record.value}`}
                  onClick={() => {
                    setItemFormError(null);
                    setItemConflict(null);
                    setIsItemDirty(false);
                    setEditingItem(record);
                    setItemModalOpen(true);
                  }}
                >
                  {t('common.edit')}
                </Button>
              ),
            },
          ]
        : []),
    ],
    [canManage, t],
  );

  return (
    <PageContainer
      title={<h1>{t('system.dictTitle')}</h1>}
      content={t('system.dictSubtitle')}
      extra={
        <Space wrap>
          <Button
            icon={<ReloadOutlined />}
            onClick={() => void query.refetch()}
            loading={query.isFetching}
          >
            {t('common.refresh')}
          </Button>
          {canManage && (
            <Button
              type="primary"
              icon={<PlusOutlined />}
              onClick={() => {
                setTypeFormError(null);
                setIsTypeDirty(false);
                setTypeModalOpen(true);
              }}
            >
              {t('system.dictCreateType')}
            </Button>
          )}
        </Space>
      }
    >
      <div className="page-stack" data-testid="dictionaries-page">
        {query.isError && (
          <Alert
            type="error"
            showIcon
            title={t('system.dictLoadError')}
            description={formatApiErrorDescription(query.error)}
            action={
              <Button size="small" onClick={() => void query.refetch()}>
                {t('common.retry')}
              </Button>
            }
          />
        )}

        <Row gutter={[16, 16]}>
          <Col xs={24} md={8}>
            <ProList<DictionaryTypeDto>
              headerTitle={t('system.dictTypesHeader')}
              className="compact-list"
              rowKey="code"
              loading={query.isLoading}
              dataSource={types}
              locale={{ emptyText: <Empty description={t('system.dictTypesEmpty')} /> }}
              onItem={(type) => ({
                onClick: () => setSelectedCode(type.code),
                className: activeType?.code === type.code ? 'list-item-highlight' : undefined,
              })}
              columns={[
                {
                  listSlot: 'title',
                  dataIndex: 'name',
                  render: (_, type) => (
                    <button
                      className="list-title-button"
                      type="button"
                      aria-pressed={activeType?.code === type.code}
                    >
                      {type.name}
                    </button>
                  ),
                },
                { listSlot: 'description', dataIndex: 'code' },
                {
                  listSlot: 'aside',
                  key: 'count',
                  render: (_, type) => (
                    <Tag>{t('system.dictItemsCount', { count: type.items.length })}</Tag>
                  ),
                },
              ]}
            />
          </Col>

          <Col xs={24} md={16}>
            <ProTable<DictionaryItemDto>
              headerTitle={
                activeType
                  ? t('system.dictItemsHeaderNamed', {
                      name: activeType.name,
                      code: activeType.code,
                    })
                  : t('system.dictItemsHeader')
              }
              scroll={{ x: 580 }}
              toolBarRender={() =>
                activeType && canManage
                  ? [
                      <Button
                        key="create"
                        type="primary"
                        size="small"
                        icon={<PlusOutlined />}
                        onClick={() => {
                          setItemFormError(null);
                          setItemConflict(null);
                          setIsItemDirty(false);
                          setEditingItem(null);
                          setItemModalOpen(true);
                        }}
                      >
                        {t('system.dictAddItem')}
                      </Button>,
                    ]
                  : []
              }
              search={false}
              options={{ reload: false }}
              rowKey="id"
              columns={itemColumns}
              dataSource={activeType?.items ?? []}
              pagination={false}
              size="small"
              locale={{ emptyText: <Empty description={t('system.dictItemsEmpty')} /> }}
            />
          </Col>
        </Row>

        <ModalForm<{ code: string; name: string; description?: string }>
          title={t('system.dictCreateType')}
          open={typeModalOpen}
          form={typeForm}
          width={520}
          onValuesChange={() => setIsTypeDirty(true)}
          modalProps={{
            okText: t('common.create'),
            cancelText: t('common.cancel'),
            destroyOnHidden: true,
            onCancel: () => {
              setTypeModalOpen(false);
              setIsTypeDirty(false);
              typeForm.resetFields();
            },
          }}
          submitter={{ submitButtonProps: { loading: createTypeMutation.isPending } }}
          onFinish={async (vals) => {
            setTypeFormError(null);
            createTypeMutation.mutate(vals);
          }}
        >
          {typeFormError && (
            <Alert type="error" showIcon title={typeFormError} style={{ marginBottom: 16 }} />
          )}
          <Form.Item
            label={t('system.dictTypeCode')}
            name="code"
            rules={[{ required: true, message: t('system.dictTypeCodeRequired') }]}
          >
            <Input placeholder={t('system.dictTypeCodePlaceholder')} />
          </Form.Item>
          <Form.Item
            label={t('system.dictTypeName')}
            name="name"
            rules={[{ required: true, message: t('system.dictTypeNameRequired') }]}
          >
            <Input placeholder={t('system.dictTypeNamePlaceholder')} />
          </Form.Item>
          <Form.Item label={t('common.description')} name="description">
            <Input.TextArea rows={2} />
          </Form.Item>
        </ModalForm>

        <ModalForm<ItemFormValues>
          title={editingItem ? t('system.dictEditItem') : t('system.dictAddItem')}
          open={itemModalOpen}
          form={itemForm}
          width={520}
          initialValues={{ sortOrder: 0, isActive: true }}
          onValuesChange={() => setIsItemDirty(true)}
          modalProps={{
            okText: t('common.save'),
            cancelText: t('common.cancel'),
            destroyOnHidden: true,
            onCancel: () => {
              setItemModalOpen(false);
              setIsItemDirty(false);
              setEditingItem(null);
              setItemConflict(null);
            },
          }}
          submitter={{ submitButtonProps: { loading: saveItemMutation.isPending } }}
          onFinish={async (vals) => {
            if (!activeType) throw new Error(t('system.dictSelectTypeRequired'));
            setItemFormError(null);
            setItemConflict(null);
            saveItemMutation.mutate({
              typeCode: activeType.code,
              item: editingItem,
              vals,
            });
          }}
        >
          {itemConflict && (
            <Alert
              type="warning"
              showIcon
              style={{ marginBottom: 16 }}
              title={t('system.dictConflictTitle')}
              description={itemConflict}
              action={
                <Button
                  size="small"
                  data-testid="dict-conflict-reload-btn"
                  onClick={() => void handleReloadItemConflict()}
                >
                  {t('common.reload')}
                </Button>
              }
            />
          )}
          {itemFormError && !itemConflict && (
            <Alert type="error" showIcon title={itemFormError} style={{ marginBottom: 16 }} />
          )}
          {isDeactivating && (
            <Alert
              type="warning"
              showIcon
              style={{ marginBottom: 16 }}
              data-testid="dict-deactivate-warning"
              title={t('system.dictDeactivateTitle')}
              description={
                referencesQuery.data && referencesQuery.data.referenceCount > 0
                  ? t('system.dictDeactivateWithRefs', {
                      count: referencesQuery.data.referenceCount,
                    })
                  : t('system.dictDeactivateNoRefs')
              }
            />
          )}
          <Form.Item
            label={t('system.dictItemValue')}
            name="value"
            extra={editingItem ? t('system.dictItemValueImmutable') : undefined}
            rules={[{ required: true, message: t('system.dictItemValueRequired') }]}
          >
            <Input
              disabled={Boolean(editingItem)}
              placeholder={t('system.dictItemValuePlaceholder')}
            />
          </Form.Item>
          <Form.Item
            label={t('system.dictItemLabel')}
            name="label"
            rules={[{ required: true, message: t('system.dictItemLabelRequired') }]}
          >
            <Input placeholder={t('system.dictItemLabelPlaceholder')} />
          </Form.Item>
          <Form.Item label={t('system.dictItemSortOrder')} name="sortOrder">
            <InputNumber style={{ width: '100%' }} min={0} max={9999} />
          </Form.Item>
          <Form.Item
            label={t('system.dictItemIsActive')}
            name="isActive"
            valuePropName="checked"
          >
            <Switch data-testid="dict-item-active-switch" />
          </Form.Item>
        </ModalForm>
      </div>
    </PageContainer>
  );
};
