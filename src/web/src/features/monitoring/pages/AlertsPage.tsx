import React, { useEffect, useMemo, useState } from 'react';
import { PageContainer } from '@ant-design/pro-components/layout';
import { ProTable, type ProColumns } from '@ant-design/pro-components/table';
import {
  Alert,
  Button,
  Empty,
  Form,
  Input,
  Result,
  Select,
  Space,
  Tabs,
  Tag,
  Typography,
} from 'antd';
import {
  DashboardOutlined,
  EditOutlined,
  EyeOutlined,
  ReloadOutlined,
} from '@ant-design/icons';
import { keepPreviousData, useQuery } from '@tanstack/react-query';
import { useNavigate, useSearchParams } from 'react-router-dom';
import { ApiError } from '@/api/client';
import { useAuthAccess } from '@/app/providers/AuthContext';
import { useDisplayFormat } from '@/app/providers/UserPreferencesContext';
import { SearchForm } from '@/shared/components/SearchForm';
import { PermissionGuard } from '@/shared/guards/PermissionGuard';
import { useI18n } from '@/shared/i18n';
import { monitoringApi } from '../api';
import { monitoringKeys } from '../api/queryKeys';
import { AlertDetailDrawer } from '../components/AlertDetailDrawer';
import { AlertRuleEditModal } from '../components/AlertRuleEditModal';
import { AlertSeverityTag, AlertStatusTag } from '../components/SignalStatusTag';
import { formatOperatorExpr } from '../utils/formatters';
import { ALERT_BUTTONS } from '../constants/buttonCodes';
import type {
  AlertIncidentDto,
  AlertIncidentStatus,
  AlertRuleDto,
  AlertSeverity,
  AlertsListQuery,
} from '../types';

interface AlertSearchValues {
  status?: AlertIncidentStatus | '';
  severity?: AlertSeverity | '';
  keyword?: string;
}

export const AlertsPage: React.FC = () => {
  const { t } = useI18n();
  const navigate = useNavigate();
  const { hasPermission } = useAuthAccess();
  const { formatDateTime } = useDisplayFormat();
  const [searchParams, setSearchParams] = useSearchParams();
  const [searchForm] = Form.useForm<AlertSearchValues>();
  const [activeTab, setActiveTab] = useState<'incidents' | 'rules'>(() =>
    searchParams.get('tab') === 'rules' ? 'rules' : 'incidents',
  );
  const alertIdFromQuery = searchParams.get('alertId')?.trim() || null;
  const [selectedIncidentId, setSelectedIncidentId] = useState<string | null>(() => alertIdFromQuery);
  const [consumedAlertId, setConsumedAlertId] = useState<string | null>(() => alertIdFromQuery);
  const [editingRule, setEditingRule] = useState<AlertRuleDto | null>(null);

  if (alertIdFromQuery && alertIdFromQuery !== consumedAlertId) {
    setConsumedAlertId(alertIdFromQuery);
    setSelectedIncidentId(alertIdFromQuery);
  }

  useEffect(() => {
    if (!alertIdFromQuery) return;
    const next = new URLSearchParams(searchParams);
    next.delete('alertId');
    setSearchParams(next, { replace: true });
  }, [alertIdFromQuery, searchParams, setSearchParams]);

  const canReadOverview = hasPermission('monitoring.read');

  const page = Math.min(100000, Math.max(1, Math.trunc(Number(searchParams.get('page'))) || 1));
  const pageSize = Math.min(100, Math.max(1, Math.trunc(Number(searchParams.get('pageSize'))) || 20));
  const statusParam = (searchParams.get('status') as AlertIncidentStatus | null) ?? undefined;
  const severityParam = (searchParams.get('severity') as AlertSeverity | null) ?? undefined;
  const keywordParam = searchParams.get('keyword') ?? '';

  useEffect(() => {
    searchForm.setFieldsValue({
      status: statusParam ?? '',
      severity: severityParam ?? '',
      keyword: keywordParam,
    });
  }, [keywordParam, searchForm, severityParam, statusParam]);

  const listParams: AlertsListQuery = useMemo(
    () => ({
      page,
      pageSize,
      status: statusParam,
      severity: severityParam,
      keyword: keywordParam || undefined,
    }),
    [keywordParam, page, pageSize, severityParam, statusParam],
  );

  const alertsQuery = useQuery({
    queryKey: monitoringKeys.alertsList(listParams),
    queryFn: ({ signal }) => monitoringApi.listAlerts(listParams, signal),
    placeholderData: keepPreviousData,
  });

  const rulesQuery = useQuery({
    queryKey: monitoringKeys.rules,
    queryFn: ({ signal }) => monitoringApi.listRules(signal),
    enabled: activeTab === 'rules',
  });

  const handleSearch = (values: AlertSearchValues) => {
    const next = new URLSearchParams();
    next.set('page', '1');
    next.set('pageSize', String(pageSize));
    if (values.status) next.set('status', values.status);
    if (values.severity) next.set('severity', values.severity);
    if (values.keyword?.trim()) next.set('keyword', values.keyword.trim());
    setSearchParams(next);
  };

  const handleReset = () => {
    searchForm.resetFields();
    setSearchParams(new URLSearchParams({ page: '1', pageSize: String(pageSize) }));
  };

  const incidentColumns = useMemo<ProColumns<AlertIncidentDto>[]>(
    () => [
      {
        title: t('monitoring.colSeverity'),
        dataIndex: 'severity',
        key: 'severity',
        width: 96,
        render: (_, record) => <AlertSeverityTag severity={record.severity} />,
      },
      {
        title: t('monitoring.colRuleAndScope'),
        dataIndex: 'ruleName',
        key: 'ruleName',
        width: 240,
        render: (_, record) => (
          <Space orientation="vertical" size={2}>
            <Typography.Text strong>{record.ruleName}</Typography.Text>
            <Space size={4} wrap>
              <Typography.Text code style={{ fontSize: 12 }}>
                {record.ruleKey}
              </Typography.Text>
              <Tag>{record.scope}</Tag>
            </Space>
          </Space>
        ),
      },
      {
        title: t('monitoring.colStatus'),
        dataIndex: 'status',
        key: 'status',
        width: 170,
        render: (_, record) => (
          <Space orientation="vertical" size={4}>
            <AlertStatusTag status={record.status} />
            {record.status !== 'Resolved' && !record.ruleCurrentlyEnabled && (
              <Tag color="default">{t('monitoring.ruleDisabledOpenBadge')}</Tag>
            )}
          </Space>
        ),
      },
      {
        title: t('monitoring.colObservedVsThreshold'),
        key: 'observed',
        width: 190,
        render: (_, record) => (
          <Space orientation="vertical" size={2}>
            <Typography.Text>
              {record.lastObservedValue !== null
                ? `${record.lastObservedValue} ${record.unit}`
                : '—'}
            </Typography.Text>
            <Typography.Text type="secondary" style={{ fontSize: 12 }}>
              {formatOperatorExpr(
                record.comparisonOperatorSnapshot,
                record.thresholdSnapshot,
                record.unit,
              )}
            </Typography.Text>
          </Space>
        ),
      },
      {
        title: t('monitoring.colTriggeredAt'),
        dataIndex: 'triggeredAtUtc',
        key: 'triggeredAtUtc',
        width: 170,
        render: (_, record) => formatDateTime(record.triggeredAtUtc),
      },
      {
        title: t('monitoring.colAcknowledged'),
        key: 'acknowledged',
        width: 180,
        render: (_, record) =>
          record.acknowledgedAtUtc ? (
            <Space orientation="vertical" size={2}>
              <span>{record.acknowledgedByName ?? '—'}</span>
              <Typography.Text type="secondary" style={{ fontSize: 12 }}>
                {formatDateTime(record.acknowledgedAtUtc)}
              </Typography.Text>
            </Space>
          ) : (
            '—'
          ),
      },
      {
        title: t('monitoring.colResolvedAt'),
        dataIndex: 'resolvedAtUtc',
        key: 'resolvedAtUtc',
        width: 170,
        render: (_, record) =>
          record.resolvedAtUtc ? formatDateTime(record.resolvedAtUtc) : '—',
      },
      {
        title: t('monitoring.colActions'),
        key: 'actions',
        width: 120,
        fixed: 'right',
        render: (_, record) => (
          <Button
            size="small"
            type="link"
            icon={<EyeOutlined />}
            onClick={() => setSelectedIncidentId(record.id)}
          >
            {t('monitoring.actionDetail')}
          </Button>
        ),
      },
    ],
    [formatDateTime, t],
  );

  const ruleColumns = useMemo<ProColumns<AlertRuleDto>[]>(
    () => [
      {
        title: t('monitoring.colRuleAndScope'),
        dataIndex: 'name',
        key: 'name',
        width: 240,
        render: (_, record) => (
          <Space orientation="vertical" size={2}>
            <Typography.Text strong>{record.name}</Typography.Text>
            <Space size={4} wrap>
              <Typography.Text code style={{ fontSize: 12 }}>
                {record.ruleKey}
              </Typography.Text>
              <Tag>{record.scope}</Tag>
            </Space>
          </Space>
        ),
      },
      {
        title: t('monitoring.colSeverity'),
        dataIndex: 'severity',
        key: 'severity',
        width: 96,
        render: (_, record) => <AlertSeverityTag severity={record.severity} />,
      },
      {
        title: t('monitoring.ruleColCondition'),
        key: 'condition',
        width: 180,
        render: (_, record) => (
          <Space orientation="vertical" size={2}>
            <Typography.Text code style={{ fontSize: 12 }}>
              {record.metricKey}
            </Typography.Text>
            <Typography.Text>
              {formatOperatorExpr(record.comparisonOperator, record.threshold, record.unit)}
            </Typography.Text>
          </Space>
        ),
      },
      {
        title: t('monitoring.ruleColSustained'),
        dataIndex: 'consecutiveBreachesRequired',
        key: 'consecutiveBreachesRequired',
        width: 160,
        render: (_, record) =>
          t('monitoring.ruleSustainedText', { count: record.consecutiveBreachesRequired }),
      },
      {
        title: t('monitoring.ruleColWindow'),
        key: 'window',
        width: 150,
        render: (_, record) =>
          `${record.observationWindowSeconds}s / >= ${record.minSampleCount}`,
      },
      {
        title: t('monitoring.ruleColState'),
        key: 'state',
        width: 210,
        render: (_, record) => (
          <Space orientation="vertical" size={4}>
            <Tag color={record.isEnabled ? 'success' : 'default'}>
              {record.isEnabled ? t('jobs.recurringEnabled') : t('jobs.recurringDisabled')}
            </Tag>
            <Tag color={record.isThresholdConfirmed ? 'blue' : 'gold'}>
              {record.isThresholdConfirmed
                ? t('monitoring.thresholdConfirmed')
                : t('monitoring.thresholdUnconfirmed')}
            </Tag>
          </Space>
        ),
      },
      {
        title: t('monitoring.ruleColLastEval'),
        dataIndex: 'lastEvaluatedAtUtc',
        key: 'lastEvaluatedAtUtc',
        width: 170,
        render: (_, record) =>
          record.lastEvaluatedAtUtc ? formatDateTime(record.lastEvaluatedAtUtc) : '—',
      },
      {
        title: t('monitoring.colActions'),
        key: 'actions',
        width: 120,
        fixed: 'right',
        render: (_, record) => (
          <PermissionGuard permission="alerts.manage" button={ALERT_BUTTONS.manage} mode="any">
            <Button
              size="small"
              type="link"
              icon={<EditOutlined />}
              onClick={() => setEditingRule(record)}
            >
              {t('monitoring.actionEditRule')}
            </Button>
          </PermissionGuard>
        ),
      },
    ],
    [formatDateTime, t],
  );

  const listError = alertsQuery.error;
  if (listError instanceof ApiError && listError.category === 'forbidden') {
    return (
      <PageContainer title={t('monitoring.alertsTitle')}>
        <Result
          status="403"
          title={t('monitoring.forbiddenTitle')}
          subTitle={listError.localizedMessage}
        />
      </PageContainer>
    );
  }

  return (
    <PageContainer
      title={t('monitoring.alertsTitle')}
      subTitle={t('monitoring.alertsSubtitle')}
      extra={[
        canReadOverview ? (
          <Button
            key="overview"
            icon={<DashboardOutlined />}
            onClick={() => navigate('/operations/monitoring')}
          >
            {t('monitoring.overviewTitle')}
          </Button>
        ) : null,
        <Button
          key="refresh"
          icon={<ReloadOutlined />}
          loading={activeTab === 'incidents' ? alertsQuery.isFetching : rulesQuery.isFetching}
          onClick={() => {
            if (activeTab === 'incidents') {
              void alertsQuery.refetch();
            } else {
              void rulesQuery.refetch();
            }
          }}
        >
          {t('monitoring.actionRefreshView')}
        </Button>,
      ]}
    >
      <Tabs
        activeKey={activeTab}
        onChange={(key) => setActiveTab(key as 'incidents' | 'rules')}
        items={[
          {
            key: 'incidents',
            label: t('monitoring.tabIncidents'),
            children: (
              <Space orientation="vertical" size="middle" style={{ width: '100%' }}>
                <SearchForm<AlertSearchValues>
                  form={searchForm}
                  onSearch={handleSearch}
                  onReset={handleReset}
                  primaryFields={
                    <>
                      <Form.Item name="status" label={t('monitoring.filterStatus')}>
                        <Select
                          allowClear
                          style={{ width: 140 }}
                          options={[
                            { value: 'Active', label: t('monitoring.alertStatus.Active') },
                            { value: 'Acknowledged', label: t('monitoring.alertStatus.Acknowledged') },
                            { value: 'Resolved', label: t('monitoring.alertStatus.Resolved') },
                          ]}
                        />
                      </Form.Item>
                      <Form.Item name="severity" label={t('monitoring.filterSeverity')}>
                        <Select
                          allowClear
                          style={{ width: 130 }}
                          options={[
                            { value: 'Critical', label: t('monitoring.severity.Critical') },
                            { value: 'Warning', label: t('monitoring.severity.Warning') },
                            { value: 'Info', label: t('monitoring.severity.Info') },
                          ]}
                        />
                      </Form.Item>
                      <Form.Item name="keyword" label={t('monitoring.filterKeyword')}>
                        <Input
                          allowClear
                          style={{ width: 240 }}
                          placeholder={t('monitoring.filterKeywordPlaceholder')}
                        />
                      </Form.Item>
                    </>
                  }
                />

                {alertsQuery.isError ? (
                  <Alert
                    type="error"
                    showIcon
                    title={t('monitoring.alertsLoadError')}
                    description={listError instanceof ApiError ? listError.localizedMessage : undefined}
                    action={
                      <Button size="small" onClick={() => void alertsQuery.refetch()}>
                        {t('monitoring.actionRetry')}
                      </Button>
                    }
                  />
                ) : (
                  <ProTable<AlertIncidentDto>
                    rowKey="id"
                    search={false}
                    options={false}
                    loading={alertsQuery.isPending || alertsQuery.isFetching}
                    columns={incidentColumns}
                    dataSource={alertsQuery.data?.items ?? []}
                    scroll={{ x: 1180 }}
                    locale={{
                      emptyText: (
                        <Empty
                          image={Empty.PRESENTED_IMAGE_SIMPLE}
                          description={t('monitoring.alertsEmpty')}
                        />
                      ),
                    }}
                    pagination={{
                      current: page,
                      pageSize,
                      total: alertsQuery.data?.total ?? 0,
                      showSizeChanger: true,
                      showTotal: (total) => t('monitoring.alertsTotal', { total }),
                      onChange: (nextPage, nextPageSize) => {
                        const next = new URLSearchParams(searchParams);
                        next.set('page', String(nextPage));
                        next.set('pageSize', String(nextPageSize));
                        setSearchParams(next);
                      },
                    }}
                  />
                )}
              </Space>
            ),
          },
          {
            key: 'rules',
            label: t('monitoring.tabRules'),
            children: rulesQuery.isError ? (
              <Alert
                type="error"
                showIcon
                title={t('monitoring.rulesLoadError')}
                description={
                  rulesQuery.error instanceof ApiError
                    ? rulesQuery.error.localizedMessage
                    : undefined
                }
                action={
                  <Button size="small" onClick={() => void rulesQuery.refetch()}>
                    {t('monitoring.actionRetry')}
                  </Button>
                }
              />
            ) : (
              <ProTable<AlertRuleDto>
                rowKey="id"
                search={false}
                options={false}
                pagination={false}
                loading={rulesQuery.isPending || rulesQuery.isFetching}
                columns={ruleColumns}
                dataSource={rulesQuery.data ?? []}
                scroll={{ x: 1200 }}
                expandable={{
                  expandedRowRender: (record) => (
                    <Space orientation="vertical" size={4}>
                      {record.description && <Typography.Text>{record.description}</Typography.Text>}
                      {record.statusRangeNote && (
                        <Typography.Text type="secondary">{record.statusRangeNote}</Typography.Text>
                      )}
                    </Space>
                  ),
                }}
              />
            ),
          },
        ]}
      />

      <AlertDetailDrawer
        incidentId={selectedIncidentId}
        open={Boolean(selectedIncidentId)}
        onClose={() => setSelectedIncidentId(null)}
      />

      <AlertRuleEditModal
        rule={editingRule}
        open={Boolean(editingRule)}
        onClose={() => setEditingRule(null)}
      />
    </PageContainer>
  );
};
