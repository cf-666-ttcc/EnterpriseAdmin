import React from 'react';
import { Alert, Button, Card, Col, Row, Skeleton, Space, Statistic, Typography } from 'antd';
import {
  AuditOutlined,
  CheckCircleOutlined,
  ClockCircleOutlined,
  EditOutlined,
  FileTextOutlined,
  ReloadOutlined,
} from '@ant-design/icons';
import { useQuery } from '@tanstack/react-query';
import { useNavigate } from 'react-router-dom';
import { dashboardKeys } from './queryKeys';
import { dashboardApi } from './api';
import { useAuth } from '@/app/AuthContext';
import { formatCurrency } from '@/shared/format';
import { PermissionGuard } from '@/shared/PermissionGuard';

export const DashboardPage: React.FC = () => {
  const { user, hasPermission } = useAuth();
  const navigate = useNavigate();

  const canReadExpenses = hasPermission('expenses.read');
  const canApproveExpenses = hasPermission('expenses.approve');

  const { data, isLoading, isError, error, refetch } = useQuery({
    queryKey: dashboardKeys.summary,
    queryFn: ({ signal }) => dashboardApi.getSummary(signal),
    enabled: canReadExpenses || canApproveExpenses,
  });

  return (
    <Space direction="vertical" size="large" style={{ width: '100%' }}>
      <div
        style={{
          display: 'flex',
          justifyContent: 'space-between',
          alignItems: 'center',
          flexWrap: 'wrap',
          gap: 12,
        }}
      >
        <div>
          <Typography.Title level={4} style={{ margin: 0 }}>
            欢迎回来，{user?.displayName || user?.userName}
          </Typography.Title>
          <Typography.Text type="secondary">
            {user?.departmentName ? `所属部门：${user.departmentName}` : '未分配部门'}
            {user?.roles.length ? ` · 角色：${user.roles.join('、')}` : ''}
          </Typography.Text>
        </div>
        {(canReadExpenses || canApproveExpenses) && (
          <Button icon={<ReloadOutlined />} onClick={() => void refetch()}>
            刷新数据
          </Button>
        )}
      </div>

      {!canReadExpenses && !canApproveExpenses ? (
        <Alert
          type="info"
          showIcon
          message="当前账号暂无费用业务数据权限"
          description="系统管理员默认不拥有费用申请查看或审批权限。如需处理费用业务，请联系权限管理员分配对应业务角色。"
        />
      ) : isLoading ? (
        <Card>
          <Skeleton active paragraph={{ rows: 3 }} />
        </Card>
      ) : isError ? (
        <Alert
          type="error"
          showIcon
          message="工作台统计加载失败"
          description={error instanceof Error ? error.message : '请稍后重试'}
          action={
            <Button size="small" onClick={() => void refetch()}>
              重试
            </Button>
          }
        />
      ) : (
        <>
          <Row gutter={[16, 16]}>
            <PermissionGuard permission="expenses.approve">
              <Col xs={24} sm={12} lg={6}>
                <Card
                  hoverable
                  onClick={() => navigate('/expenses/pending')}
                  styles={{ body: { padding: 20 } }}
                >
                  <Statistic
                    title="待我审批"
                    value={data?.pendingApprovalCount ?? 0}
                    prefix={<AuditOutlined style={{ color: '#fa8c16' }} />}
                    suffix="条"
                  />
                </Card>
              </Col>
            </PermissionGuard>

            <PermissionGuard permission="expenses.read">
              <Col xs={24} sm={12} lg={6}>
                <Card
                  hoverable
                  onClick={() => navigate('/expenses?mineOnly=true&status=Draft')}
                  styles={{ body: { padding: 20 } }}
                >
                  <Statistic
                    title="我的草稿"
                    value={data?.myDraftCount ?? 0}
                    prefix={<EditOutlined style={{ color: '#8c8c8c' }} />}
                    suffix="条"
                  />
                </Card>
              </Col>

              <Col xs={24} sm={12} lg={6}>
                <Card
                  hoverable
                  onClick={() => navigate('/expenses?mineOnly=true&status=PendingApproval')}
                  styles={{ body: { padding: 20 } }}
                >
                  <Statistic
                    title="我的待审批"
                    value={data?.myPendingCount ?? 0}
                    prefix={<ClockCircleOutlined style={{ color: '#1677ff' }} />}
                    suffix="条"
                  />
                </Card>
              </Col>

              <Col xs={24} sm={12} lg={6}>
                <Card
                  hoverable
                  onClick={() => navigate('/expenses?mineOnly=true&status=Approved')}
                  styles={{ body: { padding: 20 } }}
                >
                  <Statistic
                    title="我的已通过"
                    value={data?.myApprovedCount ?? 0}
                    prefix={<CheckCircleOutlined style={{ color: '#52c41a' }} />}
                    suffix="条"
                  />
                </Card>
              </Col>
            </PermissionGuard>
          </Row>

          <PermissionGuard permission="expenses.read">
            <Card title="授权范围内费用汇总">
              <Row gutter={[16, 16]}>
                <Col xs={24} sm={12}>
                  <Statistic
                    title="可见费用申请总数"
                    value={data?.visibleTotalCount ?? 0}
                    prefix={<FileTextOutlined />}
                    suffix="条"
                  />
                </Col>
                <Col xs={24} sm={12}>
                  <Statistic
                    title="可见人民币费用总额"
                    value={formatCurrency(data?.visibleTotalAmountCny ?? '0.00', 'CNY')}
                  />
                </Col>
              </Row>
            </Card>
          </PermissionGuard>
        </>
      )}
    </Space>
  );
};
