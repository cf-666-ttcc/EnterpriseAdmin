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
import { systemApi } from './api';
import type { DictionaryItemDto, DictionaryTypeDto } from './types';
import { useAuth } from '@/app/AuthContext';
import { BUTTON_CODES } from './buttonCodes';
import { dictionariesKeys } from './queryKeys';
import { applyApiFormError, formatApiErrorDescription } from '@/shared/formErrors';

interface ItemFormValues {
  value: string;
  label: string;
  sortOrder: number;
  isActive: boolean;
}

export const DictionariesPage: React.FC = () => {
  const { message } = AntdApp.useApp();
  const { hasPermission, hasButton } = useAuth();
  const canManage = hasPermission('dictionaries.manage') && hasButton(BUTTON_CODES.DICTIONARIES_MANAGE);
  const qc = useQueryClient();

  const [selectedCode, setSelectedCode] = useState<string | null>(null);
  const [typeModalOpen, setTypeModalOpen] = useState(false);
  const [itemModalOpen, setItemModalOpen] = useState(false);
  const [editingItem, setEditingItem] = useState<DictionaryItemDto | null>(null);
  const [typeFormError, setTypeFormError] = useState<string | null>(null);
  const [itemFormError, setItemFormError] = useState<string | null>(null);

  const [typeForm] = Form.useForm<{ code: string; name: string; description?: string }>();
  const [itemForm] = Form.useForm<ItemFormValues>();

  const query = useQuery({
    queryKey: dictionariesKeys.all,
    queryFn: ({ signal }) => systemApi.listDictionaries(signal),
  });

  const types = query.data ?? [];
  const activeType: DictionaryTypeDto | undefined =
    types.find((t) => t.code === selectedCode) ?? types[0];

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
      message.success('字典类型已创建');
      setTypeFormError(null);
      setSelectedCode(created.code);
      setTypeModalOpen(false);
      typeForm.resetFields();
      await qc.invalidateQueries({ queryKey: dictionariesKeys.all });
    },
    onError: (err) => {
      const applied = applyApiFormError(typeForm, err, {
        validFields: new Set(['code', 'name', 'description']),
        fallbackMessage: '创建字典类型失败',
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
      message.success(variables.item ? '字典项已更新' : '字典项已新增');
      setItemFormError(null);
      setItemModalOpen(false);
      setEditingItem(null);
      itemForm.resetFields();
      await qc.invalidateQueries({ queryKey: dictionariesKeys.all });
    },
    onError: (err) => {
      const applied = applyApiFormError(itemForm, err, {
        validFields: new Set(['value', 'label', 'sortOrder', 'isActive']),
        fallbackMessage: '保存字典项失败',
      });
      setItemFormError(applied.bannerMessage);
    },
  });

  const itemColumns = useMemo<ProColumns<DictionaryItemDto>[]>(
    () => [
      { title: '编码', dataIndex: 'value', key: 'value', width: 150 },
      { title: '显示名称', dataIndex: 'label', key: 'label' },
      { title: '排序', dataIndex: 'sortOrder', key: 'sortOrder', width: 90 },
      {
        title: '状态',
        dataIndex: 'isActive',
        key: 'isActive',
        width: 100,
        render: (_, { isActive: active }) => (
          <Tag color={active ? 'success' : 'default'}>{active ? '启用' : '已停用'}</Tag>
        ),
      },
      ...(canManage
        ? [
            {
              title: '操作',
              key: 'actions',
              width: 100,
              render: (_: unknown, record: DictionaryItemDto) => (
                <Button
                  type="link"
                  size="small"
                  icon={<EditOutlined />}
                  onClick={() => {
                    setEditingItem(record);
                    setItemModalOpen(true);
                  }}
                >
                  编辑
                </Button>
              ),
            },
          ]
        : []),
    ],
    [canManage],
  );

  return (
    <PageContainer
      title={<h1>数据字典管理</h1>}
      content="停用字典项不再允许新选择，但历史记录仍能正常显示"
      extra={
        <Space wrap>
          <Button icon={<ReloadOutlined />} onClick={() => void query.refetch()} loading={query.isFetching}>
            刷新
          </Button>
          {canManage && (
            <Button type="primary" icon={<PlusOutlined />} onClick={() => setTypeModalOpen(true)}>
              新建字典类型
            </Button>
          )}
        </Space>
      }
    >
      <div className="page-stack">
        {query.isError && (
          <Alert
            type="error"
            showIcon
            title="字典加载失败"
            description={formatApiErrorDescription(query.error)}
            action={
              <Button size="small" onClick={() => void query.refetch()}>
                重试
              </Button>
            }
          />
        )}

        <Row gutter={[16, 16]}>
          <Col xs={24} md={8}>
            <ProList<DictionaryTypeDto>
              headerTitle="字典类型"
              className="compact-list"
              rowKey="code"
              loading={query.isLoading}
              dataSource={types}
              locale={{ emptyText: <Empty description="暂无字典类型" /> }}
              onItem={(type) => ({
                onClick: () => setSelectedCode(type.code),
                className: activeType?.code === type.code ? 'list-item-highlight' : undefined,
              })}
              columns={[
                {
                  listSlot: 'title',
                  dataIndex: 'name',
                  render: (_, type) => (
                    <button className="list-title-button" type="button" aria-pressed={activeType?.code === type.code}>
                      {type.name}
                    </button>
                  ),
                },
                { listSlot: 'description', dataIndex: 'code' },
                {
                  listSlot: 'aside',
                  key: 'count',
                  render: (_, type) => <Tag>{type.items.length} 项</Tag>,
                },
              ]}
            />
          </Col>

          <Col xs={24} md={16}>
            <ProTable<DictionaryItemDto>
              headerTitle={activeType ? `字典项：${activeType.name} (${activeType.code})` : '字典项'}
              scroll={{ x: 580 }}
              toolBarRender={() => activeType && canManage ? [
                <Button
                  key="create"
                  type="primary"
                  size="small"
                  icon={<PlusOutlined />}
                  onClick={() => {
                    setEditingItem(null);
                    setItemModalOpen(true);
                  }}
                >
                  新增字典项
                </Button>,
              ] : []}
              search={false}
              options={{ reload: false }}
              rowKey="id"
              columns={itemColumns}
              dataSource={activeType?.items ?? []}
              pagination={false}
              size="small"
              locale={{ emptyText: <Empty description="暂无字典项" /> }}
            />
          </Col>
        </Row>

        <ModalForm<{ code: string; name: string; description?: string }>
          title="新建字典类型"
          open={typeModalOpen}
          form={typeForm}
          width={520}
          modalProps={{
            okText: '创建',
            destroyOnHidden: true,
            onCancel: () => {
              setTypeModalOpen(false);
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
          <Form.Item label="类型编码" name="code" rules={[{ required: true, message: '请输入类型编码' }]}>
            <Input placeholder="例如：employment_status" />
          </Form.Item>
          <Form.Item label="类型名称" name="name" rules={[{ required: true, message: '请输入类型名称' }]}>
            <Input placeholder="例如：部门类别" />
          </Form.Item>
          <Form.Item label="说明" name="description">
            <Input.TextArea rows={2} />
          </Form.Item>
        </ModalForm>

        <ModalForm<ItemFormValues>
          title={editingItem ? '编辑字典项' : '新增字典项'}
          open={itemModalOpen}
          form={itemForm}
          width={520}
          initialValues={{ sortOrder: 0, isActive: true }}
          modalProps={{
            okText: '保存',
            destroyOnHidden: true,
            onCancel: () => {
              setItemModalOpen(false);
              setEditingItem(null);
            },
          }}
          submitter={{ submitButtonProps: { loading: saveItemMutation.isPending } }}
          onFinish={async (vals) => {
            if (!activeType) throw new Error('请选择字典类型');
            setItemFormError(null);
            saveItemMutation.mutate({
              typeCode: activeType.code,
              item: editingItem,
              vals,
            });
          }}
        >
          {itemFormError && (
            <Alert type="error" showIcon title={itemFormError} style={{ marginBottom: 16 }} />
          )}
          <Form.Item label="项编码" name="value" rules={[{ required: true, message: '请输入项编码' }]}>
            <Input disabled={Boolean(editingItem)} placeholder="例如：travel" />
          </Form.Item>
          <Form.Item label="显示名称" name="label" rules={[{ required: true, message: '请输入显示名称' }]}>
            <Input placeholder="例如：差旅费" />
          </Form.Item>
          <Form.Item label="排序号" name="sortOrder">
            <InputNumber style={{ width: '100%' }} min={0} max={9999} />
          </Form.Item>
          <Form.Item label="是否启用" name="isActive" valuePropName="checked">
            <Switch />
          </Form.Item>
        </ModalForm>
      </div>
    </PageContainer>
  );
};
