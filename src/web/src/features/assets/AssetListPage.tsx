import React, { useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import {
  Button,
  Card,
  Descriptions,
  Drawer,
  Form,
  Input,
  Modal,
  Popconfirm,
  Space,
  Table,
  Tag,
  Typography,
  message,
} from 'antd';
import { PlusOutlined, ReloadOutlined } from '@ant-design/icons';
import {
  assetsApi,
  type AssetDetailDto,
  type AssetSummaryDto,
  type CreateAssetRequest,
  type UpdateAssetRequest,
} from './api';
import { assetsKeys } from './queryKeys';
import { BUTTON_CODES } from './buttonCodes';
import { ApiError } from '@/api/client';
import { useAuth } from '@/app/AuthContext';

export const AssetListPage: React.FC = () => {
  const { hasPermission, hasButton } = useAuth();
  const queryClient = useQueryClient();
  const [keyword, setKeyword] = useState('');
  const [page, setPage] = useState(1);
  const [pageSize, setPageSize] = useState(20);
  const [detailId, setDetailId] = useState<string | null>(null);
  const [editing, setEditing] = useState<AssetSummaryDto | null>(null);
  const [modalOpen, setModalOpen] = useState(false);
  const [form] = Form.useForm();

  const canManage = hasPermission('assets.manage');
  const canCreate = canManage && hasButton(BUTTON_CODES.ASSETS_CREATE);
  const canEdit = canManage && hasButton(BUTTON_CODES.ASSETS_EDIT);
  const canDeactivate = canManage && hasButton(BUTTON_CODES.ASSETS_DEACTIVATE);

  const listQuery = useQuery({
    queryKey: assetsKeys.list(keyword, page, pageSize),
    queryFn: () => assetsApi.list({ keyword: keyword || undefined, page, pageSize }),
  });

  const detailQuery = useQuery<AssetDetailDto>({
    queryKey: assetsKeys.detail(detailId),
    queryFn: () => assetsApi.getById(detailId!),
    enabled: Boolean(detailId),
  });

  const createMutation = useMutation({
    mutationFn: (payload: CreateAssetRequest) => assetsApi.create(payload),
    onSuccess: () => {
      message.success('资产已创建');
      setModalOpen(false);
      form.resetFields();
      queryClient.invalidateQueries({ queryKey: assetsKeys.all });
    },
    onError: (err: unknown) => {
      message.error(err instanceof ApiError ? err.message : '创建资产失败');
    },
  });

  const updateMutation = useMutation({
    mutationFn: ({ id, payload }: { id: string; payload: UpdateAssetRequest }) =>
      assetsApi.update(id, payload),
    onSuccess: (_asset, variables) => {
      message.success('资产已更新');
      setModalOpen(false);
      setEditing(null);
      form.resetFields();
      queryClient.invalidateQueries({ queryKey: assetsKeys.all });
      queryClient.invalidateQueries({ queryKey: assetsKeys.detail(variables.id) });
    },
    onError: (err: unknown) => {
      message.error(err instanceof ApiError ? err.message : '更新资产失败');
    },
  });

  const deactivateMutation = useMutation({
    mutationFn: (record: AssetSummaryDto) =>
      assetsApi.deactivate(record.id, { rowVersion: record.rowVersion, reason: null }),
    onSuccess: (_asset, record) => {
      message.success('资产已停用');
      queryClient.invalidateQueries({ queryKey: assetsKeys.all });
      queryClient.invalidateQueries({ queryKey: assetsKeys.detail(record.id) });
    },
    onError: (err: unknown) => {
      message.error(err instanceof ApiError ? err.message : '停用资产失败');
    },
  });

  const openCreate = () => {
    setEditing(null);
    form.resetFields();
    setModalOpen(true);
  };

  // The list projection omits notes. Load them with the matching row version before editing.
  const editQuery = useMutation({
    mutationFn: assetsApi.getById,
    onSuccess: (asset) => {
      setEditing(asset);
      form.setFieldsValue({
        assetCode: asset.assetCode,
        name: asset.name,
        category: asset.category,
        notes: asset.notes,
      });
      setModalOpen(true);
    },
  });

  const handleSubmit = async () => {
    const values = await form.validateFields();
    if (editing) {
      updateMutation.mutate({
        id: editing.id,
        payload: {
          name: values.name,
          category: values.category,
          notes: values.notes ?? null,
          rowVersion: editing.rowVersion,
        },
      });
    } else {
      createMutation.mutate({
        assetCode: values.assetCode,
        name: values.name,
        category: values.category,
        departmentId: null,
        notes: values.notes ?? null,
      });
    }
  };

  return (
    <Card
      title="资产台账"
      extra={
        <Space>
          <Input.Search
            placeholder="按编码/名称/类别搜索"
            allowClear
            onSearch={(val) => {
              setKeyword(val.trim());
              setPage(1);
            }}
            style={{ width: 240 }}
          />
          <Button icon={<ReloadOutlined />} onClick={() => listQuery.refetch()}>
            刷新
          </Button>
          {canCreate && (
            <Button type="primary" icon={<PlusOutlined />} onClick={openCreate} disabled={editQuery.isPending}>
              新建资产
            </Button>
          )}
        </Space>
      }
    >
      <Table<AssetSummaryDto>
        rowKey="id"
        loading={listQuery.isLoading}
        dataSource={listQuery.data?.items ?? []}
        pagination={{
          current: page,
          pageSize,
          total: listQuery.data?.total ?? 0,
          showSizeChanger: true,
          onChange: (p, ps) => {
            setPage(p);
            setPageSize(ps);
          },
        }}
        columns={[
          { title: '资产编码', dataIndex: 'assetCode', width: 150 },
          {
            title: '资产名称',
            dataIndex: 'name',
            render: (text: string, record) => (
              <Typography.Link onClick={() => setDetailId(record.id)}>{text}</Typography.Link>
            ),
          },
          { title: '类别', dataIndex: 'category', width: 140 },
          { title: '所属部门', dataIndex: 'departmentName', width: 160 },
          {
            title: '状态',
            dataIndex: 'isActive',
            width: 100,
            render: (active: boolean) => (
              <Tag color={active ? 'green' : 'default'}>{active ? '在用' : '已停用'}</Tag>
            ),
          },
          {
            title: '操作',
            width: 160,
            render: (_, record) => (
              <Space size="small">
                <Button type="link" size="small" onClick={() => setDetailId(record.id)}>
                  详情
                </Button>
                {canEdit && (
                  <Button
                    type="link"
                    size="small"
                    onClick={() => editQuery.mutate(record.id)}
                    disabled={editQuery.isPending}
                  >
                    编辑
                  </Button>
                )}
                {canDeactivate && record.isActive && (
                  <Popconfirm
                    title="确认停用该资产？"
                    onConfirm={() => deactivateMutation.mutate(record)}
                  >
                    <Button type="link" size="small" danger>
                      停用
                    </Button>
                  </Popconfirm>
                )}
              </Space>
            ),
          },
        ]}
      />

      <Drawer
        title="资产详情"
        open={Boolean(detailId)}
        onClose={() => setDetailId(null)}
        width={480}
      >
        {detailQuery.data && (
          <Descriptions column={1} bordered size="small">
            <Descriptions.Item label="资产编码">{detailQuery.data.assetCode}</Descriptions.Item>
            <Descriptions.Item label="资产名称">{detailQuery.data.name}</Descriptions.Item>
            <Descriptions.Item label="类别">{detailQuery.data.category}</Descriptions.Item>
            <Descriptions.Item label="所属部门">{detailQuery.data.departmentName}</Descriptions.Item>
            <Descriptions.Item label="状态">
              <Tag color={detailQuery.data.isActive ? 'green' : 'default'}>
                {detailQuery.data.isActive ? '在用' : '已停用'}
              </Tag>
            </Descriptions.Item>
            <Descriptions.Item label="备注">{detailQuery.data.notes || '-'}</Descriptions.Item>
          </Descriptions>
        )}
      </Drawer>

      <Modal
        title={editing ? '编辑资产' : '新建资产'}
        open={modalOpen}
        onCancel={() => {
          setModalOpen(false);
          setEditing(null);
        }}
        onOk={handleSubmit}
        confirmLoading={createMutation.isPending || updateMutation.isPending}
      >
        <Form form={form} layout="vertical">
          <Form.Item
            name="assetCode"
            label="资产编码"
            rules={[{ required: true, message: '请输入资产编码' }]}
          >
            <Input disabled={Boolean(editing)} maxLength={50} />
          </Form.Item>
          <Form.Item
            name="name"
            label="资产名称"
            rules={[{ required: true, message: '请输入资产名称' }]}
          >
            <Input maxLength={120} />
          </Form.Item>
          <Form.Item
            name="category"
            label="资产类别"
            rules={[{ required: true, message: '请输入资产类别' }]}
          >
            <Input maxLength={60} />
          </Form.Item>
          <Form.Item name="notes" label="备注">
            <Input.TextArea rows={3} maxLength={500} />
          </Form.Item>
        </Form>
      </Modal>
    </Card>
  );
};
