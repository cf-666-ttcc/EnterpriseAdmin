import React, { useEffect, useMemo, useRef, useState } from 'react';
import {
  Alert,
  App as AntdApp,
  Button,
  Card,
  Divider,
  Drawer,
  Empty,
  Input,
  Popconfirm,
  Segmented,
  Select,
  Skeleton,
  Space,
  Tabs,
  Tag,
  Timeline,
  Typography,
} from 'antd';
import {
  CheckCircleOutlined,
  CheckOutlined,
  CloseCircleOutlined,
  CopyOutlined,
  HistoryOutlined,
  PlayCircleOutlined,
  StopOutlined,
} from '@ant-design/icons';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { ApiError } from '@/api/client';
import { useDisplayFormat } from '@/app/providers/UserPreferencesContext';
import { useI18n } from '@/shared/i18n';
import { agentsApi } from '../api';
import { agentsKeys } from '../api/queryKeys';
import type {
  AgentProviderOptionDto,
  AgentWorkflowCheckpointDto,
  AgentWorkflowDetailDto,
  AgentWorkflowLedgersDto,
  AgentWorkflowPendingApprovalDto,
  AgentWorkflowRunDetailDto,
  AgentWorkflowStageStateDto,
} from '../types';
import { AgentMarkdownViewer } from './AgentMarkdownViewer';
import { WorkflowGraphCanvas } from './WorkflowGraphCanvas';

export interface AgentWorkflowRunDrawerProps {
  open: boolean;
  startWorkflow: AgentWorkflowDetailDto | null;
  runId: string | null;
  providers: AgentProviderOptionDto[];
  onClose: () => void;
  onRunStarted: (run: AgentWorkflowRunDetailDto) => void;
}

function runStatusColor(status: string): string {
  switch (status) {
    case 'Completed':
      return 'success';
    case 'Running':
    case 'Queued':
      return 'processing';
    case 'WaitingApproval':
      return 'warning';
    case 'Failed':
      return 'error';
    case 'Cancelled':
      return 'default';
    default:
      return 'default';
  }
}

function formatJsonPretty(raw: string): string {
  try {
    return JSON.stringify(JSON.parse(raw), null, 2);
  } catch {
    return raw;
  }
}

export const AgentWorkflowRunDrawer: React.FC<AgentWorkflowRunDrawerProps> = ({
  open,
  startWorkflow,
  runId,
  providers,
  onClose,
  onRunStarted,
}) => {
  const { t } = useI18n();
  const { message } = AntdApp.useApp();
  const { formatDateTime } = useDisplayFormat();
  const qc = useQueryClient();

  const [prompt, setPrompt] = useState('');
  const [selectedProviderModel, setSelectedProviderModel] = useState<string | undefined>(undefined);
  const [selectedNodeId, setSelectedNodeId] = useState<string | null>(null);
  const [approvalReason, setApprovalReason] = useState('');
  const [copiedFinal, setCopiedFinal] = useState(false);

  // Live streaming overrides layered over query snapshot
  const [liveStageStatus, setLiveStageStatus] = useState<Record<string, string>>({});
  const [liveStageTexts, setLiveStageTexts] = useState<Record<string, string>>({});
  const [liveCheckpoints, setLiveCheckpoints] = useState<AgentWorkflowCheckpointDto[]>([]);
  const [livePendingApproval, setLivePendingApproval] = useState<AgentWorkflowPendingApprovalDto | null>(null);
  const [liveMermaid, setLiveMermaid] = useState<string | null>(null);
  const [liveLedgers, setLiveLedgers] = useState<AgentWorkflowLedgersDto | null>(null);
  const [isStreamingLive, setIsStreamingLive] = useState(false);

  const attachedBgRunIdRef = useRef<string | null>(null);
  const abortRef = useRef<AbortController | null>(null);

  const runQuery = useQuery({
    queryKey: agentsKeys.workflowRunDetail(runId ?? ''),
    queryFn: ({ signal }) => agentsApi.getWorkflowRun(runId!, signal),
    enabled: open && Boolean(runId),
  });

  const runDetail = runId ? runQuery.data ?? null : null;

  useEffect(() => () => {
    abortRef.current?.abort();
  }, []);

  // Attach resumable SSE stream whenever inspecting an in-flight workflow background run
  useEffect(() => {
    const bgRunId = runDetail?.backgroundRunId;
    const isActive =
      runDetail?.status === 'Queued' || runDetail?.status === 'Running';
    if (!open || !runId || !bgRunId || !isActive) {
      return;
    }
    if (attachedBgRunIdRef.current === bgRunId) {
      return;
    }

    attachedBgRunIdRef.current = bgRunId;
    let cancelled = false;
    const controller = new AbortController();
    abortRef.current = controller;

    void Promise.resolve().then(async () => {
      if (cancelled) return;
      setIsStreamingLive(true);
      setLiveStageStatus({});
      setLiveStageTexts({});
      setLiveCheckpoints([]);
      setLivePendingApproval(null);
      setLiveLedgers(null);

      try {
        await agentsApi.streamRunEvents(
          bgRunId,
          {
            onWorkflowStarted: (evt) => {
              if (evt.mermaidGraph) {
                setLiveMermaid(evt.mermaidGraph);
              }
            },
            onWorkflowStageStarted: (evt) => {
              setLiveStageStatus((prev) => ({ ...prev, [evt.nodeId]: 'Running' }));
              setSelectedNodeId((curr) => curr ?? evt.nodeId);
            },
            onTextDelta: (evt) => {
              const target = evt.nodeId ?? '__stream__';
              setLiveStageTexts((prev) => ({ ...prev, [target]: (prev[target] ?? '') + evt.delta }));
            },
            onWorkflowStageCompleted: (evt) => {
              setLiveStageStatus((prev) => ({ ...prev, [evt.nodeId]: 'Completed' }));
            },
            onCheckpointSaved: (evt) => {
              setLiveCheckpoints((prev) => {
                if (prev.some((c) => c.checkpointId === evt.checkpointId)) return prev;
                return [
                  ...prev,
                  {
                    id: evt.checkpointId,
                    checkpointId: evt.checkpointId,
                    parentCheckpointId: evt.parentCheckpointId,
                    stepIndex: evt.stepIndex,
                    executorId: evt.executorId,
                    createdAtUtc: evt.createdAtUtc,
                  },
                ];
              });
            },
            onWorkflowApprovalRequired: (approval) => {
              setLivePendingApproval(approval);
              setLiveStageStatus((prev) => ({
                ...prev,
                [approval.targetNodeId]: 'WaitingApproval',
              }));
            },
            onWorkflowApprovalResolved: () => {
              setLivePendingApproval(null);
            },
            onWorkflowWarning: (evt) => {
              if (evt.message) {
                message.warning(evt.message);
              }
            },
            onWorkflowLedgerUpdated: (evt) => {
              setLiveLedgers((prev) => {
                const next: AgentWorkflowLedgersDto = {
                  taskLedgerMarkdown: prev?.taskLedgerMarkdown ?? null,
                  planRevisionCount: prev?.planRevisionCount ?? 0,
                  progressEntries: [...(prev?.progressEntries ?? [])],
                  criticReviews: [...(prev?.criticReviews ?? [])],
                };
                if (typeof evt.taskLedgerMarkdown === 'string') {
                  next.taskLedgerMarkdown = evt.taskLedgerMarkdown;
                }
                if (typeof evt.planRevisionCount === 'number') {
                  next.planRevisionCount = evt.planRevisionCount;
                }
                if (evt.progressEntry) {
                  next.progressEntries = [...(next.progressEntries ?? []), evt.progressEntry];
                }
                if (evt.criticReview) {
                  next.criticReviews = [...(next.criticReviews ?? []), evt.criticReview];
                }
                return next;
              });
            },
            onReconnecting: (attempt) => {
              if (attempt === 1) {
                message.info(t('agents.streamReconnecting'));
              }
            },
            onError: (err) => {
              message.error(err.message || t('agents.streamErrorTitle'));
            },
          },
          { afterSeq: 0, signal: controller.signal },
        );
      } catch (err) {
        if (!cancelled && !(err instanceof ApiError && err.kind === 'aborted')) {
          message.error(err instanceof ApiError ? err.localizedMessage : t('agents.streamErrorTitle'));
        }
      } finally {
        if (!cancelled) {
          setIsStreamingLive(false);
          attachedBgRunIdRef.current = null;
          await Promise.all([
            qc.invalidateQueries({ queryKey: agentsKeys.workflowRunDetail(runId) }),
            qc.invalidateQueries({ queryKey: agentsKeys.workflowRuns() }),
          ]);
        }
      }
    });

    return () => {
      cancelled = true;
      controller.abort();
      if (attachedBgRunIdRef.current === bgRunId) {
        attachedBgRunIdRef.current = null;
      }
    };
  }, [message, open, qc, runDetail?.backgroundRunId, runDetail?.status, runId, t]);

  const startMutation = useMutation({
    mutationFn: async () => {
      if (!startWorkflow) throw new Error('No workflow selected');
      let providerId: string | null = null;
      let model: string | null = null;
      if (selectedProviderModel) {
        const sep = selectedProviderModel.indexOf('::');
        if (sep > 0) {
          providerId = selectedProviderModel.slice(0, sep);
          model = selectedProviderModel.slice(sep + 2);
        }
      }
      return agentsApi.startWorkflowRun(startWorkflow.id, {
        prompt: prompt.trim(),
        providerId,
        model,
      });
    },
    onSuccess: async (started) => {
      setPrompt('');
      qc.setQueryData(agentsKeys.workflowRunDetail(started.id), started);
      await qc.invalidateQueries({ queryKey: agentsKeys.workflowRuns() });
      onRunStarted(started);
    },
    onError: (err) => {
      message.error(err instanceof ApiError ? err.localizedMessage : t('agents.loadError'));
    },
  });

  const approvalMutation = useMutation({
    mutationFn: async (approved: boolean) => {
      if (!runDetail || !effectivePendingApproval) throw new Error('No pending approval');
      return agentsApi.submitWorkflowApproval(runDetail.id, {
        requestId: effectivePendingApproval.requestId,
        approved,
        reason: approvalReason.trim() || null,
        rowVersion: runDetail.rowVersion,
      });
    },
    onSuccess: async (resumed) => {
      setApprovalReason('');
      setLivePendingApproval(null);
      message.success(t('agents.workflowsRunApprovalSubmitted'));
      qc.setQueryData(agentsKeys.workflowRunDetail(resumed.id), resumed);
      await qc.invalidateQueries({ queryKey: agentsKeys.workflowRuns() });
    },
    onError: (err) => {
      message.error(err instanceof ApiError ? err.localizedMessage : t('agents.loadError'));
    },
  });

  const resumeCheckpointMutation = useMutation({
    mutationFn: async (checkpointId: string) => {
      if (!runDetail) throw new Error('No run');
      return agentsApi.resumeWorkflowCheckpoint(runDetail.id, checkpointId, {
        rowVersion: runDetail.rowVersion,
      });
    },
    onSuccess: async (resumed) => {
      message.success(t('agents.workflowsRunResumeSubmitted'));
      qc.setQueryData(agentsKeys.workflowRunDetail(resumed.id), resumed);
      await qc.invalidateQueries({ queryKey: agentsKeys.workflowRuns() });
    },
    onError: (err) => {
      message.error(err instanceof ApiError ? err.localizedMessage : t('agents.loadError'));
    },
  });

  const cancelMutation = useMutation({
    mutationFn: async () => {
      if (!runDetail?.backgroundRunId) return;
      await agentsApi.cancelRun(runDetail.backgroundRunId);
    },
    onSuccess: async () => {
      abortRef.current?.abort();
      message.info(t('agents.workflowsRunCancelledMsg'));
      if (runId) {
        await Promise.all([
          qc.invalidateQueries({ queryKey: agentsKeys.workflowRunDetail(runId) }),
          qc.invalidateQueries({ queryKey: agentsKeys.workflowRuns() }),
        ]);
      }
    },
  });

  const providerModelOptions = useMemo(
    () =>
      providers.flatMap((p) =>
        p.models.map((m) => ({
          label: `${p.name} · ${m}`,
          value: `${p.id}::${m}`,
        })),
      ),
    [providers],
  );

  const mergedStages = useMemo<AgentWorkflowStageStateDto[]>(() => {
    const base = runDetail?.stages ?? [];
    return base.map((st) => ({
      ...st,
      status: liveStageStatus[st.nodeId] ?? st.status,
      fullOutput: liveStageTexts[st.nodeId] ?? st.fullOutput,
    }));
  }, [liveStageStatus, liveStageTexts, runDetail?.stages]);

  const effectivePendingApproval = livePendingApproval ?? runDetail?.pendingApproval ?? null;

  const mergedLedgers = useMemo<AgentWorkflowLedgersDto | null>(() => {
    const base = runDetail?.ledgers ?? null;
    if (!base && !liveLedgers) return null;
    const progressEntries = liveLedgers?.progressEntries?.length
      ? liveLedgers.progressEntries
      : base?.progressEntries ?? [];
    const criticReviews = liveLedgers?.criticReviews?.length
      ? liveLedgers.criticReviews
      : base?.criticReviews ?? [];
    return {
      taskLedgerMarkdown: liveLedgers?.taskLedgerMarkdown ?? base?.taskLedgerMarkdown ?? null,
      planRevisionCount: Math.max(liveLedgers?.planRevisionCount ?? 0, base?.planRevisionCount ?? 0),
      progressEntries,
      criticReviews,
    };
  }, [liveLedgers, runDetail?.ledgers]);

  const hasLedgersContent = Boolean(
    mergedLedgers
      && (mergedLedgers.taskLedgerMarkdown
        || (mergedLedgers.progressEntries && mergedLedgers.progressEntries.length > 0)
        || (mergedLedgers.criticReviews && mergedLedgers.criticReviews.length > 0)),
  );

  const mergedCheckpoints = useMemo<AgentWorkflowCheckpointDto[]>(() => {
    const map = new Map<string, AgentWorkflowCheckpointDto>();
    for (const cp of runDetail?.checkpoints ?? []) {
      map.set(cp.checkpointId, cp);
    }
    for (const cp of liveCheckpoints) {
      if (!map.has(cp.checkpointId)) {
        map.set(cp.checkpointId, cp);
      }
    }
    return Array.from(map.values()).sort((a, b) => a.stepIndex - b.stepIndex);
  }, [liveCheckpoints, runDetail?.checkpoints]);

  const activeStage = useMemo(() => {
    if (selectedNodeId) {
      return mergedStages.find((s) => s.nodeId === selectedNodeId) ?? null;
    }
    return (
      mergedStages.find((s) => s.status === 'Running' || s.status === 'WaitingApproval')
      ?? mergedStages[mergedStages.length - 1]
      ?? null
    );
  }, [mergedStages, selectedNodeId]);

  const statusLabel = (status: string): string => {
    switch (status) {
      case 'Queued':
        return t('agents.workflowsStatusQueued');
      case 'Running':
        return t('agents.workflowsStatusRunning');
      case 'WaitingApproval':
        return t('agents.workflowsStatusWaitingApproval');
      case 'Completed':
        return t('agents.workflowsStatusCompleted');
      case 'Failed':
        return t('agents.workflowsStatusFailed');
      case 'Cancelled':
        return t('agents.workflowsStatusCancelled');
      default:
        return t('agents.workflowsStatusPending');
    }
  };

  const isRunning = runDetail?.status === 'Queued' || runDetail?.status === 'Running' || isStreamingLive;

  return (
    <Drawer
      open={open}
      onClose={onClose}
      size={780}
      destroyOnHidden
      title={
        runId
          ? `${t('agents.workflowsRunDrawerInspectTitle')}${runDetail ? ` · ${runDetail.workflowNameSnapshot}` : ''}`
          : `${t('agents.workflowsRunDrawerStartTitle')}${startWorkflow ? ` · ${startWorkflow.displayName}` : ''}`
      }
      extra={
        runDetail && isRunning && runDetail.backgroundRunId ? (
          <Button
            danger
            size="small"
            icon={<StopOutlined />}
            loading={cancelMutation.isPending}
            data-testid="workflow-run-cancel-btn"
            onClick={() => cancelMutation.mutate()}
          >
            {t('agents.workflowsRunCancelBtn')}
          </Button>
        ) : null
      }
    >
      {!runId && startWorkflow ? (
        <Space orientation="vertical" style={{ width: '100%' }} size={16}>
          <Typography.Paragraph type="secondary" style={{ marginBottom: 0 }}>
            {startWorkflow.description}
          </Typography.Paragraph>

          <WorkflowGraphCanvas
            pattern={startWorkflow.pattern}
            graph={startWorkflow.graph}
            mermaidSource={startWorkflow.mermaidPreview}
          />

          <div>
            <Typography.Text strong style={{ display: 'block', marginBottom: 6 }}>
              {t('agents.workflowsRunPromptLabel')}
            </Typography.Text>
            <Input.TextArea
              rows={4}
              value={prompt}
              onChange={(e) => setPrompt(e.target.value)}
              placeholder={t('agents.workflowsRunPromptPlaceholder')}
              data-testid="workflow-run-prompt-input"
            />
          </div>

          {providerModelOptions.length > 0 ? (
            <div>
              <Typography.Text strong style={{ display: 'block', marginBottom: 6 }}>
                {t('agents.workflowsRunProviderLabel')}
              </Typography.Text>
              <Select
                allowClear
                style={{ width: '100%' }}
                options={providerModelOptions}
                value={selectedProviderModel}
                onChange={setSelectedProviderModel}
                placeholder={t('agents.workflowsRunProviderLabel')}
              />
            </div>
          ) : null}

          <Button
            type="primary"
            icon={<PlayCircleOutlined />}
            disabled={!prompt.trim()}
            loading={startMutation.isPending}
            data-testid="workflow-run-start-btn"
            onClick={() => startMutation.mutate()}
          >
            {t('agents.workflowsRunStartBtn')}
          </Button>
        </Space>
      ) : runQuery.isLoading && !runDetail ? (
        <Skeleton active paragraph={{ rows: 8 }} />
      ) : runDetail ? (
        <Space orientation="vertical" style={{ width: '100%' }} size={14}>
          <Space wrap>
            <Tag color={runStatusColor(runDetail.status)}>{statusLabel(runDetail.status)}</Tag>
            <Tag>{runDetail.patternSnapshot}</Tag>
            {runDetail.modelSnapshot ? (
              <Tag>{`${runDetail.providerNameSnapshot ?? ''} · ${runDetail.modelSnapshot}`}</Tag>
            ) : null}
            {runDetail.durationMs ? (
              <Typography.Text type="secondary" style={{ fontSize: 12 }}>
                {`${(runDetail.durationMs / 1000).toFixed(1)}s`}
              </Typography.Text>
            ) : null}
            {runDetail.totalInputTokens || runDetail.totalOutputTokens ? (
              <Typography.Text type="secondary" style={{ fontSize: 12 }}>
                {t('agents.workflowsRunTokensSummary', {
                  input: runDetail.totalInputTokens ?? 0,
                  output: runDetail.totalOutputTokens ?? 0,
                })}
              </Typography.Text>
            ) : null}
          </Space>

          <Card size="small" className="aui-subtle-card">
            <Typography.Text style={{ whiteSpace: 'pre-wrap' }}>{runDetail.prompt}</Typography.Text>
          </Card>

          {runDetail.errorMessage ? (
            <Alert
              type="error"
              showIcon
              title={runDetail.errorCode ?? t('agents.workflowsRunErrorFallback')}
              description={runDetail.errorMessage}
            />
          ) : null}

          {effectivePendingApproval ? (
            <Card
              size="small"
              className="aui-approval-card"
              data-testid="workflow-approval-card"
              title={
                <Space wrap>
                  <Tag color="warning">{effectivePendingApproval.kind}</Tag>
                  {effectivePendingApproval.toolName ? (
                    <Tag color="blue" data-testid="workflow-approval-tool-tag">
                      {effectivePendingApproval.toolName}
                    </Tag>
                  ) : null}
                  <Typography.Text strong>{t('agents.workflowsRunApprovalBannerTitle')}</Typography.Text>
                </Space>
              }
            >
              <Space orientation="vertical" style={{ width: '100%' }} size={10}>
                <Typography.Text>
                  <strong>{effectivePendingApproval.targetDisplayName}</strong>: {effectivePendingApproval.prompt}
                </Typography.Text>
                {effectivePendingApproval.previousSummary ? (
                  <pre className="aui-approval-pre" style={{ maxHeight: 160 }}>
                    {effectivePendingApproval.previousSummary}
                  </pre>
                ) : null}
                {effectivePendingApproval.argumentsJson ? (
                  <pre className="aui-approval-pre" style={{ fontSize: 11.5 }}>
                    {formatJsonPretty(effectivePendingApproval.argumentsJson)}
                  </pre>
                ) : null}
                <Input
                  value={approvalReason}
                  onChange={(e) => setApprovalReason(e.target.value)}
                  placeholder={t('agents.workflowsRunApprovalReasonPlaceholder')}
                />
                <Space>
                  <Button
                    type="primary"
                    icon={<CheckCircleOutlined />}
                    loading={approvalMutation.isPending}
                    data-testid="workflow-approve-btn"
                    onClick={() => approvalMutation.mutate(true)}
                  >
                    {t('agents.workflowsRunApproveBtn')}
                  </Button>
                  <Button
                    danger={effectivePendingApproval.kind !== 'MagenticPlanReview'}
                    icon={<CloseCircleOutlined />}
                    loading={approvalMutation.isPending}
                    data-testid="workflow-reject-btn"
                    onClick={() => approvalMutation.mutate(false)}
                  >
                    {effectivePendingApproval.kind === 'MagenticPlanReview'
                      ? t('agents.workflowsActionRevisePlan')
                      : t('agents.workflowsRunRejectBtn')}
                  </Button>
                </Space>
              </Space>
            </Card>
          ) : null}

          <WorkflowGraphCanvas
            pattern={runDetail.patternSnapshot}
            graph={runDetail.graphSnapshot}
            stages={mergedStages}
            selectedNodeId={activeStage?.nodeId ?? null}
            onSelectNode={setSelectedNodeId}
            mermaidSource={liveMermaid ?? runDetail.mermaidGraph}
          />

          {hasLedgersContent && mergedLedgers ? (
            <Card
              size="small"
              data-testid="workflow-ledgers-card"
              title={
                <Space>
                  <span>{t('agents.workflowsLedgersTitle')}</span>
                  {mergedLedgers.planRevisionCount > 0 ? (
                    <Tag color="purple">
                      {t('agents.workflowsPlanRevisionsBadge', { count: mergedLedgers.planRevisionCount })}
                    </Tag>
                  ) : null}
                </Space>
              }
            >
              <Tabs
                size="small"
                items={[
                  ...(mergedLedgers.taskLedgerMarkdown
                    ? [
                        {
                          key: 'task',
                          label: t('agents.workflowsTaskLedgerTab'),
                          children: (
                            <div style={{ maxHeight: 260, overflowY: 'auto' }}>
                              <AgentMarkdownViewer content={mergedLedgers.taskLedgerMarkdown} />
                            </div>
                          ),
                        },
                      ]
                    : []),
                  ...(mergedLedgers.progressEntries && mergedLedgers.progressEntries.length > 0
                    ? [
                        {
                          key: 'progress',
                          label: `${t('agents.workflowsProgressLedgerTab')} (${mergedLedgers.progressEntries.length})`,
                          children: (
                            <Timeline
                              items={mergedLedgers.progressEntries.map((entry, idx) => ({
                                key: `prog-${entry.round}-${idx}`,
                                color: entry.isRequestSatisfied
                                  ? 'green'
                                  : entry.isInLoop || !entry.isProgressBeingMade
                                    ? 'orange'
                                    : 'blue',
                                children: (
                                  <Space orientation="vertical" size={2} style={{ width: '100%' }}>
                                    <Space wrap size={6}>
                                      <Typography.Text strong style={{ fontSize: 12.5 }}>
                                        {t('agents.workflowsProgressRound', {
                                          round: entry.round,
                                          speaker: entry.nextSpeaker || '-',
                                        })}
                                      </Typography.Text>
                                      {entry.isRequestSatisfied ? (
                                        <Tag color="success">{t('agents.workflowsProgressSatisfiedTag')}</Tag>
                                      ) : entry.isInLoop || !entry.isProgressBeingMade ? (
                                        <Tag color="warning">{t('agents.workflowsProgressStalledTag')}</Tag>
                                      ) : (
                                        <Tag color="processing">{t('agents.workflowsProgressAdvancingTag')}</Tag>
                                      )}
                                    </Space>
                                    {entry.instructionOrQuestion ? (
                                      <Typography.Text type="secondary" style={{ fontSize: 12 }}>
                                        {entry.instructionOrQuestion}
                                      </Typography.Text>
                                    ) : null}
                                  </Space>
                                ),
                              }))}
                            />
                          ),
                        },
                      ]
                    : []),
                  ...(mergedLedgers.criticReviews && mergedLedgers.criticReviews.length > 0
                    ? [
                        {
                          key: 'critic',
                          label: `${t('agents.workflowsCriticReviewsTab')} (${mergedLedgers.criticReviews.length})`,
                          children: (
                            <Timeline
                              items={mergedLedgers.criticReviews.map((review, idx) => ({
                                key: `critic-${review.iteration}-${idx}`,
                                color: review.approved ? 'green' : 'orange',
                                children: (
                                  <Space orientation="vertical" size={2} style={{ width: '100%' }}>
                                    <Space wrap size={6}>
                                      <Typography.Text strong style={{ fontSize: 12.5 }}>
                                        {t('agents.workflowsCriticIterTitle', {
                                          iteration: review.iteration,
                                          score: review.score,
                                        })}
                                      </Typography.Text>
                                      <Tag color={review.approved ? 'success' : 'warning'}>
                                        {review.approved
                                          ? t('agents.workflowsCriticApprovedTag')
                                          : t('agents.workflowsCriticRejectedTag')}
                                      </Tag>
                                    </Space>
                                    {review.feedback ? (
                                      <Typography.Text type="secondary" style={{ fontSize: 12 }}>
                                        {review.feedback}
                                      </Typography.Text>
                                    ) : null}
                                  </Space>
                                ),
                              }))}
                            />
                          ),
                        },
                      ]
                    : []),
                ]}
              />
            </Card>
          ) : null}

          {activeStage ? (
            <Card
              size="small"
              title={
                <Space wrap>
                  <span>{t('agents.workflowsRunStageOutputTitle')}</span>
                  <Tag>{activeStage.displayName}</Tag>
                  <Tag color={runStatusColor(activeStage.status)}>{statusLabel(activeStage.status)}</Tag>
                </Space>
              }
              extra={
                mergedStages.length > 1 ? (
                  <Segmented
                    size="small"
                    value={activeStage.nodeId}
                    options={mergedStages.map((s) => ({
                      label: s.displayName,
                      value: s.nodeId,
                    }))}
                    onChange={(val) => setSelectedNodeId(String(val))}
                  />
                ) : null
              }
            >
              {activeStage.fullOutput || activeStage.outputPreview ? (
                <div style={{ maxHeight: 300, overflowY: 'auto' }}>
                  <AgentMarkdownViewer
                    content={activeStage.fullOutput || activeStage.outputPreview || ''}
                  />
                </div>
              ) : (
                <Typography.Text type="secondary">
                  {statusLabel(activeStage.status)}
                </Typography.Text>
              )}
            </Card>
          ) : null}

          {runDetail.finalOutputMarkdown ? (
            <Card
              size="small"
              title={t('agents.workflowsRunFinalOutputTitle')}
              extra={
                <Button
                  size="small"
                  type="text"
                  icon={copiedFinal ? <CheckOutlined /> : <CopyOutlined />}
                  onClick={() => {
                    if (!runDetail.finalOutputMarkdown || !navigator.clipboard) return;
                    void navigator.clipboard.writeText(runDetail.finalOutputMarkdown).then(() => {
                      setCopiedFinal(true);
                      window.setTimeout(() => setCopiedFinal(false), 1800);
                    });
                  }}
                >
                  {copiedFinal ? t('agents.actionCopied') : t('agents.workflowsCopyFinalReport')}
                </Button>
              }
            >
              <div style={{ maxHeight: 360, overflowY: 'auto' }}>
                <AgentMarkdownViewer content={runDetail.finalOutputMarkdown} />
              </div>
            </Card>
          ) : null}

          <Divider style={{ margin: '6px 0' }} />

          <div>
            <Space style={{ marginBottom: 10 }}>
              <HistoryOutlined />
              <Typography.Text strong>{t('agents.workflowsRunCheckpointsTitle')}</Typography.Text>
              <Tag>{mergedCheckpoints.length}</Tag>
            </Space>
            {mergedCheckpoints.length === 0 ? (
              <Empty image={Empty.PRESENTED_IMAGE_SIMPLE} description={t('agents.workflowsRunCheckpointsEmpty')} />
            ) : (
              <Timeline
                items={mergedCheckpoints.map((cp) => ({
                  key: cp.checkpointId,
                  color: cp.checkpointId === runDetail.latestCheckpointId ? 'blue' : 'gray',
                  children: (
                    <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', gap: 8 }}>
                      <div>
                        <Typography.Text strong style={{ fontSize: 12.5 }}>
                          {t('agents.workflowsCheckpointStepLabel', { step: cp.stepIndex })}
                        </Typography.Text>
                        {cp.executorId ? (
                          <Tag style={{ marginLeft: 8, fontSize: 11 }}>{cp.executorId}</Tag>
                        ) : null}
                        <Typography.Text
                          type="secondary"
                          code
                          style={{ marginLeft: 6, fontSize: 11 }}
                        >
                          {cp.checkpointId.slice(0, 12)}
                        </Typography.Text>
                        <Typography.Text type="secondary" style={{ marginLeft: 8, fontSize: 11.5 }}>
                          {formatDateTime(cp.createdAtUtc)}
                        </Typography.Text>
                      </div>
                      {!isRunning ? (
                        <Popconfirm
                          title={t('agents.workflowsRunResumeCheckpointConfirm')}
                          onConfirm={() => resumeCheckpointMutation.mutate(cp.checkpointId)}
                        >
                          <Button
                            size="small"
                            type="link"
                            loading={resumeCheckpointMutation.isPending}
                            data-testid={`workflow-resume-cp-${cp.checkpointId}`}
                          >
                            {t('agents.workflowsRunResumeCheckpointBtn')}
                          </Button>
                        </Popconfirm>
                      ) : null}
                    </div>
                  ),
                }))}
              />
            )}
          </div>
        </Space>
      ) : (
        <Empty />
      )}
    </Drawer>
  );
};
