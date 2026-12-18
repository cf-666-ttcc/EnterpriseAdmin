import { useI18n } from '@/shared/i18n';
import { ProDescriptions } from '@ant-design/pro-components/descriptions';
import { ModalForm, type ProFormInstance } from '@ant-design/pro-components/form';
import { PageContainer } from '@ant-design/pro-components/layout';
import { ProTable, type ProColumns } from '@ant-design/pro-components/table';
import React, { useCallback, useMemo, useRef, useState } from 'react';
import { keepPreviousData, useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import {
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
} from '../api';
import { assetsKeys } from '../api/queryKeys';
import { BUTTON_CODES } from '../constants/buttonCodes';
import { ApiError } from '@/api/client';
import { useAuth } from '@/app/providers/AuthContext';
import { applyApiFormError } from '@/shared/utils/formErrors';
import { useResizableColumns } from '@/shared/hooks/useResizableColumns';

type AssetFormValues = Pick<CreateAssetRequest, 'assetCode' | 'name' | 'category' | 'notes'>;

export const AssetListPage: React.FC = () => {
  const { t } = useI18n();
  const assetStatus = useCallback(
    (active: boolean) => (
      <Tag color={active ? 'green' : 'default'}>{active ? t('assets.active') : t('assets.inactive')}</Tag>
    ),
    [t],
  );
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
  const [assetForm] = Form.useForm<AssetFormValues>();

  const canManage = hasPermission('assets.manage');
  const canCreate = canManage && hasButton(BUTTON_CODES.ASSETS_CREATE);
  const canEdit = canManage && hasButton(BUTTON_CODES.ASSETS_EDIT);
  const canDeactivate = canManage && hasButton(BUTTON_CODES.ASSETS_DEACTIVATE);
  const canDelete = canManage && hasButton(BUTTON_CODES.ASSETS_DELETE);

  const listQuery = useQuery({
    queryKey: assetsKeys.list(keyword, page, pageSize),
    queryFn: ({ signal }) => assetsApi.list({ keyword: keyword || undefined, page, pageSize }, signal),
    placeholderData: keepPreviousData,
  });

  const detailQuery = useQuery<AssetDetailDto>({
    queryKey: assetsKeys.detail(detailId),
    queryFn: ({ signal }) => assetsApi.getById(detailId!, signal),
    enabled: Boolean(detailId),
  });

  const createMutation = useMutation({
    mutationFn: (payload: CreateAssetRequest) => assetsApi.create(payload),
    onSuccess: () => {
      message.success(t('assets.created'));
      setModalOpen(false);
      queryClient.invalidateQueries({ queryKey: assetsKeys.all });
    },
    onError: (err: unknown) => {
      applyApiFormError(assetForm, err, {
        validFields: new Set(['assetCode', 'name', 'category', 'notes']),
        fallbackMessage: t('assets.createFail'),
      });
    },
  });

  const updateMutation = useMutation({
    mutationFn: ({ id, payload }: { id: string; payload: UpdateAssetRequest }) =>
      assetsApi.update(id, payload),
    onSuccess: (_asset, variables) => {
      message.success(t('assets.updated'));
      setModalOpen(false);
      queryClient.invalidateQueries({ queryKey: assetsKeys.all });
      queryClient.invalidateQueries({ queryKey: assetsKeys.detail(variables.id) });
    },
    onError: (err: unknown) => {
      if (err instanceof ApiError && err.code === 'ASSET_VERSION_CONFLICT') {
        void queryClient.invalidateQueries({ queryKey: assetsKeys.all });
      }
      applyApiFormError(assetForm, err, {
        validFields: new Set(['assetCode', 'name', 'category', 'notes']),
        fallbackMessage: t('assets.updateFail'),
      });
    },
  });

  const deactivateMutation = useMutation({
    mutationFn: (record: AssetSummaryDto) =>
      assetsApi.deactivate(record.id, { rowVersion: record.rowVersion, reason: null }),
    onSuccess: (_asset, record) => {
      message.success(t('assets.deactivated'));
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
      message.success(t('assets.deleted'));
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
    setEditing(null);
    setModalOpen(true);
  };

  // The list projection omits notes. Load them with the matching row version before editing.
  const editQuery = useMutation({
    mutationFn: (id: string) => assetsApi.getById(id),
    onSuccess: (asset) => {
      setEditing(asset);
      setModalOpen(true);
    },
  });

  const editAsset = editQuery.mutate;
  const editPending = editQuery.isPending;
  const deactivateAsset = deactivateMutation.mutate;
  const deleteAsset = deleteMutation.mutate;
  const deletePendingId = deleteMutation.isPending ? deleteMutation.variables?.id : undefined;

  const columns = useMemo<ProColumns<AssetSummaryDto>[]>(
    () => [
      {
        title: t('assets.keyword'),
        dataIndex: 'keyword',
        key: 'keyword',
        hideInTable: true,
        fieldProps: {
          placeholder: t('assets.search'),
          allowClear: true,
        },
      },
      { title: t('assets.code'), dataIndex: 'assetCode', width: 150, search: false },
      {
        title: t('assets.name'),
        dataIndex: 'name',
        search: false,
        render: (_, record) => (
          <Typography.Link onClick={() => setDetailId(record.id)}>{record.name}</Typography.Link>
        ),
      },
      { title: t('assets.category'), dataIndex: 'category', width: 140, search: false },
      { title: t('assets.department'), dataIndex: 'departmentName', width: 160, search: false },
      {
        title: t('common.status'),
        dataIndex: 'isActive',
        width: 100,
        search: false,
        render: (_, record) => assetStatus(record.isActive),
      },
      {
        title: t('common.actions'),
        key: 'actions',
        width: 220,
        fixed: screens.md ? 'right' : undefined,
        search: false,
        render: (_, record) => (
          <Space size="small">
            <Button type="link" size="small" onClick={() => setDetailId(record.id)}>
              {t('common.detail')}
            </Button>
            {canEdit && (
              <Button
                type="link"
                size="small"
                onClick={() => editAsset(record.id)}
                disabled={editPending}
              >
                {t('common.edit')}
              </Button>
            )}
            {canDeactivate && record.isActive && (
              <Popconfirm
                title={t('assets.deactivateConfirm')}
                onConfirm={() => deactivateAsset(record)}
              >
                <Button type="link" size="small" danger>
                  {t('assets.deactivate')}
                </Button>
              </Popconfirm>
            )}
            {canDelete && (
              <Popconfirm
                title={t('assets.deleteConfirm')}
                description={t('assets.deleteDesc')}
                okText={t('assets.deleteAction')}
                cancelText={t('common.cancel')}
                onConfirm={() => deleteAsset(record)}
              >
                <Button
                  type="link"
                  size="small"
                  danger
                  loading={deletePendingId === record.id}
                >
                  {t('common.delete')}
                </Button>
              </Popconfirm>
            )}
          </Space>
        ),
      },
    ],
    [assetStatus, canDeactivate, canDelete, canEdit, deactivateAsset, deleteAsset, deletePendingId, editAsset, editPending, screens.md, t],
  );

  const { columns: resizableColumns, components: tableComponents } = useResizableColumns(columns, {
    tableKey: 'assets.list',
  });

  const handleSubmit = async (values: AssetFormValues) => {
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
      title={<h1>{t('assets.title')}</h1>}
      extra={
        <Space wrap>
          <Button icon={<ReloadOutlined />} onClick={() => void listQuery.refetch()} loading={listQuery.isFetching}>
            {t('common.refresh')}
          </Button>
          {canCreate && (
            <Button type="primary" icon={<PlusOutlined />} onClick={openCreate} disabled={editQuery.isPending}>
              {t('assets.create')}
            </Button>
          )}
        </Space>
      }
    >
      <div className="page-stack">
      <ProTable<AssetSummaryDto, { keyword?: string }>
        headerTitle={t('assets.list')}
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
        locale={{ emptyText: <Empty description={t('assets.empty')} /> }}
        loading={listQuery.isLoading || listQuery.isFetching}
        dataSource={listQuery.data?.items ?? []}
        pagination={{
          current: page,
          pageSize,
          total: listQuery.data?.total ?? 0,
          showSizeChanger: true,
          pageSizeOptions: ['10', '20', '50', '100'],
          showTotal: (total) => t('assets.total', { total }),
          onChange: (p, ps) => {
            setPage(p);
            setPageSize(ps);
          },
        }}
        columns={resizableColumns}
        components={tableComponents}
      />

      <Drawer
        title={t('assets.detail')}
        open={Boolean(detailId)}
        onClose={() => setDetailId(null)}
        size={480}
        loading={detailQuery.isLoading}
      >
        {detailQuery.data && (
          <ProDescriptions<AssetDetailDto>
            dataSource={detailQuery.data}
            column={1}
            bordered
            size="small"
            columns={[
              { title: t('assets.code'), dataIndex: 'assetCode' },
              { title: t('assets.name'), dataIndex: 'name' },
              { title: t('assets.category'), dataIndex: 'category' },
              { title: t('assets.department'), dataIndex: 'departmentName' },
              { title: t('common.status'), render: (_, record) => assetStatus(record.isActive) },
              { title: t('assets.notes'), dataIndex: 'notes' },
            ]}
          />
        )}
      </Drawer>

      <ModalForm<AssetFormValues>
        title={editing ? t('assets.edit') : t('assets.create')}
        open={modalOpen}
        form={assetForm}
        width={520}
        initialValues={editing ?? undefined}
        preserve={false}
        modalProps={{ okText: t('assets.ok'), destroyOnHidden: true, onCancel: () => setModalOpen(false) }}
        submitter={{ submitButtonProps: { loading: createMutation.isPending || updateMutation.isPending } }}
        onFinish={handleSubmit}
      >
        <Form.Item
          name="assetCode"
          label={t('assets.code')}
          rules={[{ required: true, message: t('assets.codeRequired') }]}
        >
          <Input disabled={Boolean(editing)} maxLength={50} />
        </Form.Item>
        <Form.Item
          name="name"
          label={t('assets.name')}
          rules={[{ required: true, message: t('assets.nameRequired') }]}
        >
          <Input maxLength={120} />
        </Form.Item>
        <Form.Item
          name="category"
          label={t('assets.categoryLabel')}
          rules={[{ required: true, message: t('assets.categoryRequired') }]}
        >
          <Input maxLength={60} />
        </Form.Item>
        <Form.Item name="notes" label={t('assets.notes')}>
          <Input.TextArea rows={3} maxLength={500} />
        </Form.Item>
      </ModalForm>
      </div>
    </PageContainer>
  );
};
