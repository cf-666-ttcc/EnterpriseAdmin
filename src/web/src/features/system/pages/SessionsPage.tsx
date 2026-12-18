import { PageContainer } from '@ant-design/pro-components/layout';
import React, { useCallback, useEffect, useMemo } from 'react';
import {
  App as AntdApp,
  Button,
  Card,
  Col,
  Form,
  Input,
  Popconfirm,
  Row,
  Select,
  Space,
  Statistic,
  Tag,
  Typography,
  type TableColumnsType,
} from 'antd';
import { DisconnectOutlined, LaptopOutlined, TeamOutlined, UserDeleteOutlined } from '@ant-design/icons';
import { keepPreviousData, useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useSearchParams } from 'react-router-dom';
import { systemApi } from '../api';
import { sessionsKeys } from '../api/queryKeys';
import { BUTTON_CODES } from '../constants/buttonCodes';
import type { UserSessionDto } from '../types';
import { useAuth } from '@/app/providers/AuthContext';
import { useDisplayFormat } from '@/app/providers/UserPreferencesContext';
import { AdminTable } from '@/shared/components/AdminTable';
import { DepartmentTreeSelect } from '@/shared/components/OrgSelectors';
import { SearchForm } from '@/shared/components/SearchForm';
import { useI18n } from '@/shared/i18n';

interface SessionSearchValues {
  keyword?: string;
  departmentId?: string;
  clientIp?: string;
  includeRevoked?: 'true' | 'false';
}

const EMPTY_SESSIONS: UserSessionDto[] = [];

export const SessionsPage: React.FC = () => {
  const { message } = AntdApp.useApp();
  const { t } = useI18n();
  const { hasPermission, hasButton } = useAuth();
  const { formatDateTime } = useDisplayFormat();
  const canRevoke = hasPermission('sessions.manage') && hasButton(BUTTON_CODES.SESSIONS_REVOKE);
  const qc = useQueryClient();
  const [searchParams, setSearchParams] = useSearchParams();
  const [searchForm] = Form.useForm<SessionSearchValues>();

  const rawPage = Number(searchParams.get('page') ?? '1');
  const rawPageSize = Number(searchParams.get('pageSize') ?? '20');
  const page = Number.isFinite(rawPage) ? Math.max(1, Math.trunc(rawPage)) : 1;
  const pageSize = Number.isFinite(rawPageSize) ? Math.min(100, Math.max(10, Math.trunc(rawPageSize))) : 20;
  const keyword = searchParams.get('keyword') ?? '';
  const departmentId = searchParams.get('departmentId') ?? undefined;
  const clientIp = searchParams.get('clientIp') ?? '';
  const includeRevokedParam = searchParams.get('includeRevoked');
  const includeRevoked = includeRevokedParam === 'true';

  useEffect(() => {
    searchForm.setFieldsValue({
      keyword: keyword || undefined,
      departmentId,
      clientIp: clientIp || undefined,
      includeRevoked: includeRevoked ? 'true' : 'false',
    });
  }, [clientIp, departmentId, includeRevoked, keyword, searchForm]);

  const listParams = useMemo(
    () => ({
      page,
      pageSize,
      keyword: keyword || undefined,
      departmentId,
      clientIp: clientIp || undefined,
      includeRevoked,
    }),
    [clientIp, departmentId, includeRevoked, keyword, page, pageSize],
  );

  const summaryQuery = useQuery({
    queryKey: sessionsKeys.summary,
    queryFn: ({ signal }) => systemApi.getSessionsSummary(signal),
  });

  const sessionsQuery = useQuery({
    queryKey: sessionsKeys.list(listParams),
    queryFn: ({ signal }) => systemApi.listSessions(listParams, signal),
    placeholderData: keepPreviousData,
  });

  const updateUrl = useCallback(
    (next: {
      page?: number;
      pageSize?: number;
      keyword?: string;
      departmentId?: string;
      clientIp?: string;
      includeRevoked?: string;
    }) => {
      const params = new URLSearchParams();
      if (next.page && next.page > 1) params.set('page', String(next.page));
      if (next.pageSize && next.pageSize !== 20) params.set('pageSize', String(next.pageSize));
      if (next.keyword?.trim()) params.set('keyword', next.keyword.trim());
      if (next.departmentId) params.set('departmentId', next.departmentId);
      if (next.clientIp?.trim()) params.set('clientIp', next.clientIp.trim());
      if (next.includeRevoked === 'true') params.set('includeRevoked', 'true');
      setSearchParams(params);
    },
    [setSearchParams],
  );

  const revokeOneMutation = useMutation({
    mutationFn: (session: UserSessionDto) => systemApi.revokeSession(session.id),
    onSuccess: async () => {
      message.success(t('system.sessionsRevokeOneSuccess'));
      await qc.invalidateQueries({ queryKey: sessionsKeys.all });
    },
  });

  const revokeAllMutation = useMutation({
    mutationFn: (session: UserSessionDto) => systemApi.revokeUserSessions(session.userId),
    onSuccess: async (res) => {
      message.success(t('system.sessionsRevokeUserAllSuccess', { count: res.revokedCount }));
      await qc.invalidateQueries({ queryKey: sessionsKeys.all });
    },
  });

  const handleRevokeOne = revokeOneMutation.mutate;
  const handleRevokeAll = revokeAllMutation.mutate;

  const columns = useMemo<TableColumnsType<UserSessionDto>>(
    () => [
      {
        title: t('system.sessionsUser'),
        key: 'user',
        width: 190,
        render: (_, record) => (
          <Space orientation="vertical" size={0}>
            <Space size={4}>
              <Typography.Text strong>{record.displayName}</Typography.Text>
              {record.isCurrent && <Tag color="blue">{t('system.sessionsCurrentTag')}</Tag>}
            </Space>
            <Typography.Text type="secondary" style={{ fontSize: 12 }}>
              {record.userName}
            </Typography.Text>
          </Space>
        ),
      },
      {
        title: t('system.sessionsDepartment'),
        dataIndex: 'departmentName',
        key: 'departmentName',
        width: 140,
        render: (v?: string | null) => v || '-',
      },
      {
        title: t('system.sessionsDevice'),
        dataIndex: 'deviceSummary',
        key: 'deviceSummary',
        width: 180,
      },
      {
        title: t('system.sessionsLoginIp'),
        dataIndex: 'clientIp',
        key: 'clientIp',
        width: 130,
        render: (v?: string | null) => v || '-',
      },
      {
        title: t('system.sessionsLastSeenIp'),
        dataIndex: 'lastSeenIp',
        key: 'lastSeenIp',
        width: 130,
        render: (v?: string | null) => v || '-',
      },
      {
        title: t('system.sessionsCreatedAt'),
        dataIndex: 'createdAtUtc',
        key: 'createdAtUtc',
        width: 165,
        render: (v: string) => formatDateTime(v),
      },
      {
        title: t('system.sessionsLastSeenAt'),
        dataIndex: 'lastSeenAtUtc',
        key: 'lastSeenAtUtc',
        width: 165,
        render: (v: string) => formatDateTime(v),
      },
      {
        title: t('system.sessionsExpiresAt'),
        dataIndex: 'expiresAtUtc',
        key: 'expiresAtUtc',
        width: 165,
        render: (v: string) => formatDateTime(v),
      },
      {
        title: t('common.status'),
        key: 'status',
        width: 110,
        render: (_, record) =>
          record.revokedAtUtc ? (
            <Tag color="default">{record.revokeReason || t('system.sessionsStatusRevoked')}</Tag>
          ) : (
            <Tag color="success">{t('system.sessionsStatusActive')}</Tag>
          ),
      },
      ...(canRevoke
        ? [
            {
              title: t('common.actions'),
              key: 'actions',
              fixed: 'right' as const,
              render: (_: unknown, record: UserSessionDto) =>
                record.revokedAtUtc ? (
                  '-'
                ) : (
                  <Space className="table-row-actions" size={2}>
                    <Popconfirm
                      title={t('system.sessionsRevokeOneConfirm', { name: record.userName })}
                      description={t('system.sessionsRevokeOneDesc')}
                      onConfirm={() => handleRevokeOne(record)}
                      okText={t('common.confirm')}
                      cancelText={t('common.cancel')}
                      disabled={record.isCurrent}
                    >
                      <Button
                        type="link"
                        size="small"
                        danger
                        icon={<DisconnectOutlined />}
                        disabled={record.isCurrent}
                      >
                        {t('system.sessionsRevokeOne')}
                      </Button>
                    </Popconfirm>
                    <Popconfirm
                      title={t('system.sessionsRevokeUserAllConfirm', { name: record.userName })}
                      description={t('system.sessionsRevokeUserAllDesc')}
                      onConfirm={() => handleRevokeAll(record)}
                      okText={t('common.confirm')}
                      cancelText={t('common.cancel')}
                    >
                      <Button type="link" size="small" danger icon={<UserDeleteOutlined />}>
                        {t('system.sessionsRevokeUserAll')}
                      </Button>
                    </Popconfirm>
                  </Space>
                ),
            },
          ]
        : []),
    ],
    [canRevoke, formatDateTime, handleRevokeAll, handleRevokeOne, t],
  );

  const handleRefresh = useCallback(() => {
    void sessionsQuery.refetch();
    void summaryQuery.refetch();
  }, [sessionsQuery, summaryQuery]);

  const handlePageChange = useCallback(
    (p: number, ps: number) => {
      updateUrl({
        page: p,
        pageSize: ps,
        keyword,
        departmentId,
        clientIp,
        includeRevoked: includeRevoked ? 'true' : 'false',
      });
    },
    [clientIp, departmentId, includeRevoked, keyword, updateUrl],
  );

  return (
    <PageContainer title={<h1>{t('system.sessionsTitle')}</h1>} content={t('system.sessionsSubtitle')}>
      <div className="page-stack">
        <Row gutter={[16, 16]}>
          <Col xs={24} sm={12} md={8}>
            <Card>
              <Statistic
                title={t('system.sessionsActiveCount')}
                value={summaryQuery.data?.activeSessionCount ?? 0}
                prefix={<LaptopOutlined />}
                loading={summaryQuery.isLoading}
              />
            </Card>
          </Col>
          <Col xs={24} sm={12} md={8}>
            <Card>
              <Statistic
                title={t('system.sessionsActiveUsers')}
                value={summaryQuery.data?.activeUserCount ?? 0}
                prefix={<TeamOutlined />}
                loading={summaryQuery.isLoading}
              />
            </Card>
          </Col>
        </Row>

        <SearchForm<SessionSearchValues>
          form={searchForm}
          loading={sessionsQuery.isFetching}
          defaultExpanded={Boolean(clientIp || includeRevoked)}
          onSearch={(values) => {
            updateUrl({
              page: 1,
              pageSize,
              keyword: values.keyword,
              departmentId: values.departmentId,
              clientIp: values.clientIp,
              includeRevoked: values.includeRevoked,
            });
          }}
          onReset={() => {
            updateUrl({ page: 1, pageSize });
          }}
          primaryFields={
            <>
              <Form.Item name="keyword" label={t('system.sessionsKeyword')} style={{ marginBottom: 12 }}>
                <Input allowClear placeholder={t('system.sessionsKeywordPlaceholder')} style={{ width: 220 }} />
              </Form.Item>
              <Form.Item name="departmentId" label={t('system.sessionsDepartment')} style={{ marginBottom: 12 }}>
                <DepartmentTreeSelect placeholder={t('system.sessionsDepartmentFilter')} style={{ width: 220 }} />
              </Form.Item>
            </>
          }
          advancedFields={
            <>
              <Form.Item name="clientIp" label={t('system.sessionsClientIp')} style={{ marginBottom: 12 }}>
                <Input allowClear placeholder={t('system.sessionsClientIpPlaceholder')} style={{ width: 180 }} />
              </Form.Item>
              <Form.Item name="includeRevoked" label={t('system.sessionsIncludeRevoked')} style={{ marginBottom: 12 }}>
                <Select
                  style={{ width: 200 }}
                  options={[
                    { value: 'false', label: t('system.sessionsFilterActiveOnly') },
                    { value: 'true', label: t('system.sessionsFilterIncludeRevoked') },
                  ]}
                />
              </Form.Item>
            </>
          }
        />

        <AdminTable<UserSessionDto>
          tableKey="system.sessions"
          rowKey="id"
          title={t('system.sessionsListTitle')}
          columns={columns}
          dataSource={sessionsQuery.data?.items ?? EMPTY_SESSIONS}
          loading={sessionsQuery.isLoading || sessionsQuery.isFetching}
          error={sessionsQuery.isError ? sessionsQuery.error : undefined}
          onRetry={handleRefresh}
          onRefresh={handleRefresh}
          total={sessionsQuery.data?.total ?? 0}
          page={page}
          pageSize={pageSize}
          onPageChange={handlePageChange}
          emptyDescription={t('system.sessionsEmpty')}
        />
      </div>
    </PageContainer>
  );
};

export default SessionsPage;
