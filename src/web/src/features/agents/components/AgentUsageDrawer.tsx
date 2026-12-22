import React, { useEffect, useMemo, useRef, useState } from 'react';
import {
  App as AntdApp,
  Card,
  Col,
  Drawer,
  Empty,
  Progress,
  Row,
  Segmented,
  Skeleton,
  Space,
  Statistic,
  Table,
  Tooltip,
  Typography,
} from 'antd';
import type { ColumnsType } from 'antd/es/table';
import { BarChartOutlined } from '@ant-design/icons';
import { useQuery } from '@tanstack/react-query';
import { ApiError } from '@/api/client';
import { useI18n } from '@/shared/i18n';
import { agentsApi } from '../api';
import { agentsKeys } from '../api/queryKeys';
import type { AgentUsageDailyPointDto, AgentUsageProviderBreakdownDto } from '../types';

interface AgentUsageDrawerProps {
  open: boolean;
  canViewAll: boolean;
  onClose: () => void;
}

export const AgentUsageDrawer: React.FC<AgentUsageDrawerProps> = ({
  open,
  canViewAll,
  onClose,
}) => {
  const { message } = AntdApp.useApp();
  const { t } = useI18n();
  const [days, setDays] = useState<number>(7);
  const [scope, setScope] = useState<'mine' | 'all'>('mine');
  const lastErrorRef = useRef<unknown>(null);

  const effectiveScope: 'mine' | 'all' = canViewAll ? scope : 'mine';

  const usageQuery = useQuery({
    queryKey: agentsKeys.usage(days, effectiveScope),
    queryFn: ({ signal }) => agentsApi.getUsage(days, effectiveScope, signal),
    enabled: open,
  });

  useEffect(() => {
    if (!usageQuery.error || lastErrorRef.current === usageQuery.error) return;
    lastErrorRef.current = usageQuery.error;
    message.error(
      usageQuery.error instanceof ApiError ? usageQuery.error.localizedMessage : t('agents.loadError'),
    );
  }, [message, t, usageQuery.error]);

  const providerColumns: ColumnsType<AgentUsageProviderBreakdownDto> = [
    {
      title: t('agents.usageColProvider'),
      dataIndex: 'providerName',
      key: 'providerName',
    },
    {
      title: t('agents.usageColModel'),
      dataIndex: 'model',
      key: 'model',
      render: (value: string) => <Typography.Text code>{value}</Typography.Text>,
    },
    {
      title: t('agents.usageColRuns'),
      dataIndex: 'runs',
      key: 'runs',
      align: 'right',
    },
    {
      title: t('agents.usageColInputTokens'),
      dataIndex: 'inputTokens',
      key: 'inputTokens',
      align: 'right',
      render: (value: number) => value.toLocaleString(),
    },
    {
      title: t('agents.usageColOutputTokens'),
      dataIndex: 'outputTokens',
      key: 'outputTokens',
      align: 'right',
      render: (value: number) => value.toLocaleString(),
    },
    {
      title: t('agents.usageColFeedback'),
      key: 'feedback',
      align: 'right',
      render: (_: unknown, record: AgentUsageProviderBreakdownDto) => {
        const pos = record.positiveFeedbackCount ?? 0;
        const neg = record.negativeFeedbackCount ?? 0;
        const total = pos + neg;
        if (total === 0) {
          return <Typography.Text type="secondary">-</Typography.Text>;
        }
        const rate = Math.round((pos / total) * 100);
        return (
          <Space size={6} data-testid={`usage-feedback-${record.model}`}>
            <Typography.Text style={{ color: 'var(--aui-ok-fg)', fontSize: 12 }}>
              +{pos}
            </Typography.Text>
            <Typography.Text style={{ color: 'var(--aui-danger-fg)', fontSize: 12 }}>
              -{neg}
            </Typography.Text>
            <Typography.Text type="secondary" style={{ fontSize: 11.5 }}>
              ({rate}%)
            </Typography.Text>
          </Space>
        );
      },
    },
  ];

  const dailyColumns: ColumnsType<AgentUsageDailyPointDto> = [
    {
      title: t('agents.usageColDate'),
      dataIndex: 'date',
      key: 'date',
    },
    {
      title: t('agents.usageColRuns'),
      dataIndex: 'runs',
      key: 'runs',
      align: 'right',
    },
    {
      title: t('agents.usageColInputTokens'),
      dataIndex: 'inputTokens',
      key: 'inputTokens',
      align: 'right',
      render: (value: number) => value.toLocaleString(),
    },
    {
      title: t('agents.usageColOutputTokens'),
      dataIndex: 'outputTokens',
      key: 'outputTokens',
      align: 'right',
      render: (value: number) => value.toLocaleString(),
    },
  ];

  const data = usageQuery.data;
  const maxDailyTotal = useMemo(() => {
    let maxVal = 0;
    for (const pt of data?.dailySeries ?? []) {
      const sum = pt.inputTokens + pt.outputTokens;
      if (sum > maxVal) maxVal = sum;
    }
    return maxVal;
  }, [data?.dailySeries]);

  return (
    <Drawer
      title={
        <Space>
          <BarChartOutlined />
          <span>{t('agents.usageDrawerTitle')}</span>
        </Space>
      }
      open={open}
      onClose={onClose}
      size={720}
    >
      <Space orientation="vertical" size="middle" style={{ width: '100%' }}>
        <Space wrap style={{ width: '100%', justifyContent: 'space-between' }}>
          <Segmented
            value={days}
            onChange={(val) => setDays(Number(val))}
            options={[
              { label: t('agents.usageDaysOption', { days: 7 }), value: 7 },
              { label: t('agents.usageDaysOption', { days: 30 }), value: 30 },
              { label: t('agents.usageDaysOption', { days: 90 }), value: 90 },
            ]}
          />
          {canViewAll && (
            <Segmented
              value={effectiveScope}
              onChange={(val) => setScope(val as 'mine' | 'all')}
              options={[
                { label: t('agents.usageScopeMine'), value: 'mine' },
                { label: t('agents.usageScopeAll'), value: 'all' },
              ]}
            />
          )}
        </Space>

        {usageQuery.isLoading ? (
          <Skeleton active paragraph={{ rows: 6 }} />
        ) : usageQuery.isError ? (
          <Empty description={t('agents.loadError')} />
        ) : data ? (
          <>
            <Row gutter={[12, 12]}>
              <Col xs={12} sm={8}>
                <Card size="small">
                  <Statistic title={t('agents.usageTotalSessions')} value={data.totalSessions} />
                </Card>
              </Col>
              <Col xs={12} sm={8}>
                <Card size="small">
                  <Statistic
                    title={t('agents.usageTotalRuns')}
                    value={data.totalChatRuns + data.totalDiagnosisRuns}
                    suffix={
                      data.totalDiagnosisRuns > 0
                        ? `(${t('agents.usageDiagnosisRunsSuffix', { count: data.totalDiagnosisRuns })})`
                        : undefined
                    }
                  />
                </Card>
              </Col>
              <Col xs={24} sm={8}>
                <Card size="small">
                  <Statistic
                    title={t('agents.usageTotalTokens')}
                    value={data.totalInputTokens + data.totalOutputTokens}
                  />
                </Card>
              </Col>
              <Col xs={12}>
                <Card size="small">
                  <Statistic
                    title={t('agents.usageColInputTokens')}
                    value={data.totalInputTokens}
                  />
                </Card>
              </Col>
              <Col xs={12}>
                <Card size="small">
                  <Statistic
                    title={t('agents.usageColOutputTokens')}
                    value={data.totalOutputTokens}
                  />
                </Card>
              </Col>
            </Row>

            {(data.dailyUserTokenBudget > 0 || data.dailyGlobalTokenBudget > 0) && (
              <Card size="small" title={t('agents.usageBudgetTitle')}>
                <Space orientation="vertical" size="small" style={{ width: '100%' }}>
                  {data.dailyUserTokenBudget > 0 && (
                    <div>
                      <Typography.Text>
                        {t('agents.usageBudgetUserLabel', {
                          used: data.todayUserTokensUsed.toLocaleString(),
                          budget: data.dailyUserTokenBudget.toLocaleString(),
                        })}
                      </Typography.Text>
                      <Progress
                        percent={Math.min(
                          100,
                          Math.round((data.todayUserTokensUsed / data.dailyUserTokenBudget) * 100),
                        )}
                        status={
                          data.todayUserTokensUsed >= data.dailyUserTokenBudget
                            ? 'exception'
                            : 'active'
                        }
                      />
                    </div>
                  )}
                  {data.dailyGlobalTokenBudget > 0 && (
                    <div>
                      <Typography.Text>
                        {t('agents.usageBudgetGlobalLabel', {
                          used: data.todayGlobalTokensUsed.toLocaleString(),
                          budget: data.dailyGlobalTokenBudget.toLocaleString(),
                        })}
                      </Typography.Text>
                      <Progress
                        percent={Math.min(
                          100,
                          Math.round((data.todayGlobalTokensUsed / data.dailyGlobalTokenBudget) * 100),
                        )}
                        status={
                          data.todayGlobalTokensUsed >= data.dailyGlobalTokenBudget
                            ? 'exception'
                            : 'active'
                        }
                      />
                    </div>
                  )}
                </Space>
              </Card>
            )}

            <Card size="small" title={t('agents.usageByProviderModelTitle')}>
              <Table<AgentUsageProviderBreakdownDto>
                rowKey={(r) => `${r.providerName}:${r.model}`}
                size="small"
                columns={providerColumns}
                dataSource={data.byProviderModel}
                pagination={false}
                locale={{ emptyText: <Empty description={t('agents.usageEmpty')} /> }}
              />
            </Card>

            <Card size="small" title={t('agents.usageDailySeriesTitle')}>
              {data.dailySeries.length > 0 && maxDailyTotal > 0 && (
                <div style={{ marginBottom: 14 }} data-testid="agent-usage-trend-chart">
                  <div
                    style={{
                      display: 'flex',
                      justifyContent: 'space-between',
                      alignItems: 'center',
                      marginBottom: 8,
                      fontSize: 12,
                    }}
                  >
                    <Typography.Text type="secondary" style={{ fontSize: 12 }}>
                      {t('agents.usageTrendChartTitle')}
                    </Typography.Text>
                    <Space size={12}>
                      <span style={{ display: 'inline-flex', alignItems: 'center', gap: 4, fontSize: 11.5 }}>
                        <span
                          style={{
                            width: 8,
                            height: 8,
                            borderRadius: 2,
                            background: 'var(--aui-accent-fg)',
                            display: 'inline-block',
                          }}
                        />
                        {t('agents.usageColInputTokens')}
                      </span>
                      <span style={{ display: 'inline-flex', alignItems: 'center', gap: 4, fontSize: 11.5 }}>
                        <span
                          style={{
                            width: 8,
                            height: 8,
                            borderRadius: 2,
                            background: 'var(--aui-ok-fg)',
                            display: 'inline-block',
                          }}
                        />
                        {t('agents.usageColOutputTokens')}
                      </span>
                    </Space>
                  </div>
                  <div
                    style={{
                      display: 'flex',
                      alignItems: 'flex-end',
                      gap: 6,
                      height: 92,
                      padding: '8px 10px 4px',
                      borderRadius: 8,
                      background: 'var(--aui-surface-subtle)',
                      border: '1px solid var(--aui-border)',
                      overflowX: 'auto',
                    }}
                  >
                    {data.dailySeries.map((pt) => {
                      const total = pt.inputTokens + pt.outputTokens;
                      const heightPct = Math.max(4, Math.round((total / maxDailyTotal) * 100));
                      const inputRatio = total > 0 ? Math.round((pt.inputTokens / total) * 100) : 0;
                      return (
                        <Tooltip
                          key={pt.date}
                          title={`${pt.date} · ${t('agents.tokenUsage', { input: pt.inputTokens, output: pt.outputTokens })}`}
                        >
                          <div
                            style={{
                              flex: '1 1 18px',
                              minWidth: 16,
                              maxWidth: 42,
                              height: '100%',
                              display: 'flex',
                              flexDirection: 'column',
                              justifyContent: 'flex-end',
                              alignItems: 'center',
                              gap: 4,
                            }}
                          >
                            <div
                              style={{
                                width: '100%',
                                height: `${heightPct}%`,
                                borderRadius: 4,
                                overflow: 'hidden',
                                display: 'flex',
                                flexDirection: 'column',
                              }}
                            >
                              <div
                                style={{
                                  height: `${100 - inputRatio}%`,
                                  background: 'var(--aui-ok-fg)',
                                }}
                              />
                              <div
                                style={{
                                  height: `${inputRatio}%`,
                                  background: 'var(--aui-accent-fg)',
                                }}
                              />
                            </div>
                            <span
                              style={{
                                fontSize: 10,
                                color: 'var(--aui-fg-muted)',
                                whiteSpace: 'nowrap',
                              }}
                            >
                              {pt.date.slice(5)}
                            </span>
                          </div>
                        </Tooltip>
                      );
                    })}
                  </div>
                </div>
              )}
              <Table<AgentUsageDailyPointDto>
                rowKey="date"
                size="small"
                columns={dailyColumns}
                dataSource={data.dailySeries}
                pagination={{ pageSize: 10, hideOnSinglePage: true }}
                locale={{ emptyText: <Empty description={t('agents.usageEmpty')} /> }}
              />
            </Card>
          </>
        ) : null}
      </Space>
    </Drawer>
  );
};
