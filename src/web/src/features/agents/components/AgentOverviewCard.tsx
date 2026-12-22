import React from 'react';
import { ProCard } from '@ant-design/pro-components/card';
import {
  Alert,
  Button,
  Col,
  Progress,
  Row,
  Skeleton,
  Space,
  Statistic,
  Tag,
  Typography,
} from 'antd';
import {
  ApartmentOutlined,
  FileTextOutlined,
  ReloadOutlined,
  RobotOutlined,
  SafetyCertificateOutlined,
  ThunderboltOutlined,
} from '@ant-design/icons';
import { useQuery } from '@tanstack/react-query';
import { Link, useNavigate } from 'react-router-dom';
import { useAuth } from '@/app/providers/AuthContext';
import { useDisplayFormat } from '@/app/providers/UserPreferencesContext';
import { useAgentCopilot } from '@/shared/agent/context';
import { useI18n } from '@/shared/i18n';
import { agentsApi } from '../api';
import { agentsKeys } from '../api/queryKeys';

function digestStatusColor(status: string): string {
  switch (status) {
    case 'Succeeded':
      return 'success';
    case 'Running':
    case 'Pending':
      return 'processing';
    case 'Failed':
      return 'error';
    default:
      return 'default';
  }
}

export const AgentOverviewCard: React.FC = () => {
  const { t } = useI18n();
  const navigate = useNavigate();
  const copilot = useAgentCopilot();
  const { formatDateTime } = useDisplayFormat();
  const { isModuleEnabled, hasPermission } = useAuth();

  const canChat = isModuleEnabled('agents') && hasPermission('agents.chat');
  const canReadDigests = canChat && hasPermission('monitoring.read');

  const sessionsQuery = useQuery({
    queryKey: agentsKeys.sessions,
    queryFn: ({ signal }) => agentsApi.listSessions(signal),
    enabled: canChat,
    retry: false,
  });

  const usageQuery = useQuery({
    queryKey: agentsKeys.usage(7, 'mine'),
    queryFn: ({ signal }) => agentsApi.getUsage(7, 'mine', signal),
    enabled: canChat,
    retry: false,
  });

  const digestsQuery = useQuery({
    queryKey: agentsKeys.digests,
    queryFn: ({ signal }) => agentsApi.listDigests(5, signal),
    enabled: canReadDigests,
    retry: false,
  });

  if (!canChat) return null;

  const sessions = sessionsQuery.data ?? [];
  const pendingApprovalSessions = sessions.filter((s) => s.hasPendingApproval);
  const usage = usageQuery.data;
  const latestDigest = digestsQuery.data?.[0];

  const handleRefresh = () => {
    void sessionsQuery.refetch();
    void usageQuery.refetch();
    if (canReadDigests) {
      void digestsQuery.refetch();
    }
  };

  return (
    <ProCard
      data-testid="agent-overview-card-inner"
      title={
        <Space size={6}>
          <RobotOutlined />
          <span>{t('agents.dashboardCardTitle')}</span>
        </Space>
      }
      extra={
        <Space size={4}>
          <Button
            type="text"
            size="small"
            aria-label={t('common.refresh')}
            icon={<ReloadOutlined />}
            loading={sessionsQuery.isFetching || usageQuery.isFetching}
            onClick={handleRefresh}
          />
          <Link to="/agents">{t('agents.dashboardOpenWorkbench')}</Link>
        </Space>
      }
    >
      {sessionsQuery.isLoading && usageQuery.isLoading ? (
        <Skeleton active paragraph={{ rows: 3 }} />
      ) : (
        <Space orientation="vertical" size={12} style={{ width: '100%' }}>
          {pendingApprovalSessions.length > 0 && (
            <Alert
              type="warning"
              showIcon
              icon={<SafetyCertificateOutlined />}
              title={t('agents.dashboardPendingApprovalsAlert', {
                count: pendingApprovalSessions.length,
              })}
              action={
                <Button
                  size="small"
                  type="primary"
                  data-testid="agent-overview-open-approval-btn"
                  onClick={() =>
                    navigate(`/agents?sessionId=${encodeURIComponent(pendingApprovalSessions[0]!.id)}`)
                  }
                >
                  {t('agents.actionApprove')}
                </Button>
              }
            />
          )}

          <Row gutter={[12, 12]}>
            <Col xs={12}>
              <Statistic
                title={t('agents.dashboardSessionsCountLabel')}
                value={sessions.length}
              />
            </Col>
            <Col xs={12}>
              <Statistic
                title={t('agents.dashboardTodayTokensLabel')}
                value={usage?.todayUserTokensUsed ?? 0}
              />
            </Col>
          </Row>

          {usage && usage.dailyUserTokenBudget > 0 && (
            <div>
              <Typography.Text type="secondary" style={{ fontSize: 12 }}>
                {t('agents.usageBudgetUserLabel', {
                  used: usage.todayUserTokensUsed.toLocaleString(),
                  budget: usage.dailyUserTokenBudget.toLocaleString(),
                })}
              </Typography.Text>
              <Progress
                size="small"
                percent={Math.min(
                  100,
                  Math.round((usage.todayUserTokensUsed / usage.dailyUserTokenBudget) * 100),
                )}
                status={
                  usage.todayUserTokensUsed >= usage.dailyUserTokenBudget ? 'exception' : 'active'
                }
              />
            </div>
          )}

          {canReadDigests && (
            <div
              style={{
                display: 'flex',
                alignItems: 'center',
                justifyContent: 'space-between',
                gap: 8,
                flexWrap: 'wrap',
              }}
            >
              <Space size={6} style={{ minWidth: 0 }}>
                <FileTextOutlined />
                <Typography.Text strong style={{ fontSize: 12.5 }}>
                  {t('agents.dashboardLatestDigestLabel')}:
                </Typography.Text>
                {latestDigest ? (
                  <>
                    <Tag color={digestStatusColor(latestDigest.status)}>
                      {t(`monitoring.aiDiagnosisStatus.${latestDigest.status}`)}
                    </Tag>
                    <Link
                      to={`/agents/digests?digestId=${encodeURIComponent(latestDigest.id)}`}
                      style={{ overflow: 'hidden', textOverflow: 'ellipsis', whiteSpace: 'nowrap' }}
                    >
                      {latestDigest.title}
                    </Link>
                  </>
                ) : (
                  <Typography.Text type="secondary" style={{ fontSize: 12 }}>
                    {t('agents.dashboardNoDigestYet')}
                  </Typography.Text>
                )}
              </Space>
              {latestDigest && (
                <Typography.Text type="secondary" style={{ fontSize: 11.5 }}>
                  {formatDateTime(latestDigest.createdAtUtc)}
                </Typography.Text>
              )}
            </div>
          )}

          <Space wrap size={8}>
            {copilot && (
              <Button
                size="small"
                type="primary"
                ghost
                icon={<ThunderboltOutlined />}
                data-testid="agent-overview-open-copilot-btn"
                onClick={() => copilot.openCopilot()}
              >
                {t('agents.dashboardOpenCopilot')}
              </Button>
            )}
            <Button
              size="small"
              icon={<ApartmentOutlined />}
              onClick={() => navigate('/agents/workflows')}
            >
              {t('agents.dashboardOpenWorkflows')}
            </Button>
          </Space>
        </Space>
      )}
    </ProCard>
  );
};

export default AgentOverviewCard;
