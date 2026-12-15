import React from 'react';
import { Alert, Button, Col, Row, Skeleton, Space, Statistic, Tag, Typography } from 'antd';
import { PageContainer } from '@ant-design/pro-components/layout';
import { ProCard } from '@ant-design/pro-components/card';
import {
  ArrowRightOutlined,
  AuditOutlined,
  BellOutlined,
  CheckCircleOutlined,
  ClockCircleOutlined,
  EditOutlined,
  FileTextOutlined,
  ReloadOutlined,
  ScheduleOutlined,
} from '@ant-design/icons';
import { useQuery } from '@tanstack/react-query';
import { Link } from 'react-router-dom';
import { dashboardKeys } from './queryKeys';
import { dashboardApi } from './api';
import { useAuth } from '@/app/AuthContext';
import { formatCurrency } from '@/shared/format';
import { formatApiErrorDescription } from '@/shared/formErrors';
import { isSafeInternalPath } from '@/shared/navigation';
import { renderMenuIcon } from '@/shared/iconRegistry';

export const DashboardPage: React.FC = () => {
  const { user, hasPermission, accessibleRoutes, hasMenuPath, menus } = useAuth();
  const canRead = hasPermission('expenses.read');
  const canApprove = hasPermission('expenses.approve');
  const showSummary = canRead || canApprove;
  const canOpenPendingQueue =
    canApprove && (!accessibleRoutes.length || hasMenuPath('/expenses/pending'));

  const { data, isLoading, isFetching, isError, error, refetch } = useQuery({
    queryKey: dashboardKeys.summary,
    queryFn: ({ signal }) => dashboardApi.getSummary(signal),
    enabled: showSummary,
  });

  const shortcuts = [
    { path: '/expenses/pending', name: '待我审批', icon: <AuditOutlined />, enabled: canApprove },
    { path: '/expenses', name: '费用申请', icon: <FileTextOutlined />, enabled: canRead },
    { path: '/jobs', name: '任务中心', icon: <ScheduleOutlined />, enabled: true },
    { path: '/notifications', name: '站内通知', icon: <BellOutlined />, enabled: true },
  ].filter(({ path, enabled }) => enabled && (!accessibleRoutes.length || hasMenuPath(path)));

  const progress = [
    { status: 'Draft', name: '我的草稿', count: data?.myDraftCount, icon: <EditOutlined /> },
    { status: 'PendingApproval', name: '我的待审批', count: data?.myPendingCount, icon: <ClockCircleOutlined /> },
    { status: 'Approved', name: '我的已通过', count: data?.myApprovedCount, icon: <CheckCircleOutlined /> },
  ];

  const authorizedGroups = menus.filter((group) => group.children.length > 0);

  return (
    <PageContainer
      title={<h1>欢迎回来，{user?.displayName || user?.userName}</h1>}
      content={
        <Space size={8} wrap>
          <span>{user?.departmentName || '未分配部门'}</span>
          {(user?.roles ?? []).map((role) => (
            <Tag key={role} color="blue">
              {role}
            </Tag>
          ))}
        </Space>
      }
      extra={
        <Space wrap>
          {canOpenPendingQueue && (
            <Link to="/expenses/pending">
              <Button type="primary" icon={<AuditOutlined />}>
                进入待审队列{data ? ` (${data.pendingApprovalCount})` : ''}
              </Button>
            </Link>
          )}
          {showSummary && (
            <Button icon={<ReloadOutlined />} onClick={() => void refetch()} loading={isFetching}>
              刷新数据
            </Button>
          )}
        </Space>
      }
    >
      <Row gutter={[24, 16]}>
        <Col xs={24} lg={shortcuts.length ? 16 : 24}>
          <div className="page-stack">
            {!showSummary && (
              <ProCard title="授权管理入口">
                {authorizedGroups.map((group) => (
                  <div key={group.code} className="dashboard-group">
                    <Typography.Text strong>
                      {renderMenuIcon(group.icon)} {group.title}
                    </Typography.Text>
                    {group.children.map(
                      (item) =>
                        isSafeInternalPath(item.path) && (
                          <Link key={item.code} to={item.path}>
                            {item.title}
                          </Link>
                        ),
                    )}
                  </div>
                ))}
                <Alert showIcon type="info" title="当前账号暂无费用业务数据权限，以上仅展示您已获授权的功能模块" />
              </ProCard>
            )}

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
                <ProCard title="授权范围内费用汇总" className="expense-summary">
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
          </div>
        </Col>

        {shortcuts.length > 0 && (
          <Col xs={24} lg={8}>
            <ProCard title="快捷入口">
              {shortcuts.map(({ path, name, icon }) => (
                <Link key={path} className="dashboard-link" to={path}>
                  {icon}
                  <span>{name}</span>
                  <ArrowRightOutlined />
                </Link>
              ))}
            </ProCard>
          </Col>
        )}
      </Row>
    </PageContainer>
  );
};
