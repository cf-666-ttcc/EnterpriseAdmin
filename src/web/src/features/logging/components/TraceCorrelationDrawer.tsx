import React, { useMemo, useState } from 'react';
import {
  Alert,
  Button,
  Card,
  Col,
  Drawer,
  Empty,
  Row,
  Segmented,
  Space,
  Spin,
  Statistic,
  Tag,
  Timeline,
  Typography,
} from 'antd';
import { BranchesOutlined, ExpandAltOutlined, RobotOutlined } from '@ant-design/icons';
import { useQuery } from '@tanstack/react-query';
import { Link } from 'react-router-dom';
import { useDisplayFormat } from '@/app/providers/UserPreferencesContext';
import { useAgentCopilot } from '@/shared/agent/context';
import { useI18n } from '@/shared/i18n';
import { loggingApi } from '../api';
import { loggingKeys } from '../api/queryKeys';
import type {
  CorrelationFlowNodeDto,
  CorrelationTarget,
  CorrelationTimelineItemDto,
  LogCorrelationParams,
  LogCorrelationResultDto,
} from '../types';
import { JsonCodeBlock, LogCategoryTag, SeverityTag } from './LogBadges';
import { resolveOperationTitle } from '../utils/operationTitle';
import { LogFlowGraph } from './LogFlowGraph';

interface CorrelationViewProps {
  result: LogCorrelationResultDto;
  onCorrelate?: (target: CorrelationTarget) => void;
}

export const CorrelationView: React.FC<CorrelationViewProps> = ({ result, onCorrelate }) => {
  const { t } = useI18n();
  const { formatDateTime } = useDisplayFormat();
  const [viewMode, setViewMode] = useState<'both' | 'graph' | 'timeline'>('both');
  const [categoryFilter, setCategoryFilter] = useState<string | null>(null);
  const [selectedNode, setSelectedNode] = useState<CorrelationFlowNodeDto | null>(null);
  const [expandedId, setExpandedId] = useState<string | null>(null);

  const filteredTimeline = useMemo(() => {
    return result.timeline.filter((item) => {
      if (categoryFilter && item.category !== categoryFilter) return false;
      if (selectedNode) {
        const needle = selectedNode.label.toLowerCase();
        const hay = `${item.title} ${item.summary} ${item.clientIp ?? ''} ${item.actorName ?? ''}`.toLowerCase();
        if (!hay.includes(needle) && item.category !== selectedNode.kind) return false;
      }
      return true;
    });
  }, [categoryFilter, result.timeline, selectedNode]);

  const categories = useMemo(
    () => Object.entries(result.summary.categoryCounts ?? {}).filter(([, count]) => count > 0),
    [result.summary.categoryCounts],
  );

  return (
    <Space direction="vertical" size={16} style={{ width: '100%' }}>
      <Row gutter={[12, 12]}>
        <Col xs={12} sm={6} md={4}>
          <Card size="small">
            <Statistic title={t('logging.statTotalEvents')} value={result.summary.totalEvents} />
          </Card>
        </Col>
        <Col xs={12} sm={6} md={4}>
          <Card size="small">
            <Statistic
              title={t('logging.statErrorEvents')}
              value={result.summary.errorEvents}
              styles={result.summary.errorEvents > 0 ? { content: { color: '#cf1322' } } : undefined}
            />
          </Card>
        </Col>
        <Col xs={12} sm={6} md={4}>
          <Card size="small">
            <Statistic title={t('logging.statTraces')} value={result.summary.distinctTraceCount} />
          </Card>
        </Col>
        <Col xs={12} sm={6} md={4}>
          <Card size="small">
            <Statistic title={t('logging.statUsers')} value={result.summary.distinctUserCount} />
          </Card>
        </Col>
        <Col xs={12} sm={6} md={4}>
          <Card size="small">
            <Statistic title={t('logging.statSessions')} value={result.summary.distinctSessionCount} />
          </Card>
        </Col>
        <Col xs={12} sm={6} md={4}>
          <Card size="small">
            <Statistic title={t('logging.statIps')} value={result.summary.distinctIpCount} />
          </Card>
        </Col>
      </Row>

      <div
        style={{
          display: 'flex',
          justifyContent: 'space-between',
          alignItems: 'center',
          flexWrap: 'wrap',
          gap: 12,
        }}
      >
        <Space size={6} wrap>
          <Tag
            color={categoryFilter === null ? 'processing' : 'default'}
            style={{ cursor: 'pointer' }}
            onClick={() => setCategoryFilter(null)}
          >
            {t('logging.filterAll')} ({result.summary.totalEvents})
          </Tag>
          {categories.map(([cat, count]) => (
            <span
              key={cat}
              style={{
                cursor: 'pointer',
                opacity: categoryFilter && categoryFilter !== cat ? 0.45 : 1,
              }}
              onClick={() => setCategoryFilter((prev) => (prev === cat ? null : cat))}
            >
              <LogCategoryTag category={cat} />
              <Typography.Text type="secondary" style={{ fontSize: 12, marginRight: 4 }}>
                {count}
              </Typography.Text>
            </span>
          ))}
        </Space>

        <Segmented
          value={viewMode}
          onChange={(v) => setViewMode(v as 'both' | 'graph' | 'timeline')}
          options={[
            { label: t('logging.viewBoth'), value: 'both' },
            { label: t('logging.viewGraph'), value: 'graph' },
            { label: t('logging.viewTimeline'), value: 'timeline' },
          ]}
        />
      </div>

      {viewMode !== 'timeline' ? (
        <Card size="small" title={t('logging.flowGraphTitle')}>
          <LogFlowGraph
            graph={result.flowGraph}
            selectedNodeId={selectedNode?.id ?? null}
            onSelectNode={setSelectedNode}
          />
        </Card>
      ) : null}

      {viewMode !== 'graph' ? (
        <Card
          size="small"
          title={t('logging.timelineTitle', { count: filteredTimeline.length })}
        >
          {filteredTimeline.length === 0 ? (
            <Empty description={t('logging.timelineEmpty')} />
          ) : (
            <Timeline
              items={filteredTimeline.map((item: CorrelationTimelineItemDto) => {
                const isError =
                  item.severity.toLowerCase() === 'error' ||
                  item.severity.toLowerCase() === 'critical';
                const isExpanded = expandedId === item.id;
                const detailObj =
                  item.detail && typeof item.detail === 'object'
                    ? (item.detail as Record<string, unknown>)
                    : null;
                const displayTitle =
                  item.category === 'operations' && typeof detailObj?.titleKey === 'string'
                    ? resolveOperationTitle(t, detailObj.titleKey, item.title)
                    : item.title;
                return {
                  key: `${item.category}-${item.id}`,
                  color: isError ? 'red' : item.severity.toLowerCase() === 'warning' ? 'orange' : 'blue',
                  content: (
                    <div style={{ paddingBottom: 6 }}>
                      <Space size={6} wrap>
                        <Typography.Text type="secondary" style={{ fontSize: 12 }}>
                          {formatDateTime(item.timestampUtc)}
                        </Typography.Text>
                        <LogCategoryTag category={item.category} />
                        <SeverityTag severity={item.severity} />
                        <Typography.Text strong>{displayTitle}</Typography.Text>
                        {item.durationMs !== null && item.durationMs !== undefined ? (
                          <Tag>{t('logging.durationMs', { ms: item.durationMs })}</Tag>
                        ) : null}
                      </Space>
                      {item.summary ? (
                        <div style={{ marginTop: 4 }}>
                          <Typography.Text>{item.summary}</Typography.Text>
                        </div>
                      ) : null}
                      <Space size={12} wrap style={{ marginTop: 4, fontSize: 12 }}>
                        {item.actorName ? (
                          <Typography.Text type="secondary">
                            {t('logging.colActor')}: {item.actorName}
                          </Typography.Text>
                        ) : null}
                        {item.clientIp ? (
                          <Typography.Link
                            onClick={() => onCorrelate?.({ clientIp: item.clientIp ?? undefined })}
                            style={{ fontSize: 12 }}
                          >
                            {t('logging.ipPrefix', {
                              ip: `${item.clientIp}${item.ipLocation ? ` (${item.ipLocation})` : ''}`,
                            })}
                          </Typography.Link>
                        ) : null}
                        {item.deviceSummary ? (
                          <Typography.Text type="secondary">{item.deviceSummary}</Typography.Text>
                        ) : null}
                        {item.traceId ? (
                          <Typography.Link
                            onClick={() => onCorrelate?.({ traceId: item.traceId })}
                            style={{ fontFamily: 'monospace', fontSize: 12 }}
                          >
                            {t('logging.tracePrefix', { trace: item.traceId.slice(0, 14) })}
                          </Typography.Link>
                        ) : null}
                        {item.detail ? (
                          <Typography.Link
                            onClick={() => setExpandedId(isExpanded ? null : item.id)}
                            style={{ fontSize: 12 }}
                          >
                            {isExpanded ? t('logging.hideDetail') : t('logging.showDetail')}
                          </Typography.Link>
                        ) : null}
                      </Space>
                      {isExpanded && item.detail ? (
                        <div style={{ marginTop: 8 }}>
                          <JsonCodeBlock value={item.detail} maxHeight={220} />
                        </div>
                      ) : null}
                    </div>
                  ),
                };
              })}
            />
          )}
        </Card>
      ) : null}
    </Space>
  );
};

interface TraceCorrelationDrawerProps {
  target: CorrelationTarget | null;
  onClose: () => void;
  onChangeTarget?: (target: CorrelationTarget) => void;
}

export const TraceCorrelationDrawer: React.FC<TraceCorrelationDrawerProps> = ({
  target,
  onClose,
  onChangeTarget,
}) => {
  const { t } = useI18n();
  const copilot = useAgentCopilot();
  const hasAnyKey = Boolean(
    target?.traceId || target?.userId || target?.sessionId || target?.clientIp,
  );

  const params: LogCorrelationParams = useMemo(
    () => ({
      traceId: target?.traceId,
      userId: target?.userId,
      sessionId: target?.sessionId,
      clientIp: target?.clientIp,
      limit: 200,
    }),
    [target?.clientIp, target?.sessionId, target?.traceId, target?.userId],
  );

  const query = useQuery({
    queryKey: loggingKeys.correlate(params),
    queryFn: ({ signal }) => loggingApi.correlate(params, signal),
    enabled: hasAnyKey,
  });

  const fullPageLink = useMemo(() => {
    const sp = new URLSearchParams();
    if (target?.traceId) sp.set('traceId', target.traceId);
    if (target?.userId) sp.set('userId', target.userId);
    if (target?.sessionId) sp.set('sessionId', target.sessionId);
    if (target?.clientIp) sp.set('clientIp', target.clientIp);
    const qs = sp.toString();
    return qs ? `/logging/correlation?${qs}` : '/logging/correlation';
  }, [target]);

  return (
    <Drawer
      open={hasAnyKey}
      onClose={onClose}
      size="large"
      styles={{ wrapper: { width: 'min(1040px, 94vw)' } }}
      title={
        <Space>
          <BranchesOutlined />
          <span>{t('logging.correlationDrawerTitle')}</span>
        </Space>
      }
      extra={
        <Space>
          {copilot && hasAnyKey ? (
            <Button
              size="small"
              icon={<RobotOutlined />}
              onClick={() => {
                const prompt = target?.traceId
                  ? t('logging.aiExplainTracePrompt', { traceId: target.traceId })
                  : target?.clientIp
                    ? t('logging.aiExplainIpPrompt', { clientIp: target.clientIp })
                    : t('logging.aiLogHealthTriagePrompt');
                copilot.openCopilot({
                  agentSlug: 'log-analyst',
                  prompt,
                  autoSend: true,
                  contextOverride: target?.traceId
                    ? {
                        moduleKey: 'logging',
                        routePath: '/logging/correlation',
                        entityType: 'TraceId',
                        entityId: target.traceId,
                        title: t('logging.tracePrefix', { trace: target.traceId }),
                      }
                    : target?.clientIp
                      ? {
                          moduleKey: 'logging',
                          routePath: '/logging/correlation',
                          entityType: 'ClientIp',
                          entityId: target.clientIp,
                          title: t('logging.ipPrefix', { ip: target.clientIp }),
                        }
                      : undefined,
                });
              }}
            >
              {t('logging.aiExplainCorrelation')}
            </Button>
          ) : null}
          <Link to={fullPageLink} onClick={onClose}>
            <Button type="link" icon={<ExpandAltOutlined />}>
              {t('logging.openInWorkbench')}
            </Button>
          </Link>
        </Space>
      }
    >
      {query.isLoading ? (
        <div style={{ textAlign: 'center', padding: 48 }}>
          <Spin />
        </div>
      ) : query.isError ? (
        <Alert
          type="error"
          showIcon
          title={t('logging.loadError')}
          description={query.error instanceof Error ? query.error.message : undefined}
        />
      ) : query.data ? (
        <CorrelationView
          result={query.data}
          onCorrelate={(next) => onChangeTarget?.(next)}
        />
      ) : null}
    </Drawer>
  );
};
