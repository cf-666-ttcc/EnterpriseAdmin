import { PageContainer } from '@ant-design/pro-components/layout';
import React, { useCallback, useEffect, useMemo, useState } from 'react';
import {
  App as AntdApp,
  Button,
  Form,
  Input,
  Popconfirm,
  Select,
  Space,
  Tag,
  Tooltip,
  Typography,
  type TableColumnsType,
} from 'antd';
import {
  CheckCircleOutlined,
  EditOutlined,
  EyeOutlined,
  KeyOutlined,
  PlusOutlined,
  SafetyOutlined,
  StopOutlined,
  UnlockOutlined,
} from '@ant-design/icons';
import { keepPreviousData, useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useSearchParams } from 'react-router-dom';
import { organizationApi } from '../api';
import type { UserSummaryDto } from '../types';
import { useAuth } from '@/app/providers/AuthContext';
import { useDisplayFormat } from '@/app/providers/UserPreferencesContext';
import { BUTTON_CODES } from '../constants/buttonCodes';
import { positionsKeys, usersKeys } from '../api/queryKeys';
import { AdminTable } from '@/shared/components/AdminTable';
import { DepartmentTreeSelect, PositionSelect } from '@/shared/components/OrgSelectors';
import { SearchForm } from '@/shared/components/SearchForm';
import { useI18n } from '@/shared/i18n';
import { UserDetailDrawer } from '../components/UserDetailDrawer';
import { UserEditDrawer } from '../components/UserEditDrawer';
import { UserRolesModal } from '../components/UserRolesModal';
import { UserBatchModal } from '../components/UserBatchModal';
import { ResetPasswordModal } from '../components/ResetPasswordModal';

interface UserSearchValues {
  keyword?: string;
  departmentId?: string;
  positionId?: string;
  isActive?: 'true' | 'false';
  isLockedOut?: 'true' | 'false';
}

const EMPTY_USERS: UserSummaryDto[] = [];
const EMPTY_KEYS: React.Key[] = [];

export const UsersPage: React.FC = () => {
  const { message } = AntdApp.useApp();
  const { t } = useI18n();
  const { user: currentUser, hasPermission, hasButton, refreshUser } = useAuth();
  const { formatDateTime } = useDisplayFormat();
  const canManage = hasPermission('users.manage');
  const canCreate = canManage && hasButton(BUTTON_CODES.USERS_CREATE);
  const canEdit = canManage && hasButton(BUTTON_CODES.USERS_EDIT);
  const canAssignRoles = canManage && hasButton(BUTTON_CODES.USERS_ASSIGN_ROLES);
  const canToggle = canManage && hasButton(BUTTON_CODES.USERS_TOGGLE);
  const canResetPassword = canManage && hasButton(BUTTON_CODES.USERS_RESET_PASSWORD);
  const canUnlock = canManage && hasButton(BUTTON_CODES.USERS_UNLOCK);
  const canReadRoles = hasPermission('roles.read');
  const qc = useQueryClient();
  const [searchParams, setSearchParams] = useSearchParams();

  const rawPage = Number(searchParams.get('page') ?? '1');
  const rawPageSize = Number(searchParams.get('pageSize') ?? '20');
  const page = Number.isFinite(rawPage) ? Math.max(1, Math.trunc(rawPage)) : 1;
  const pageSize = Number.isFinite(rawPageSize) ? Math.min(100, Math.max(10, Math.trunc(rawPageSize))) : 20;
  const keyword = searchParams.get('keyword') ?? '';
  const departmentId = searchParams.get('departmentId') ?? undefined;
  const positionId = searchParams.get('positionId') ?? undefined;
  const isActiveParam = searchParams.get('isActive');
  const isActive = isActiveParam === 'true' ? true : isActiveParam === 'false' ? false : undefined;
  const isLockedOutParam = searchParams.get('isLockedOut');
  const isLockedOut = isLockedOutParam === 'true' ? true : isLockedOutParam === 'false' ? false : undefined;

  const [searchForm] = Form.useForm<UserSearchValues>();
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

  const [userDrawerOpen, setUserDrawerOpen] = useState(false);
  const [editingUserId, setEditingUserId] = useState<string | null>(null);
  const [editingFallback, setEditingFallback] = useState<UserSummaryDto | null>(null);
  const [detailUserId, setDetailUserId] = useState<string | null>(null);
  const [rolesModalUser, setRolesModalUser] = useState<UserSummaryDto | null>(null);
  const [resetPasswordUser, setResetPasswordUser] = useState<UserSummaryDto | null>(null);

  useEffect(() => {
    searchForm.setFieldsValue({
      keyword: keyword || undefined,
      departmentId,
      positionId,
      isActive: isActiveParam === 'true' || isActiveParam === 'false' ? isActiveParam : undefined,
      isLockedOut: isLockedOutParam === 'true' || isLockedOutParam === 'false' ? isLockedOutParam : undefined,
    });
  }, [departmentId, isActiveParam, isLockedOutParam, keyword, positionId, searchForm]);

  const listParams = useMemo(
    () => ({
      page,
      pageSize,
      keyword: keyword || undefined,
      departmentId,
      positionId,
      isActive,
      isLockedOut,
    }),
    [departmentId, isActive, isLockedOut, keyword, page, pageSize, positionId],
  );

  const usersQuery = useQuery({
    queryKey: usersKeys.list(listParams),
    queryFn: ({ signal }) => organizationApi.listUsers(listParams, signal),
    placeholderData: keepPreviousData,
  });

  const updateUrl = useCallback(
    (next: {
      page?: number;
      pageSize?: number;
      keyword?: string;
      departmentId?: string;
      positionId?: string;
      isActive?: string;
      isLockedOut?: string;
    }) => {
      const params = new URLSearchParams();
      if (next.page && next.page > 1) params.set('page', String(next.page));
      if (next.pageSize && next.pageSize !== 20) params.set('pageSize', String(next.pageSize));
      if (next.keyword?.trim()) params.set('keyword', next.keyword.trim());
      if (next.departmentId) params.set('departmentId', next.departmentId);
      if (next.positionId) params.set('positionId', next.positionId);
      if (next.isActive) params.set('isActive', next.isActive);
      if (next.isLockedOut) params.set('isLockedOut', next.isLockedOut);
      setSearchParams(params);
    },
    [setSearchParams],
  );

  const closeUserDrawer = useCallback(() => {
    setUserDrawerOpen(false);
    setEditingUserId(null);
    setEditingFallback(null);
  }, []);

  const toggleStatusMutation = useMutation({
    mutationFn: (u: UserSummaryDto) =>
      u.isActive ? organizationApi.disableUser(u.id) : organizationApi.enableUser(u.id),
    onSuccess: async (_, u) => {
      message.success(
        u.isActive ? t('organization.userDisabledSuccess') : t('organization.userEnabledSuccess'),
      );
      await Promise.all([
        qc.invalidateQueries({ queryKey: usersKeys.all }),
        qc.invalidateQueries({ queryKey: positionsKeys.all }),
      ]);
    },
  });

  const toggleUserStatus = toggleStatusMutation.mutate;

  const unlockMutation = useMutation({
    mutationFn: (u: UserSummaryDto) => organizationApi.unlockUser(u.id),
    onSuccess: async () => {
      message.success(t('organization.userUnlockSuccess'));
      await qc.invalidateQueries({ queryKey: usersKeys.all });
    },
  });

  const unlockUser = unlockMutation.mutate;

  const openResetPasswordModal = useCallback((u: UserSummaryDto) => {
    setResetPasswordUser(u);
  }, []);

  const openCreate = useCallback(() => {
    setEditingUserId(null);
    setEditingFallback(null);
    setUserDrawerOpen(true);
  }, []);

  const openEdit = useCallback((u: UserSummaryDto) => {
    setEditingUserId(u.id);
    setEditingFallback(u);
    setUserDrawerOpen(true);
  }, []);

  const openDetail = useCallback((u: UserSummaryDto) => {
    setDetailUserId(u.id);
  }, []);

  const openRolesModal = useCallback((u: UserSummaryDto) => {
    setRolesModalUser(u);
  }, []);

  const columns = useMemo<TableColumnsType<UserSummaryDto>>(
    () => [
      { title: t('organization.userName'), dataIndex: 'userName', key: 'userName', width: 140 },
      { title: t('organization.userDisplayName'), dataIndex: 'displayName', key: 'displayName', width: 130 },
      { title: t('organization.userEmail'), dataIndex: 'email', key: 'email', width: 200, ellipsis: true },
      {
        title: t('organization.userDepartment'),
        dataIndex: 'departmentName',
        key: 'departmentName',
        width: 150,
        render: (val?: string | null) => val || '-',
      },
      {
        title: t('organization.userPrimaryPosition'),
        dataIndex: 'positionName',
        key: 'positionName',
        width: 150,
        render: (val?: string | null) => val || '-',
      },
      {
        title: t('organization.userRoles'),
        dataIndex: 'roles',
        key: 'roles',
        render: (roles: string[]) =>
          roles.length ? (
            <Space size={4} wrap>
              {roles.map((r) => (
                <Tag key={r} color="blue">
                  {r}
                </Tag>
              ))}
            </Space>
          ) : (
            <Typography.Text type="secondary">{t('organization.userUnassigned')}</Typography.Text>
          ),
      },
      {
        title: t('common.status'),
        dataIndex: 'isActive',
        key: 'isActive',
        width: 170,
        render: (active: boolean, record) => (
          <Space size={4} wrap>
            <Tag color={active ? 'success' : 'error'}>
              {active ? t('common.enabled') : t('common.accountDisabled')}
            </Tag>
            {record.isLockedOut && (
              <Tooltip
                title={
                  record.lockoutEndUtc
                    ? t('organization.userLockedUntil', { time: formatDateTime(record.lockoutEndUtc) })
                    : t('organization.userLocked')
                }
              >
                <Tag color="warning">{t('organization.userLocked')}</Tag>
              </Tooltip>
            )}
            {record.mustChangePassword && (
              <Tag color="processing">{t('organization.userMustChangePassword')}</Tag>
            )}
          </Space>
        ),
      },
      {
        title: t('common.createdAt'),
        dataIndex: 'createdAtUtc',
        key: 'createdAtUtc',
        width: 170,
        render: (v: string) => formatDateTime(v),
      },
      {
        title: t('common.actions'),
        key: 'actions',
        width: 360,
        fixed: 'right',
        render: (_, record) => (
          <Space size="small" wrap>
            <Button type="link" size="small" icon={<EyeOutlined />} onClick={() => openDetail(record)}>
              {t('common.detail')}
            </Button>
            {canEdit && (
              <Button type="link" size="small" icon={<EditOutlined />} onClick={() => openEdit(record)}>
                {t('common.edit')}
              </Button>
            )}
            {canAssignRoles && (
              <Button
                type="link"
                size="small"
                icon={<SafetyOutlined />}
                disabled={!canReadRoles || record.id === currentUser?.id}
                onClick={() => openRolesModal(record)}
              >
                {t('organization.userRoles')}
              </Button>
            )}
            {canResetPassword && (
              <Button
                type="link"
                size="small"
                icon={<KeyOutlined />}
                disabled={record.id === currentUser?.id}
                onClick={() => openResetPasswordModal(record)}
              >
                {t('organization.userResetPassword')}
              </Button>
            )}
            {canUnlock && record.isLockedOut && (
              <Popconfirm
                title={t('organization.userUnlockConfirm', { name: record.userName })}
                description={t('organization.userUnlockDesc')}
                onConfirm={() => unlockUser(record)}
                okText={t('common.confirm')}
                cancelText={t('common.cancel')}
              >
                <Button type="link" size="small" icon={<UnlockOutlined />}>
                  {t('organization.userUnlock')}
                </Button>
              </Popconfirm>
            )}
            {canToggle && (
              <Popconfirm
                title={
                  record.isActive
                    ? t('organization.userDisableConfirm', { name: record.userName })
                    : t('organization.userEnableConfirm', { name: record.userName })
                }
                description={
                  record.isActive
                    ? t('organization.userDisableDesc')
                    : t('organization.userEnableDesc')
                }
                onConfirm={() => toggleUserStatus(record)}
                okText={t('common.confirm')}
                cancelText={t('common.cancel')}
              >
                <Button
                  type="link"
                  size="small"
                  danger={record.isActive}
                  icon={record.isActive ? <StopOutlined /> : <CheckCircleOutlined />}
                >
                  {record.isActive ? t('common.accountDisabled') : t('common.enabled')}
                </Button>
              </Popconfirm>
            )}
          </Space>
        ),
      },
    ],
    [canAssignRoles, canEdit, canReadRoles, canResetPassword, canToggle, canUnlock, currentUser?.id, formatDateTime, openDetail, openEdit, openResetPasswordModal, openRolesModal, t, toggleUserStatus, unlockUser],
  );

  const refetchUsers = usersQuery.refetch;
  const handleRefresh = useCallback(() => {
    void refetchUsers();
  }, [refetchUsers]);

  const handlePageChange = useCallback(
    (p: number, ps: number) => {
      setSelectedRowKeys([]);
      updateUrl({
        page: p,
        pageSize: ps,
        keyword,
        departmentId,
        positionId,
        isActive: isActiveParam ?? undefined,
        isLockedOut: isLockedOutParam ?? undefined,
      });
    },
    [departmentId, isActiveParam, isLockedOutParam, keyword, positionId, setSelectedRowKeys, updateUrl],
  );

  const tableSelection = useMemo(
    () => ({
      selectedRowKeys,
      onChange: setSelectedRowKeys,
    }),
    [selectedRowKeys, setSelectedRowKeys],
  );

  const handleCloseDetail = useCallback(() => setDetailUserId(null), []);
  const handleCloseRoles = useCallback(() => setRolesModalUser(null), []);
  const handleCloseResetPassword = useCallback(() => setResetPasswordUser(null), []);

  return (
    <PageContainer
      title={<h1>{t('organization.usersTitle')}</h1>}
      extra={<Space wrap>
        {(canEdit || canToggle) && <UserBatchModal ids={selectedRowKeys.map(String)} edit={canEdit} toggle={canToggle}
          refresh={() => {
            setSelectedRowKeys([]);
            void qc.invalidateQueries({ queryKey: usersKeys.all });
            void qc.invalidateQueries({ queryKey: positionsKeys.all });
            void refreshUser();
          }} />}
        {canCreate && (
          <Button type="primary" icon={<PlusOutlined />} onClick={openCreate}>
            {t('organization.userCreate')}
          </Button>
        )}
      </Space>}
    >
      <div className="page-stack">
        <SearchForm<UserSearchValues>
          form={searchForm}
          loading={usersQuery.isFetching}
          defaultExpanded={Boolean(positionId || isActiveParam || isLockedOutParam)}
          onSearch={(values) => {
            setSelectedRowKeys([]);
            updateUrl({
              page: 1,
              pageSize,
              keyword: values.keyword,
              departmentId: values.departmentId,
              positionId: values.positionId,
              isActive: values.isActive,
              isLockedOut: values.isLockedOut,
            });
          }}
          onReset={() => {
            setSelectedRowKeys([]);
            updateUrl({ page: 1, pageSize });
          }}
          primaryFields={
            <>
              <Form.Item name="keyword" label={t('organization.positionKeyword')} style={{ marginBottom: 12 }}>
                <Input allowClear placeholder={t('organization.userKeywordPlaceholder')} style={{ width: 200 }} />
              </Form.Item>
              <Form.Item name="departmentId" label={t('organization.userDepartment')} style={{ marginBottom: 12 }}>
                <DepartmentTreeSelect placeholder={t('organization.positionDepartmentFilter')} style={{ width: 220 }} />
              </Form.Item>
            </>
          }
          advancedFields={
            <>
              <Form.Item name="positionId" label={t('organization.userPrimaryPosition')} style={{ marginBottom: 12 }}>
                <PositionSelect activeOnly={false} placeholder={t('organization.userPositionFilter')} style={{ width: 220 }} />
              </Form.Item>
              <Form.Item name="isActive" label={t('common.status')} style={{ marginBottom: 12 }}>
                <Select
                  allowClear
                  placeholder={t('organization.positionStatusAll')}
                  style={{ width: 140 }}
                  options={[
                    { value: 'true', label: t('common.enabled') },
                    { value: 'false', label: t('common.accountDisabled') },
                  ]}
                />
              </Form.Item>
              <Form.Item name="isLockedOut" label={t('organization.userLockStatusFilter')} style={{ marginBottom: 12 }}>
                <Select
                  allowClear
                  placeholder={t('organization.userLockStatusAll')}
                  style={{ width: 150 }}
                  options={[
                    { value: 'true', label: t('organization.userLockStatusLocked') },
                    { value: 'false', label: t('organization.userLockStatusUnlocked') },
                  ]}
                />
              </Form.Item>
            </>
          }
        />

        <AdminTable<UserSummaryDto>
          tableKey="organization.users"
          rowKey="id"
          title={t('organization.usersListTitle')}
          columns={columns}
          dataSource={usersQuery.data?.items ?? EMPTY_USERS}
          loading={usersQuery.isLoading || usersQuery.isFetching}
          error={usersQuery.isError ? usersQuery.error : undefined}
          onRetry={handleRefresh}
          onRefresh={handleRefresh}
          total={usersQuery.data?.total ?? 0}
          page={page}
          pageSize={pageSize}
          onPageChange={handlePageChange}
          selection={tableSelection}
          emptyDescription={t('organization.usersEmpty')}
        />

        <UserEditDrawer
          open={userDrawerOpen}
          editingUserId={editingUserId}
          editingFallback={editingFallback}
          currentUserId={currentUser?.id}
          onClose={closeUserDrawer}
          onRefreshCurrentUser={refreshUser}
        />

        <UserDetailDrawer
          userId={detailUserId}
          onClose={handleCloseDetail}
        />

        <UserRolesModal
          user={rolesModalUser}
          canManage={canManage}
          canAssignRoles={canAssignRoles}
          canReadRoles={canReadRoles}
          onClose={handleCloseRoles}
        />

        <ResetPasswordModal
          user={resetPasswordUser}
          onClose={handleCloseResetPassword}
        />
      </div>
    </PageContainer>
  );
};
