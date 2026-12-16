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
import { formatApiErrorDescription } from '@/shared/formErrors';
import { dashboardKeys, expenseDashboardApi } from './dashboardApi';

export const ExpenseDashboardWidget: React.FC = () => {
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
    { status: 'Draft', name: '我的草稿', count: data?.myDraftCount, icon: <EditOutlined /> },
    { status: 'PendingApproval', name: '我的待审批', count: data?.myPendingCount, icon: <ClockCircleOutlined /> },
    { status: 'Approved', name: '我的已通过', count: data?.myApprovedCount, icon: <CheckCircleOutlined /> },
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
          title="工作台统计加载失败"
          description={formatApiErrorDescription(error)}
          action={<Button onClick={() => void refetch()}>重试</Button>}
        />
      )}

      {data && (
        <>
          <ProCard
            title="授权范围内费用汇总"
            className="dashboard-highlight-card"
            extra={
              <Space wrap>
                {canOpenPendingQueue && (
                  <Link to="/expenses/pending">
                    <Button type="primary" size="small" icon={<AuditOutlined />}>
                      进入待审队列 ({data.pendingApprovalCount})
                    </Button>
                  </Link>
                )}
                <Button size="small" icon={<ReloadOutlined />} onClick={() => void refetch()} loading={isFetching}>
                  刷新数据
                </Button>
              </Space>
            }
          >
            <Row gutter={[16, 20]}>
              {canRead && (
                <>
                  <Col xs={24} sm={12}>
                    <Statistic
                      title="可见人民币费用总额"
                      value={formatCurrency(data.visibleTotalAmountCny, 'CNY')}
                    />
                  </Col>
                  <Col flex="auto">
                    <Statistic title="可见费用申请总数" value={data.visibleTotalCount} />
                  </Col>
                </>
              )}
              {canApprove && (
                <Col flex="auto">
                  <Statistic title="待我审批" value={data.pendingApprovalCount} />
                  {canOpenPendingQueue && (
                    <Link className="dashboard-pending-link" to="/expenses/pending">
                      直达待审批队列 <ArrowRightOutlined />
                    </Link>
                  )}
                </Col>
              )}
            </Row>
          </ProCard>

          {canRead && (
            <ProCard title="我的申请">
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
