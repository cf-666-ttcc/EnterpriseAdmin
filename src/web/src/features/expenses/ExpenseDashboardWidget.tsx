import React from 'react';
import { Alert, Button, Col, Row, Skeleton, Space, Statistic } from 'antd';
import { ProCard } from '@ant-design/pro-components/card';
import {
  ArrowRightOutlined,
  AuditOutlined,
  CheckCircleOutlined,
  ClockCircleOutlined,
  EditOutlined,
  ReloadOutlined,
} from '@ant-design/icons';
import { useQuery } from '@tanstack/react-query';
import { Link } from 'react-router-dom';
import { useAuth } from '@/app/AuthContext';
import { formatCurrency } from '@/shared/format';
import { useI18n } from '@/shared/i18n';
import { formatApiErrorDescription } from '@/shared/formErrors';
import { dashboardKeys, expenseDashboardApi } from './dashboardApi';

export const ExpenseDashboardWidget: React.FC = () => {
  const { t } = useI18n();
  const { hasPermission, accessibleRoutes, hasMenuPath } = useAuth();
  const canRead = hasPermission('expenses.read');
  const canApprove = hasPermission('expenses.approve');
  const showSummary = canRead || canApprove;
  const canOpenPendingQueue =
    canApprove && (!accessibleRoutes.length || hasMenuPath('/expenses/pending'));

  const { data, isLoading, isFetching, isError, error, refetch } = useQuery({
    queryKey: dashboardKeys.summary,
    queryFn: ({ signal }) => expenseDashboardApi.getSummary(signal),
    enabled: showSummary,
  });

  if (!showSummary) {
    return null;
  }

  const progress = [
    { status: 'Draft', name: t('expenses.dashboard.drafts'), count: data?.myDraftCount, icon: <EditOutlined /> },
    { status: 'PendingApproval', name: t('expenses.dashboard.pending'), count: data?.myPendingCount, icon: <ClockCircleOutlined /> },
    { status: 'Approved', name: t('expenses.dashboard.approved'), count: data?.myApprovedCount, icon: <CheckCircleOutlined /> },
  ];

  return (
    <>
      {isLoading && (
        <ProCard>
          <Skeleton active />
        </ProCard>
      )}

      {isError && (
        <Alert
          type="error"
          showIcon
          title={t('expenses.dashboard.loadError')}
          description={formatApiErrorDescription(error)}
          action={<Button onClick={() => void refetch()}>{t('expenses.action.retry')}</Button>}
        />
      )}

      {data && (
        <>
          <ProCard
            title={t('expenses.dashboard.summary')}
            className="dashboard-highlight-card"
            extra={
              <Space wrap>
                {canOpenPendingQueue && (
                  <Link to="/expenses/pending">
                    <Button type="primary" size="small" icon={<AuditOutlined />}>
                      {t('expenses.dashboard.queue', { count: data.pendingApprovalCount })}
                    </Button>
                  </Link>
                )}
                <Button size="small" icon={<ReloadOutlined />} onClick={() => void refetch()} loading={isFetching}>
                  {t('expenses.dashboard.refresh')}
                </Button>
              </Space>
            }
          >
            <Row gutter={[16, 20]}>
              {canRead && (
                <>
                  <Col xs={24} sm={12}>
                    <Statistic
                      title={t('expenses.dashboard.amount')}
                      value={formatCurrency(data.visibleTotalAmountCny, 'CNY')}
                    />
                  </Col>
                  <Col flex="auto">
                    <Statistic title={t('expenses.dashboard.count')} value={data.visibleTotalCount} />
                  </Col>
                </>
              )}
              {canApprove && (
                <Col flex="auto">
                  <Statistic title={t('expenses.pending.title')} value={data.pendingApprovalCount} />
                  {canOpenPendingQueue && (
                    <Link className="dashboard-pending-link" to="/expenses/pending">
                      {t('expenses.dashboard.link')} <ArrowRightOutlined />
                    </Link>
                  )}
                </Col>
              )}
            </Row>
          </ProCard>

          {canRead && (
            <ProCard title={t('expenses.list.mine')}>
              {progress.map(({ status, name, count, icon }) => (
                <Link
                  key={status}
                  className="dashboard-link"
                  to={`/expenses?mineOnly=true&status=${status}`}
                >
                  {icon}
                  <span>{name}</span>
                  <strong>{count}</strong>
                  <ArrowRightOutlined />
                </Link>
              ))}
            </ProCard>
          )}
        </>
      )}
    </>
  );
};
