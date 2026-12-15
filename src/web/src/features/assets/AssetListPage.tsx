import { ProDescriptions } from '@ant-design/pro-components/descriptions';
import { ModalForm, type ProFormInstance } from '@ant-design/pro-components/form';
import { PageContainer } from '@ant-design/pro-components/layout';
import { ProTable } from '@ant-design/pro-components/table';
import React, { useRef, useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import {
  Alert,
  App as AntdApp,
  Button,
  Drawer,
  Empty,
  Form,
  Grid,
  Input,
  Popconfirm,
  Space,
  Tag,
  Typography,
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
import { applyApiFormError, formatApiErrorDescription } from '@/shared/formErrors';

type AssetFormValues = Pick<CreateAssetRequest, 'assetCode' | 'name' | 'category' | 'notes'>;

const assetStatus = (active: boolean) => (
  <Tag color={active ? 'green' : 'default'}>{active ? '在用' : '已停用'}</Tag>
);

export const AssetListPage: React.FC = () => {
  const { hasPermission, hasButton } = useAuth();
  const { message } = AntdApp.useApp();
  const screens = Grid.useBreakpoint();
  const queryClient = useQueryClient();
  const searchFormRef = useRef<ProFormInstance<{ keyword?: string }> | undefined>(undefined);
  const [keyword, setKeyword] = useState('');
  const [page, setPage] = useState(1);
  const [pageSize, setPageSize] = useState(20);
  const [detailId, setDetailId] = useState<string | null>(null);
  const [editing, setEditing] = useState<AssetDetailDto | null>(null);
  const [modalOpen, setModalOpen] = useState(false);
  const [formError, setFormError] = useState<string | null>(null);
  const [assetForm] = Form.useForm<AssetFormValues>();

  const canManage = hasPermission('assets.manage');
  const canCreate = canManage && hasButton(BUTTON_CODES.ASSETS_CREATE);
  const canEdit = canManage && hasButton(BUTTON_CODES.ASSETS_EDIT);
  const canDeactivate = canManage && hasButton(BUTTON_CODES.ASSETS_DEACTIVATE);
  const canDelete = canManage && hasButton(BUTTON_CODES.ASSETS_DELETE);

  const listQuery = useQuery({
    queryKey: assetsKeys.list(keyword, page, pageSize),
    queryFn: ({ signal }) => assetsApi.list({ keyword: keyword || undefined, page, pageSize }, signal),
  });

  const detailQuery = useQuery<AssetDetailDto>({
    queryKey: assetsKeys.detail(detailId),
    queryFn: ({ signal }) => assetsApi.getById(detailId!, signal),
    enabled: Boolean(detailId),
  });

  const createMutation = useMutation({
    mutationFn: (payload: CreateAssetRequest) => assetsApi.create(payload),
    onSuccess: () => {
      message.success('资产已创建');
      setFormError(null);
      setModalOpen(false);
      queryClient.invalidateQueries({ queryKey: assetsKeys.all });
    },
    onError: (err: unknown) => {
      const applied = applyApiFormError(assetForm, err, {
        validFields: new Set(['assetCode', 'name', 'category', 'notes']),
        fallbackMessage: '创建资产失败',
      });
      setFormError(applied.bannerMessage);
    },
  });

  const updateMutation = useMutation({
    mutationFn: ({ id, payload }: { id: string; payload: UpdateAssetRequest }) =>
      assetsApi.update(id, payload),
    onSuccess: (_asset, variables) => {
      message.success('资产已更新');
      setFormError(null);
      setModalOpen(false);
      queryClient.invalidateQueries({ queryKey: assetsKeys.all });
      queryClient.invalidateQueries({ queryKey: assetsKeys.detail(variables.id) });
    },
    onError: (err: unknown) => {
      if (err instanceof ApiError && err.code === 'ASSET_VERSION_CONFLICT') {
        void queryClient.invalidateQueries({ queryKey: assetsKeys.all });
      }
      const applied = applyApiFormError(assetForm, err, {
        validFields: new Set(['assetCode', 'name', 'category', 'notes']),
        fallbackMessage: '更新资产失败',
      });
      setFormError(applied.bannerMessage);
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
      if (err instanceof ApiError && err.code === 'ASSET_VERSION_CONFLICT') {
        void queryClient.invalidateQueries({ queryKey: assetsKeys.all });
      }
    },
  });

  const deleteMutation = useMutation({
    mutationFn: (record: AssetSummaryDto) => assetsApi.delete(record.id, record.rowVersion),
    onSuccess: (_res, record) => {
      message.success('资产已删除');
      if (detailId === record.id) {
        setDetailId(null);
      }
      queryClient.invalidateQueries({ queryKey: assetsKeys.all });
      queryClient.invalidateQueries({ queryKey: assetsKeys.detail(record.id) });
    },
    onError: (err: unknown) => {
      if (err instanceof ApiError && err.code === 'ASSET_VERSION_CONFLICT') {
        void queryClient.invalidateQueries({ queryKey: assetsKeys.all });
      }
    },
  });

  const openCreate = () => {
    setFormError(null);
    setEditing(null);
    setModalOpen(true);
  };

  // The list projection omits notes. Load them with the matching row version before editing.
  const editQuery = useMutation({
    mutationFn: (id: string) => assetsApi.getById(id),
    onSuccess: (asset) => {
      setFormError(null);
      setEditing(asset);
      setModalOpen(true);
    },
  });

  const handleSubmit = async (values: AssetFormValues) => {
    setFormError(null);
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
    <PageContainer
      title={<h1>资产台账</h1>}
      extra={
        <Space wrap>
          <Button icon={<ReloadOutlined />} onClick={() => void listQuery.refetch()} loading={listQuery.isFetching}>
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
      <div className="page-stack">
      {listQuery.isError && (
        <Alert
          type="error"
          showIcon
          title="资产列表加载失败"
          description={formatApiErrorDescription(listQuery.error)}
          action={
            <Button size="small" onClick={() => void listQuery.refetch()}>
              重试
            </Button>
          }
        />
      )}
      <ProTable<AssetSummaryDto, { keyword?: string }>
        headerTitle="资产列表"
        formRef={searchFormRef}
        search={{
          labelWidth: 'auto',
          defaultCollapsed: false,
        }}
        options={{
          reload: () => void listQuery.refetch(),
          density: true,
          setting: true,
        }}
        onSubmit={(values) => {
          setKeyword(typeof values.keyword === 'string' ? values.keyword.trim() : '');
          setPage(1);
        }}
        onReset={() => {
          setKeyword('');
          setPage(1);
        }}
        rowKey="id"
        scroll={{ x: 920 }}
        locale={{ emptyText: <Empty description="暂无资产" /> }}
        loading={listQuery.isLoading || listQuery.isFetching}
        dataSource={listQuery.data?.items ?? []}
        pagination={{
          current: page,
          pageSize,
          total: listQuery.data?.total ?? 0,
          showSizeChanger: true,
          pageSizeOptions: ['10', '20', '50', '100'],
          showTotal: (t) => `共 ${t} 条资产`,
          onChange: (p, ps) => {
            setPage(p);
            setPageSize(ps);
          },
        }}
        columns={[
          {
            title: '关键字',
            dataIndex: 'keyword',
            key: 'keyword',
            hideInTable: true,
            fieldProps: {
              placeholder: '按编码/名称/类别搜索',
              allowClear: true,
            },
          },
          { title: '资产编码', dataIndex: 'assetCode', width: 150, search: false },
          {
            title: '资产名称',
            dataIndex: 'name',
            search: false,
            render: (_, record) => (
              <Typography.Link onClick={() => setDetailId(record.id)}>{record.name}</Typography.Link>
            ),
          },
          { title: '类别', dataIndex: 'category', width: 140, search: false },
          { title: '所属部门', dataIndex: 'departmentName', width: 160, search: false },
          {
            title: '状态',
            dataIndex: 'isActive',
            width: 100,
            search: false,
            render: (_, record) => assetStatus(record.isActive),
          },
          {
            title: '操作',
            key: 'actions',
            width: 220,
            fixed: screens.md ? 'right' : undefined,
            search: false,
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
                {canDelete && (
                  <Popconfirm
                    title="确认删除该资产？"
                    description="删除后将从台账列表中隐藏。"
                    okText="确认删除"
                    cancelText="取消"
                    onConfirm={() => deleteMutation.mutate(record)}
                  >
                    <Button
                      type="link"
                      size="small"
                      danger
                      loading={deleteMutation.isPending && deleteMutation.variables?.id === record.id}
                    >
                      删除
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
        size={480}
        loading={detailQuery.isLoading}
      >
        {detailQuery.isError && (
          <Alert type="error" showIcon title="资产详情加载失败" description={detailQuery.error.message} />
        )}
        {detailQuery.data && (
          <ProDescriptions<AssetDetailDto>
            dataSource={detailQuery.data}
            column={1}
            bordered
            size="small"
            columns={[
              { title: '资产编码', dataIndex: 'assetCode' },
              { title: '资产名称', dataIndex: 'name' },
              { title: '类别', dataIndex: 'category' },
              { title: '所属部门', dataIndex: 'departmentName' },
              { title: '状态', render: (_, record) => assetStatus(record.isActive) },
              { title: '备注', dataIndex: 'notes' },
            ]}
          />
        )}
      </Drawer>

      <ModalForm<AssetFormValues>
        title={editing ? '编辑资产' : '新建资产'}
        open={modalOpen}
        form={assetForm}
        width={520}
        initialValues={editing ?? undefined}
        preserve={false}
        modalProps={{ okText: '确定', destroyOnHidden: true, onCancel: () => setModalOpen(false) }}
        submitter={{ submitButtonProps: { loading: createMutation.isPending || updateMutation.isPending } }}
        onFinish={handleSubmit}
      >
        {formError && (
          <Alert type="error" showIcon title={formError} style={{ marginBottom: 16 }} />
        )}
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
      </ModalForm>
      </div>
    </PageContainer>
  );
};
