import { PositionTransfers } from '../components/PositionTransfers';
import React, { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { PageContainer } from '@ant-design/pro-components/layout';
import {
  Alert,
  App as AntdApp,
  Button,
  DatePicker,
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
import dayjs, { type Dayjs } from 'dayjs';
import { keepPreviousData, useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useNavigate, useSearchParams } from 'react-router-dom';
import { ApiError } from '@/api/client';
import { useAuthAccess } from '@/app/providers/AuthContext';
import { useDisplayFormat } from '@/app/providers/UserPreferencesContext';
import { AdminTable } from '@/shared/components/AdminTable';
import { DictSelect, DictTag } from '@/shared/components/DictComponents';
import { DetailDrawer, EditDrawer } from '@/shared/components/EditDrawer';
import { DepartmentTreeSelect } from '@/shared/components/OrgSelectors';
import { SearchForm } from '@/shared/components/SearchForm';
import { applyApiFormError } from '@/shared/utils/formErrors';
import { useI18n } from '@/shared/i18n';
import { organizationApi } from '../api';
import { BUTTON_CODES } from '../constants/buttonCodes';
import { positionsKeys } from '../api/queryKeys';
import type { PositionDto } from '../types';

interface PositionSearchValues {
  keyword?: string;
  departmentId?: string;
  isActive?: 'true' | 'false';
  category?: string;
  createdDateRange?: [Dayjs, Dayjs];
}

interface PositionFormValues {
  code: string;
  name: string;
  departmentId: string;
  category?: string;
  description?: string;
  sortOrder?: number;
}

const POSITION_CATEGORY_DICT = 'position_category';
const EMPTY_POSITIONS: PositionDto[] = [];
const EMPTY_KEYS: React.Key[] = [];

export const PositionsPage: React.FC = () => {
  const { message } = AntdApp.useApp();
  const { t } = useI18n();
  const { hasPermission, hasButton, isModuleEnabled } = useAuthAccess();
  const { formatDateTime, toUtcDateRange, displayConfig } = useDisplayFormat();
  const navigate = useNavigate();
  const qc = useQueryClient();
  const [searchParams, setSearchParams] = useSearchParams();

  const canManage = hasPermission('positions.manage');
  const canCreate = canManage && hasButton(BUTTON_CODES.POSITIONS_CREATE);
  const canEdit = canManage && hasButton(BUTTON_CODES.POSITIONS_EDIT);
  const canToggle = canManage && hasButton(BUTTON_CODES.POSITIONS_TOGGLE);
  const canReadUsers = hasPermission('users.read');
  const transfersActive = isModuleEnabled('transfers') && isModuleEnabled('files');

  const rawPage = Number(searchParams.get('page') ?? '1');
  const rawPageSize = Number(searchParams.get('pageSize') ?? '20');
  const page = Number.isFinite(rawPage) ? Math.max(1, Math.trunc(rawPage)) : 1;
  const pageSize = Number.isFinite(rawPageSize) ? Math.min(100, Math.max(10, Math.trunc(rawPageSize))) : 20;
  const keyword = searchParams.get('keyword') ?? '';
  const departmentId = searchParams.get('departmentId') ?? undefined;
  const isActiveParam = searchParams.get('isActive');
  const isActive = isActiveParam === 'true' ? true : isActiveParam === 'false' ? false : undefined;
  const category = searchParams.get('category') ?? undefined;
  const startDate = searchParams.get('startDate') ?? undefined;
  const endDate = searchParams.get('endDate') ?? undefined;

  const [searchForm] = Form.useForm<PositionSearchValues>();
  const searchParamsKey = searchParams.toString();
  const [selectionState, setSelectionState] = useState<{ key: string; ids: React.Key[] }>({
    key: searchParamsKey,
    ids: [],
  });
  const selectedRowKeys = useMemo(
    () => (selectionState.key === searchParamsKey ? selectionState.ids : EMPTY_KEYS),
    [searchParamsKey, selectionState],
  );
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
    const startD = startDate ? dayjs(startDate) : null;
    const endD = endDate ? dayjs(endDate) : null;
    searchForm.setFieldsValue({
      keyword: keyword || undefined,
      departmentId,
      isActive: isActiveParam === 'true' || isActiveParam === 'false' ? isActiveParam : undefined,
      category,
      createdDateRange: startD && endD && startD.isValid() && endD.isValid() ? [startD, endD] : undefined,
    });
  }, [category, departmentId, endDate, isActiveParam, keyword, searchForm, startDate]);

  const listParams = useMemo(() => {
    const { fromUtc, toUtc } = toUtcDateRange(startDate, endDate);
    return {
      page,
      pageSize,
      keyword: keyword || undefined,
      departmentId,
      isActive,
      category,
      createdFromUtc: fromUtc,
      createdToUtc: toUtc,
    };
  }, [category, departmentId, endDate, isActive, keyword, page, pageSize, startDate, toUtcDateRange]);

  const listQuery = useQuery({
    queryKey: positionsKeys.list(listParams),
    queryFn: ({ signal }) => organizationApi.listPositions(listParams, signal),
    placeholderData: keepPreviousData,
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
        category: editDetailQuery.data.category ?? undefined,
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
      category?: string;
      startDate?: string;
      endDate?: string;
    }) => {
      const params = new URLSearchParams();
      if (next.page && next.page > 1) params.set('page', String(next.page));
      if (next.pageSize && next.pageSize !== 20) params.set('pageSize', String(next.pageSize));
      if (next.keyword?.trim()) params.set('keyword', next.keyword.trim());
      if (next.departmentId) params.set('departmentId', next.departmentId);
      if (next.isActive) params.set('isActive', next.isActive);
      if (next.category) params.set('category', next.category);
      if (next.startDate) params.set('startDate', next.startDate);
      if (next.endDate) params.set('endDate', next.endDate);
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
      const normalizedCategory = values.category?.trim() ? values.category.trim() : null;
      if (editingId) {
        const current = editDetailQuery.data;
        if (!current) throw new Error(t('organization.positionNotLoaded'));
        return organizationApi.updatePosition(editingId, {
          rowVersion: current.rowVersion,
          code: values.code.trim(),
          name: values.name.trim(),
          departmentId: values.departmentId,
          // Preserve untouched historical/deactivated dictionary category on unrelated edits
          category: normalizedCategory,
          description: values.description?.trim() ? values.description.trim() : null,
          sortOrder: values.sortOrder ?? 0,
        });
      }
      return organizationApi.createPosition({
        code: values.code.trim(),
        name: values.name.trim(),
        departmentId: values.departmentId,
        category: normalizedCategory,
        description: values.description?.trim() ? values.description.trim() : null,
        sortOrder: values.sortOrder ?? 0,
      });
    },
    onSuccess: async () => {
      message.success(editingId ? t('organization.positionUpdated') : t('organization.positionCreated'));
      closeEditDrawer();
      await qc.invalidateQueries({ queryKey: positionsKeys.all });
    },
    onError: (err) => {
      if (err instanceof ApiError && err.status === 409 && err.code === 'POSITION_VERSION_CONFLICT') {
        setConflictMsg(err.localizedMessage ?? t('organization.positionConflict'));
        return;
      }
      const applied = applyApiFormError(editForm, err, {
        validFields: new Set(['code', 'name', 'departmentId', 'category', 'description', 'sortOrder']),
        fallbackMessage: t('organization.positionSaveFail'),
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
      message.success(pos.isActive ? t('organization.positionDeactivated') : t('organization.positionActivated'));
      await qc.invalidateQueries({ queryKey: positionsKeys.all });
    },
  });

  const togglePosition = toggleMutation.mutate;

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
      { title: t('organization.positionCode'), dataIndex: 'code', key: 'code', width: 140 },
      { title: t('organization.positionName'), dataIndex: 'name', key: 'name', width: 160 },
      { title: t('organization.positionDepartment'), dataIndex: 'departmentName', key: 'departmentName', width: 160 },
      {
        title: t('organization.positionCategory'),
        dataIndex: 'category',
        key: 'category',
        width: 140,
        render: (val: string | null | undefined, record) => (
          <DictTag
            typeCode={POSITION_CATEGORY_DICT}
            value={val}
            fallbackLabel={record.categoryLabel}
          />
        ),
      },
      {
        title: t('organization.positionActiveUsers'),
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
              {t('organization.positionActiveUsersCount', { count })}
            </Button>
          ) : (
            <span>{count}</span>
          ),
      },
      { title: t('common.sortOrder'), dataIndex: 'sortOrder', key: 'sortOrder', width: 80 },
      {
        title: t('common.description'),
        dataIndex: 'description',
        key: 'description',
        ellipsis: true,
        render: (val?: string | null) => val || '-',
      },
      {
        title: t('common.status'),
        dataIndex: 'isActive',
        key: 'isActive',
        width: 90,
        render: (active: boolean) => (
          <Tag color={active ? 'success' : 'default'}>
            {active ? t('common.enabled') : t('common.disabled')}
          </Tag>
        ),
      },
      {
        title: t('common.createdAt'),
        dataIndex: 'createdAtUtc',
        key: 'createdAtUtc',
        width: 170,
        render: (val: string) => formatDateTime(val),
      },
      {
        title: t('common.updatedAt'),
        dataIndex: 'updatedAtUtc',
        key: 'updatedAtUtc',
        width: 170,
        render: (val: string) => formatDateTime(val),
      },
      {
        title: t('common.actions'),
        key: 'actions',
        fixed: 'right',
        render: (_, record) => (
          <Space className="table-row-actions" size={2}>
            <Button type="link" size="small" icon={<EyeOutlined />} onClick={() => setDetailId(record.id)}>
              {t('common.detail')}
            </Button>
            {canEdit && (
              <Button type="link" size="small" icon={<EditOutlined />} onClick={() => openEdit(record)}>
                {t('common.edit')}
              </Button>
            )}
            {canToggle && (
              <Popconfirm
                title={
                  record.isActive
                    ? t('organization.positionToggleDeactivateTitle', { name: record.name })
                    : t('organization.positionToggleActivateTitle', { name: record.name })
                }
                description={
                  record.isActive
                    ? record.activeUserCount > 0
                      ? t('organization.positionToggleBlockedDesc', { count: record.activeUserCount })
                      : t('organization.positionToggleDeactivateDesc')
                    : t('organization.positionToggleActivateDesc')
                }
                onConfirm={() => togglePosition(record)}
                okText={t('common.confirm')}
                cancelText={t('common.cancel')}
              >
                <Button
                  type="link"
                  size="small"
                  danger={record.isActive}
                  icon={record.isActive ? <StopOutlined /> : <CheckCircleOutlined />}
                >
                  {record.isActive ? t('common.disabled') : t('common.enabled')}
                </Button>
              </Popconfirm>
            )}
          </Space>
        ),
      },
    ],
    [canEdit, canReadUsers, canToggle, formatDateTime, navigate, openEdit, t, togglePosition],
  );

  const refetchPositions = listQuery.refetch;
  const handleRefresh = useCallback(() => {
    void refetchPositions();
  }, [refetchPositions]);

  const handlePageChange = useCallback(
    (nextPage: number, nextPageSize: number) => {
      setSelectedRowKeys([]);
      updateUrl({
        page: nextPage,
        pageSize: nextPageSize,
        keyword,
        departmentId,
        isActive: isActiveParam ?? undefined,
        category,
        startDate,
        endDate,
      });
    },
    [category, departmentId, endDate, isActiveParam, keyword, setSelectedRowKeys, startDate, updateUrl],
  );

  const tableSelection = useMemo(
    () => ({
      selectedRowKeys,
      onChange: setSelectedRowKeys,
    }),
    [selectedRowKeys, setSelectedRowKeys],
  );

  return (
    <PageContainer
      title={<h1>{t('organization.positionsTitle')}</h1>}
      content={t('organization.positionsSubtitle')}
      extra={
        <Space wrap>
          {transfersActive && (
            <PositionTransfers
              filter={listParams}
              current={listQuery.data?.items.map((item) => item.id) ?? []}
              selected={selectedRowKeys.map(String)}
              refresh={() => void listQuery.refetch()}
              canImport={canManage && hasPermission('positions.import') && hasButton(BUTTON_CODES.POSITIONS_IMPORT)}
              canExport={hasPermission('positions.export') && hasButton(BUTTON_CODES.POSITIONS_EXPORT)}
            />
          )}
          {canCreate && (
            <Button type="primary" icon={<PlusOutlined />} onClick={openCreate}>
              {t('organization.positionCreate')}
            </Button>
          )}
        </Space>
      }
    >
      <div className="page-stack">
        <SearchForm<PositionSearchValues>
          form={searchForm}
          loading={listQuery.isFetching}
          defaultExpanded={Boolean(isActiveParam || category || startDate || endDate)}
          onSearch={(values) => {
            setSelectedRowKeys([]);
            updateUrl({
              page: 1,
              pageSize,
              keyword: values.keyword,
              departmentId: values.departmentId,
              isActive: values.isActive,
              category: values.category,
              startDate: values.createdDateRange?.[0]?.format('YYYY-MM-DD'),
              endDate: values.createdDateRange?.[1]?.format('YYYY-MM-DD'),
            });
          }}
          onReset={() => {
            setSelectedRowKeys([]);
            updateUrl({ page: 1, pageSize });
          }}
          primaryFields={
            <>
              <Form.Item name="keyword" label={t('organization.positionKeyword')} style={{ marginBottom: 12 }}>
                <Input allowClear placeholder={t('organization.positionKeywordPlaceholder')} style={{ width: 200 }} />
              </Form.Item>
              <Form.Item name="departmentId" label={t('organization.positionDepartment')} style={{ marginBottom: 12 }}>
                <DepartmentTreeSelect placeholder={t('organization.positionDepartmentFilter')} style={{ width: 220 }} />
              </Form.Item>
            </>
          }
          advancedFields={
            <>
              <Form.Item name="isActive" label={t('common.status')} style={{ marginBottom: 12 }}>
                <Select
                  allowClear
                  placeholder={t('organization.positionStatusAll')}
                  style={{ width: 140 }}
                  options={[
                    { value: 'true', label: t('common.enabled') },
                    { value: 'false', label: t('common.disabled') },
                  ]}
                />
              </Form.Item>
              <Form.Item name="category" label={t('organization.positionCategory')} style={{ marginBottom: 12 }}>
                <DictSelect
                  typeCode={POSITION_CATEGORY_DICT}
                  placeholder={t('organization.positionCategoryFilter')}
                  style={{ width: 180 }}
                />
              </Form.Item>
              <Form.Item
                name="createdDateRange"
                label={t('organization.positionCreatedDateRange')}
                tooltip={t('organization.positionCreatedDateHint', { timezone: displayConfig.timezone })}
                style={{ marginBottom: 12 }}
              >
                <DatePicker.RangePicker data-testid="positions-created-date-range" />
              </Form.Item>
            </>
          }
        />

        <AdminTable<PositionDto>
          tableKey="organization.positions"
          rowKey="id"
          title={t('organization.positionsListTitle')}
          columns={columns}
          dataSource={listQuery.data?.items ?? EMPTY_POSITIONS}
          loading={listQuery.isLoading || listQuery.isFetching}
          error={listQuery.isError ? listQuery.error : undefined}
          onRetry={handleRefresh}
          onRefresh={handleRefresh}
          total={listQuery.data?.total ?? 0}
          page={page}
          pageSize={pageSize}
          onPageChange={handlePageChange}
          selection={tableSelection}
          emptyDescription={t('organization.positionsEmpty')}
        />

        <EditDrawer
          open={editDrawerOpen}
          title={editingId ? t('organization.positionEdit') : t('organization.positionCreate')}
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
              label={t('organization.positionDepartment')}
              name="departmentId"
              rules={[{ required: true, message: t('organization.positionDepartmentRequired') }]}
            >
              <DepartmentTreeSelect
                disableInactive
                allowClear={false}
                placeholder={t('organization.positionDepartmentPlaceholder')}
              />
            </Form.Item>
            <Form.Item
              label={t('organization.positionCode')}
              name="code"
              rules={[{ required: true, message: t('organization.positionCodeRequired') }]}
            >
              <Input maxLength={50} placeholder={t('organization.positionCodePlaceholder')} />
            </Form.Item>
            <Form.Item
              label={t('organization.positionName')}
              name="name"
              rules={[{ required: true, message: t('organization.positionNameRequired') }]}
            >
              <Input maxLength={100} placeholder={t('organization.positionNamePlaceholder')} />
            </Form.Item>
            <Form.Item label={t('organization.positionCategory')} name="category">
              <DictSelect
                typeCode={POSITION_CATEGORY_DICT}
                placeholder={t('organization.positionCategoryPlaceholder')}
              />
            </Form.Item>
            <Form.Item label={t('common.sortOrder')} name="sortOrder">
              <InputNumber min={0} max={100000} precision={0} style={{ width: '100%' }} />
            </Form.Item>
            <Form.Item label={t('organization.positionDescription')} name="description">
              <Input.TextArea rows={3} maxLength={300} placeholder={t('organization.positionDescriptionPlaceholder')} />
            </Form.Item>
          </Form>
        </EditDrawer>

        <DetailDrawer
          open={Boolean(detailId)}
          title={t('organization.positionDetail')}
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
                  title={t('organization.positionActiveUsersAlert', { count: detailQuery.data.activeUserCount })}
                  description={t('organization.positionActiveUsersAlertDesc')}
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
                        {t('organization.positionViewUsers')}
                      </Button>
                    )
                  }
                />
              )}
              <Descriptions bordered size="small" column={1}>
                <Descriptions.Item label={t('organization.positionCode')}>{detailQuery.data.code}</Descriptions.Item>
                <Descriptions.Item label={t('organization.positionName')}>{detailQuery.data.name}</Descriptions.Item>
                <Descriptions.Item label={t('organization.positionDepartment')}>
                  {detailQuery.data.departmentName}
                </Descriptions.Item>
                <Descriptions.Item label={t('organization.positionCategory')}>
                  <DictTag
                    typeCode={POSITION_CATEGORY_DICT}
                    value={detailQuery.data.category}
                    fallbackLabel={detailQuery.data.categoryLabel}
                  />
                </Descriptions.Item>
                <Descriptions.Item label={t('common.status')}>
                  <Tag color={detailQuery.data.isActive ? 'success' : 'default'}>
                    {detailQuery.data.isActive ? t('common.enabled') : t('common.disabled')}
                  </Tag>
                </Descriptions.Item>
                <Descriptions.Item label={t('organization.positionActiveUsers')}>
                  {detailQuery.data.activeUserCount}
                </Descriptions.Item>
                <Descriptions.Item label={t('common.sortOrder')}>{detailQuery.data.sortOrder}</Descriptions.Item>
                <Descriptions.Item label={t('organization.positionDescription')}>
                  {detailQuery.data.description || <Typography.Text type="secondary">{t('common.none')}</Typography.Text>}
                </Descriptions.Item>
                <Descriptions.Item label={t('common.createdAt')}>
                  {formatDateTime(detailQuery.data.createdAtUtc)}
                </Descriptions.Item>
                <Descriptions.Item label={t('common.updatedAt')}>
                  {formatDateTime(detailQuery.data.updatedAtUtc)}
                </Descriptions.Item>
              </Descriptions>
            </Space>
          )}
        </DetailDrawer>
      </div>
    </PageContainer>
  );
};
