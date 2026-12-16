import { PositionTransfers } from './PositionTransfers';
import React, { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { PageContainer } from '@ant-design/pro-components/layout';
import {
  Alert,
  App as AntdApp,
  Button,
  Descriptions,
  Form,
  Input,
  InputNumber,
  Popconfirm,
  Select,
  Space,
  Tag,
  Typography,
  type TableColumnsType,
} from 'antd';
import {
  CheckCircleOutlined,
  EditOutlined,
  EyeOutlined,
  PlusOutlined,
  StopOutlined,
  TeamOutlined,
} from '@ant-design/icons';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useNavigate, useSearchParams } from 'react-router-dom';
import { ApiError } from '@/api/client';
import { useAuth } from '@/app/AuthContext';
import { useDisplayFormat } from '@/app/UserPreferencesContext';
import { AdminTable } from '@/shared/components/AdminTable';
import { DetailDrawer, EditDrawer } from '@/shared/components/EditDrawer';
import { DepartmentTreeSelect } from '@/shared/components/OrgSelectors';
import { SearchForm } from '@/shared/components/SearchForm';
import { applyApiFormError } from '@/shared/formErrors';
import { organizationApi } from './api';
import { BUTTON_CODES } from './buttonCodes';
import { positionsKeys } from './queryKeys';
import type { PositionDto } from './types';

interface PositionSearchValues {
  keyword?: string;
  departmentId?: string;
  isActive?: 'true' | 'false';
}

interface PositionFormValues {
  code: string;
  name: string;
  departmentId: string;
  description?: string;
  sortOrder?: number;
}

export const PositionsPage: React.FC = () => {
  const { message } = AntdApp.useApp();
  const { hasPermission, hasButton } = useAuth();
  const { formatDateTime } = useDisplayFormat();
  const navigate = useNavigate();
  const qc = useQueryClient();
  const [searchParams, setSearchParams] = useSearchParams();

  const canManage = hasPermission('positions.manage');
  const canCreate = canManage && hasButton(BUTTON_CODES.POSITIONS_CREATE);
  const canEdit = canManage && hasButton(BUTTON_CODES.POSITIONS_EDIT);
  const canToggle = canManage && hasButton(BUTTON_CODES.POSITIONS_TOGGLE);
  const canReadUsers = hasPermission('users.read');

  const rawPage = Number(searchParams.get('page') ?? '1');
  const rawPageSize = Number(searchParams.get('pageSize') ?? '20');
  const page = Number.isFinite(rawPage) ? Math.max(1, Math.trunc(rawPage)) : 1;
  const pageSize = Number.isFinite(rawPageSize) ? Math.min(100, Math.max(10, Math.trunc(rawPageSize))) : 20;
  const keyword = searchParams.get('keyword') ?? '';
  const departmentId = searchParams.get('departmentId') ?? undefined;
  const isActiveParam = searchParams.get('isActive');
  const isActive = isActiveParam === 'true' ? true : isActiveParam === 'false' ? false : undefined;

  const [searchForm] = Form.useForm<PositionSearchValues>();
  const searchParamsKey = searchParams.toString();
  const [selectionState, setSelectionState] = useState<{ key: string; ids: React.Key[] }>({
    key: searchParamsKey,
    ids: [],
  });
  const selectedRowKeys = selectionState.key === searchParamsKey ? selectionState.ids : [];
  const setSelectedRowKeys = useCallback(
    (ids: React.Key[]) => setSelectionState({ key: searchParamsKey, ids }),
    [searchParamsKey],
  );

  const [editDrawerOpen, setEditDrawerOpen] = useState(false);
  const [editingId, setEditingId] = useState<string | null>(null);
  const [editForm] = Form.useForm<PositionFormValues>();
  const [formDirty, setFormDirty] = useState(false);
  const [formError, setFormError] = useState<string | null>(null);
  const [conflictMsg, setConflictMsg] = useState<string | null>(null);
  const [detailId, setDetailId] = useState<string | null>(null);
  const hydratedEditKeyRef = useRef<string | null>(null);

  useEffect(() => {
    searchForm.setFieldsValue({
      keyword: keyword || undefined,
      departmentId,
      isActive: isActiveParam === 'true' || isActiveParam === 'false' ? isActiveParam : undefined,
    });
  }, [departmentId, isActiveParam, keyword, searchForm]);

  const listParams = useMemo(
    () => ({
      page,
      pageSize,
      keyword: keyword || undefined,
      departmentId,
      isActive,
    }),
    [departmentId, isActive, keyword, page, pageSize],
  );

  const listQuery = useQuery({
    queryKey: positionsKeys.list(listParams),
    queryFn: ({ signal }) => organizationApi.listPositions(listParams, signal),
  });

  const editDetailQuery = useQuery({
    queryKey: positionsKeys.detail(editingId ?? ''),
    queryFn: ({ signal }) => organizationApi.getPosition(editingId!, signal),
    enabled: editDrawerOpen && Boolean(editingId),
    staleTime: 0,
  });

  const detailQuery = useQuery({
    queryKey: positionsKeys.detail(detailId ?? ''),
    queryFn: ({ signal }) => organizationApi.getPosition(detailId!, signal),
    enabled: Boolean(detailId),
    staleTime: 0,
  });

  useEffect(() => {
    if (!editDrawerOpen) {
      hydratedEditKeyRef.current = null;
      return;
    }
    if (!editingId) {
      if (hydratedEditKeyRef.current !== '__create__') {
        editForm.resetFields();
        editForm.setFieldsValue({ sortOrder: 0 });
        hydratedEditKeyRef.current = '__create__';
      }
      return;
    }
    if (
      editDetailQuery.data
      && !editDetailQuery.isFetching
      && !editDetailQuery.isError
      && hydratedEditKeyRef.current !== editingId
    ) {
      editForm.resetFields();
      editForm.setFieldsValue({
        code: editDetailQuery.data.code,
        name: editDetailQuery.data.name,
        departmentId: editDetailQuery.data.departmentId,
        description: editDetailQuery.data.description ?? undefined,
        sortOrder: editDetailQuery.data.sortOrder,
      });
      hydratedEditKeyRef.current = editingId;
    }
  }, [editDetailQuery.data, editDetailQuery.isError, editDetailQuery.isFetching, editDrawerOpen, editForm, editingId]);

  const updateUrl = useCallback(
    (next: {
      page?: number;
      pageSize?: number;
      keyword?: string;
      departmentId?: string;
      isActive?: string;
    }) => {
      const params = new URLSearchParams();
      if (next.page && next.page > 1) params.set('page', String(next.page));
      if (next.pageSize && next.pageSize !== 20) params.set('pageSize', String(next.pageSize));
      if (next.keyword?.trim()) params.set('keyword', next.keyword.trim());
      if (next.departmentId) params.set('departmentId', next.departmentId);
      if (next.isActive) params.set('isActive', next.isActive);
      setSearchParams(params);
    },
    [setSearchParams],
  );

  const closeEditDrawer = useCallback(() => {
    setEditDrawerOpen(false);
    setEditingId(null);
    setFormDirty(false);
    setFormError(null);
    setConflictMsg(null);
    editForm.resetFields();
  }, [editForm]);

  const saveMutation = useMutation({
    mutationFn: async (values: PositionFormValues) => {
      if (editingId) {
        const current = editDetailQuery.data;
        if (!current) throw new Error('岗位详情尚未加载');
        return organizationApi.updatePosition(editingId, {
          rowVersion: current.rowVersion,
          code: values.code.trim(),
          name: values.name.trim(),
          departmentId: values.departmentId,
          description: values.description?.trim() ? values.description.trim() : null,
          sortOrder: values.sortOrder ?? 0,
        });
      }
      return organizationApi.createPosition({
        code: values.code.trim(),
        name: values.name.trim(),
        departmentId: values.departmentId,
        description: values.description?.trim() ? values.description.trim() : null,
        sortOrder: values.sortOrder ?? 0,
      });
    },
    onSuccess: async () => {
      message.success(editingId ? '岗位信息已更新' : '岗位已创建');
      closeEditDrawer();
      await qc.invalidateQueries({ queryKey: positionsKeys.all });
    },
    onError: (err) => {
      if (err instanceof ApiError && err.status === 409 && err.code === 'POSITION_VERSION_CONFLICT') {
        setConflictMsg(err.problem?.detail ?? '岗位信息已被其他会话修改，请重新加载后再提交。');
        return;
      }
      const applied = applyApiFormError(editForm, err, {
        validFields: new Set(['code', 'name', 'departmentId', 'description', 'sortOrder']),
        fallbackMessage: '保存岗位失败',
      });
      setFormError(applied.bannerMessage);
    },
  });

  const toggleMutation = useMutation({
    mutationFn: (pos: PositionDto) =>
      organizationApi.updatePosition(pos.id, {
        rowVersion: pos.rowVersion,
        isActive: !pos.isActive,
      }),
    onSuccess: async (_, pos) => {
      message.success(pos.isActive ? '岗位已停用' : '岗位已启用');
      await qc.invalidateQueries({ queryKey: positionsKeys.all });
    },
  });

  const openCreate = useCallback(() => {
    setEditingId(null);
    setFormDirty(false);
    setFormError(null);
    setConflictMsg(null);
    setEditDrawerOpen(true);
  }, []);

  const openEdit = useCallback((pos: PositionDto) => {
    setEditingId(pos.id);
    setFormDirty(false);
    setFormError(null);
    setConflictMsg(null);
    setEditDrawerOpen(true);
  }, []);

  const columns = useMemo<TableColumnsType<PositionDto>>(
    () => [
      { title: '岗位编码', dataIndex: 'code', key: 'code', width: 140 },
      { title: '岗位名称', dataIndex: 'name', key: 'name', width: 160 },
      { title: '所属部门', dataIndex: 'departmentName', key: 'departmentName', width: 160 },
      {
        title: '在岗人数',
        dataIndex: 'activeUserCount',
        key: 'activeUserCount',
        width: 110,
        render: (count: number, record) =>
          count > 0 && canReadUsers ? (
            <Button
              type="link"
              size="small"
              icon={<TeamOutlined />}
              style={{ padding: 0 }}
              onClick={() => navigate(`/organization/users?positionId=${encodeURIComponent(record.id)}`)}
            >
              {count} 人
            </Button>
          ) : (
            <span>{count}</span>
          ),
      },
      { title: '排序', dataIndex: 'sortOrder', key: 'sortOrder', width: 80 },
      {
        title: '说明',
        dataIndex: 'description',
        key: 'description',
        ellipsis: true,
        render: (val?: string | null) => val || '-',
      },
      {
        title: '状态',
        dataIndex: 'isActive',
        key: 'isActive',
        width: 90,
        render: (active: boolean) => (
          <Tag color={active ? 'success' : 'default'}>{active ? '启用' : '停用'}</Tag>
        ),
      },
      {
        title: '更新时间',
        dataIndex: 'updatedAtUtc',
        key: 'updatedAtUtc',
        width: 170,
        render: (val: string) => formatDateTime(val),
      },
      {
        title: '操作',
        key: 'actions',
        width: 210,
        fixed: 'right',
        render: (_, record) => (
          <Space size="small">
            <Button type="link" size="small" icon={<EyeOutlined />} onClick={() => setDetailId(record.id)}>
              详情
            </Button>
            {canEdit && (
              <Button type="link" size="small" icon={<EditOutlined />} onClick={() => openEdit(record)}>
                编辑
              </Button>
            )}
            {canToggle && (
              <Popconfirm
                title={record.isActive ? `确认停用岗位「${record.name}」？` : `确认启用岗位「${record.name}」？`}
                description={
                  record.isActive
                    ? record.activeUserCount > 0
                      ? `当前仍有 ${record.activeUserCount} 名在岗人员，停用将被拒绝，请先在用户管理中办理调岗。`
                      : '停用后新入职或调岗不可再选择该岗位，历史记录保留原名称。'
                    : '启用后该岗位可重新分配给所属部门员工。'
                }
                onConfirm={() => toggleMutation.mutate(record)}
                okText="确认"
                cancelText="取消"
              >
                <Button
                  type="link"
                  size="small"
                  danger={record.isActive}
                  icon={record.isActive ? <StopOutlined /> : <CheckCircleOutlined />}
                >
                  {record.isActive ? '停用' : '启用'}
                </Button>
              </Popconfirm>
            )}
          </Space>
        ),
      },
    ],
    [canEdit, canReadUsers, canToggle, formatDateTime, navigate, openEdit, toggleMutation],
  );

  return (
    <PageContainer
      title={<h1>岗位管理</h1>}
      content="岗位属于单个部门且编码全局唯一；岗位仅描述组织职责，不隐式授予任何系统角色"
      extra={<Space wrap>
        <PositionTransfers filter={listParams} current={listQuery.data?.items.map(item => item.id) ?? []}
          selected={selectedRowKeys.map(String)} refresh={() => void listQuery.refetch()}
          canImport={canManage && hasPermission('positions.import') && hasButton(BUTTON_CODES.POSITIONS_IMPORT)}
          canExport={hasPermission('positions.export') && hasButton(BUTTON_CODES.POSITIONS_EXPORT)} />
        {canCreate && (
          <Button type="primary" icon={<PlusOutlined />} onClick={openCreate}>
            新建岗位
          </Button>
        )}
      </Space>}
    >
      <div className="page-stack">
        <SearchForm<PositionSearchValues>
          form={searchForm}
          loading={listQuery.isFetching}
          defaultExpanded={Boolean(isActiveParam)}
          onSearch={(values) => {
            setSelectedRowKeys([]);
            updateUrl({
              page: 1,
              pageSize,
              keyword: values.keyword,
              departmentId: values.departmentId,
              isActive: values.isActive,
            });
          }}
          onReset={() => {
            setSelectedRowKeys([]);
            updateUrl({ page: 1, pageSize });
          }}
          primaryFields={
            <>
              <Form.Item name="keyword" label="关键字" style={{ marginBottom: 12 }}>
                <Input allowClear placeholder="编码或岗位名称" style={{ width: 200 }} />
              </Form.Item>
              <Form.Item name="departmentId" label="所属部门" style={{ marginBottom: 12 }}>
                <DepartmentTreeSelect placeholder="按部门筛选" style={{ width: 220 }} />
              </Form.Item>
            </>
          }
          advancedFields={
            <Form.Item name="isActive" label="状态" style={{ marginBottom: 12 }}>
              <Select
                allowClear
                placeholder="全部状态"
                style={{ width: 140 }}
                options={[
                  { value: 'true', label: '启用' },
                  { value: 'false', label: '停用' },
                ]}
              />
            </Form.Item>
          }
        />

        <AdminTable<PositionDto>
          tableKey="organization.positions"
          rowKey="id"
          title="岗位列表"
          columns={columns}
          dataSource={listQuery.data?.items ?? []}
          loading={listQuery.isLoading || listQuery.isFetching}
          error={listQuery.isError ? listQuery.error : undefined}
          onRetry={() => void listQuery.refetch()}
          onRefresh={() => void listQuery.refetch()}
          total={listQuery.data?.total ?? 0}
          page={page}
          pageSize={pageSize}
          onPageChange={(nextPage, nextPageSize) => {
            setSelectedRowKeys([]);
            updateUrl({
              page: nextPage,
              pageSize: nextPageSize,
              keyword,
              departmentId,
              isActive: isActiveParam ?? undefined,
            });
          }}
          selection={{
            selectedRowKeys,
            onChange: setSelectedRowKeys,
          }}
          emptyDescription="暂无符合条件的岗位"
        />

        <EditDrawer
          open={editDrawerOpen}
          title={editingId ? '编辑岗位' : '新建岗位'}
          loading={Boolean(editingId) && (editDetailQuery.isLoading || editDetailQuery.isFetching)}
          loadError={editingId && editDetailQuery.isError ? editDetailQuery.error : undefined}
          onRetryLoad={() => {
            hydratedEditKeyRef.current = null;
            void editDetailQuery.refetch();
          }}
          submitting={saveMutation.isPending}
          isDirty={formDirty}
          errorMessage={formError}
          conflictMessage={conflictMsg}
          onReloadConflict={() => {
            setConflictMsg(null);
            setFormDirty(false);
            hydratedEditKeyRef.current = null;
            void editDetailQuery.refetch();
          }}
          onClose={closeEditDrawer}
          onSubmit={() => {
            setFormError(null);
            setConflictMsg(null);
            void editForm
              .validateFields()
              .then((vals) => saveMutation.mutate(vals))
              .catch(() => {});
          }}
        >
          <Form<PositionFormValues>
            form={editForm}
            layout="vertical"
            onValuesChange={() => setFormDirty(true)}
          >
            <Form.Item
              label="所属部门"
              name="departmentId"
              rules={[{ required: true, message: '请选择所属部门' }]}
            >
              <DepartmentTreeSelect disableInactive allowClear={false} placeholder="选择所属有效部门" />
            </Form.Item>
            <Form.Item
              label="岗位编码"
              name="code"
              rules={[{ required: true, message: '请输入岗位编码' }]}
            >
              <Input maxLength={50} placeholder="例如：DEV-SR-01" />
            </Form.Item>
            <Form.Item
              label="岗位名称"
              name="name"
              rules={[{ required: true, message: '请输入岗位名称' }]}
            >
              <Input maxLength={100} placeholder="例如：高级研发工程师" />
            </Form.Item>
            <Form.Item label="排序" name="sortOrder">
              <InputNumber min={0} max={100000} precision={0} style={{ width: '100%' }} />
            </Form.Item>
            <Form.Item label="岗位说明" name="description">
              <Input.TextArea rows={3} maxLength={300} placeholder="可选：简述岗位职责说明" />
            </Form.Item>
          </Form>
        </EditDrawer>

        <DetailDrawer
          open={Boolean(detailId)}
          title="岗位详情"
          loading={detailQuery.isLoading}
          error={detailQuery.isError ? detailQuery.error : undefined}
          onRetry={() => void detailQuery.refetch()}
          onClose={() => setDetailId(null)}
        >
          {detailQuery.data && (
            <Space orientation="vertical" size={16} style={{ width: '100%' }}>
              {detailQuery.data.activeUserCount > 0 && (
                <Alert
                  type="info"
                  showIcon
                  title={`当前共有 ${detailQuery.data.activeUserCount} 名在岗人员`}
                  description="停用或迁移岗位部门前，需先完成在岗人员的调岗。"
                  action={
                    canReadUsers && (
                      <Button
                        size="small"
                        onClick={() => {
                          const targetId = detailQuery.data!.id;
                          setDetailId(null);
                          navigate(`/organization/users?positionId=${encodeURIComponent(targetId)}`);
                        }}
                      >
                        查看在岗人员
                      </Button>
                    )
                  }
                />
              )}
              <Descriptions bordered size="small" column={1}>
                <Descriptions.Item label="岗位编码">{detailQuery.data.code}</Descriptions.Item>
                <Descriptions.Item label="岗位名称">{detailQuery.data.name}</Descriptions.Item>
                <Descriptions.Item label="所属部门">{detailQuery.data.departmentName}</Descriptions.Item>
                <Descriptions.Item label="状态">
                  <Tag color={detailQuery.data.isActive ? 'success' : 'default'}>
                    {detailQuery.data.isActive ? '启用' : '停用'}
                  </Tag>
                </Descriptions.Item>
                <Descriptions.Item label="在岗人数">{detailQuery.data.activeUserCount}</Descriptions.Item>
                <Descriptions.Item label="排序">{detailQuery.data.sortOrder}</Descriptions.Item>
                <Descriptions.Item label="岗位说明">
                  {detailQuery.data.description || <Typography.Text type="secondary">无</Typography.Text>}
                </Descriptions.Item>
                <Descriptions.Item label="创建时间">{formatDateTime(detailQuery.data.createdAtUtc)}</Descriptions.Item>
                <Descriptions.Item label="更新时间">{formatDateTime(detailQuery.data.updatedAtUtc)}</Descriptions.Item>
              </Descriptions>
            </Space>
          )}
        </DetailDrawer>
      </div>
    </PageContainer>
  );
};
