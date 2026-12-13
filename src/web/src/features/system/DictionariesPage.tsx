import React, { useEffect, useMemo, useState } from 'react';
import {
  Alert,
  App as AntdApp,
  Button,
  Card,
  Col,
  Empty,
  Form,
  Input,
  InputNumber,
  List,
  Modal,
  Row,
  Space,
  Switch,
  Table,
  Tag,
  Typography,
} from 'antd';
import type { ColumnsType } from 'antd/es/table';
import { EditOutlined, PlusOutlined, ReloadOutlined } from '@ant-design/icons';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { systemApi } from '@/api/endpoints';
import type { DictionaryItemDto, DictionaryTypeDto } from '@/api/types';
import { useAuth } from '@/app/AuthContext';
import { BUTTON_CODES } from '@/shared/buttonCodes';
import { queryKeys } from '@/shared/queryKeys';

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

  const [typeForm] = Form.useForm<{ code: string; name: string; description?: string }>();
  const [itemForm] = Form.useForm<ItemFormValues>();

  const query = useQuery({
    queryKey: queryKeys.dictionaries.all,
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
      setSelectedCode(created.code);
      setTypeModalOpen(false);
      typeForm.resetFields();
      await qc.invalidateQueries({ queryKey: queryKeys.dictionaries.all });
    },
  });

  const saveItemMutation = useMutation({
    mutationFn: ({
      typeCode,
      editingItemId,
      vals,
    }: {
      typeCode: string;
      editingItemId?: string;
      vals: ItemFormValues;
    }) =>
      editingItemId
        ? systemApi.updateDictionaryItem(typeCode, editingItemId, {
            label: vals.label,
            sortOrder: vals.sortOrder,
            isActive: vals.isActive,
          })
        : systemApi.createDictionaryItem(typeCode, vals),
    onSuccess: async (_, variables) => {
      message.success(variables.editingItemId ? '字典项已更新' : '字典项已新增');
      setItemModalOpen(false);
      setEditingItem(null);
      itemForm.resetFields();
      await qc.invalidateQueries({ queryKey: queryKeys.dictionaries.all });
    },
  });

  const handleCreateType = async () => {
    try {
      const vals = await typeForm.validateFields();
      createTypeMutation.mutate(vals);
    } catch {
      // Validation errors rendered inline by Form
    }
  };

  const handleSaveItem = async () => {
    if (!activeType) return;
    try {
      const vals = await itemForm.validateFields();
      saveItemMutation.mutate({
        typeCode: activeType.code,
        editingItemId: editingItem?.id,
        vals,
      });
    } catch {
      // Validation errors rendered inline by Form
    }
  };

  const itemColumns = useMemo<ColumnsType<DictionaryItemDto>>(
    () => [
      { title: '编码', dataIndex: 'value', key: 'value', width: 150 },
      { title: '显示名称', dataIndex: 'label', key: 'label' },
      { title: '排序', dataIndex: 'sortOrder', key: 'sortOrder', width: 90 },
      {
        title: '状态',
        dataIndex: 'isActive',
        key: 'isActive',
        width: 100,
        render: (active: boolean) => (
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
    <Space direction="vertical" size="middle" style={{ width: '100%' }}>
      <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', flexWrap: 'wrap', gap: 12 }}>
        <div>
          <Typography.Title level={4} style={{ margin: 0 }}>
            数据字典管理
          </Typography.Title>
          <Typography.Text type="secondary">
            停用字典项不再允许新选择，但历史记录仍能正常显示
          </Typography.Text>
        </div>
        <Space>
          <Button icon={<ReloadOutlined />} onClick={() => void query.refetch()} loading={query.isFetching}>
            刷新
          </Button>
          {canManage && (
            <Button type="primary" icon={<PlusOutlined />} onClick={() => setTypeModalOpen(true)}>
              新建字典类型
            </Button>
          )}
        </Space>
      </div>

      {query.isError && (
        <Alert
          type="error"
          showIcon
          message="字典加载失败"
          description={query.error instanceof Error ? query.error.message : '请稍后重试'}
        />
      )}

      <Row gutter={16}>
        <Col xs={24} md={8}>
          <Card title="字典类型" size="small" loading={query.isLoading}>
            {types.length === 0 ? (
              <Empty description="暂无字典类型" />
            ) : (
              <List
                dataSource={types}
                renderItem={(t) => (
                  <List.Item
                    onClick={() => setSelectedCode(t.code)}
                    style={{
                      cursor: 'pointer',
                      padding: '8px 12px',
                      borderRadius: 6,
                      background: activeType?.code === t.code ? '#e6f4ff' : undefined,
                    }}
                  >
                    <div>
                      <Typography.Text strong>{t.name}</Typography.Text>
                      <div>
                        <Typography.Text type="secondary" style={{ fontSize: 12 }}>
                          {t.code}
                        </Typography.Text>
                      </div>
                    </div>
                  </List.Item>
                )}
              />
            )}
          </Card>
        </Col>

        <Col xs={24} md={16}>
          <Card
            title={activeType ? `字典项：${activeType.name} (${activeType.code})` : '字典项'}
            size="small"
            extra={
              activeType && canManage && (
                <Button
                  type="primary"
                  size="small"
                  icon={<PlusOutlined />}
                  onClick={() => {
                    setEditingItem(null);
                    setItemModalOpen(true);
                  }}
                >
                  新增字典项
                </Button>
              )
            }
          >
            <Table<DictionaryItemDto>
              rowKey="id"
              columns={itemColumns}
              dataSource={activeType?.items ?? []}
              pagination={false}
              size="small"
              locale={{ emptyText: <Empty description="暂无字典项" /> }}
            />
          </Card>
        </Col>
      </Row>

      <Modal
        title="新建字典类型"
        open={typeModalOpen}
        onOk={() => void handleCreateType()}
        onCancel={() => {
          setTypeModalOpen(false);
          typeForm.resetFields();
        }}
        confirmLoading={createTypeMutation.isPending}
        okText="创建"
        cancelText="取消"
        destroyOnHidden
      >
        <Form form={typeForm} layout="vertical">
          <Form.Item label="类型编码" name="code" rules={[{ required: true, message: '请输入类型编码' }]}>
            <Input placeholder="例如：expense_category" />
          </Form.Item>
          <Form.Item label="类型名称" name="name" rules={[{ required: true, message: '请输入类型名称' }]}>
            <Input placeholder="例如：费用类别" />
          </Form.Item>
          <Form.Item label="说明" name="description">
            <Input.TextArea rows={2} />
          </Form.Item>
        </Form>
      </Modal>

      <Modal
        title={editingItem ? '编辑字典项' : '新增字典项'}
        open={itemModalOpen}
        onOk={() => void handleSaveItem()}
        onCancel={() => {
          setItemModalOpen(false);
          setEditingItem(null);
        }}
        confirmLoading={saveItemMutation.isPending}
        okText="保存"
        cancelText="取消"
        destroyOnHidden
      >
        <Form form={itemForm} layout="vertical" initialValues={{ sortOrder: 0, isActive: true }}>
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
        </Form>
      </Modal>
    </Space>
  );
};
