import React, { useEffect, useRef, useState } from 'react';
import { PageContainer } from '@ant-design/pro-components/layout';
import {
  Alert,
  App as AntdApp,
  Button,
  Card,
  Drawer,
  Empty,
  Skeleton,
  Space,
  Steps,
  Table,
  Tag,
  Typography,
} from 'antd';
import type { ColumnsType } from 'antd/es/table';
import {
  CheckOutlined,
  CopyOutlined,
  EyeOutlined,
  FileTextOutlined,
  ReloadOutlined,
  ThunderboltOutlined,
} from '@ant-design/icons';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useSearchParams } from 'react-router-dom';
import { ApiError } from '@/api/client';
import { useAuth } from '@/app/providers/AuthContext';
import { useDisplayFormat } from '@/app/providers/UserPreferencesContext';
import { useI18n } from '@/shared/i18n';
import { agentsApi } from '../api';
import { agentsKeys } from '../api/queryKeys';
import { AgentMarkdownViewer } from '../components/AgentMarkdownViewer';
import type { AgentOpsDigestSummaryDto } from '../types';

function statusTagColor(status: string): string {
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

export const AgentDigestsPage: React.FC = () => {
  const { message } = AntdApp.useApp();
  const { t } = useI18n();
  const { hasPermission } = useAuth();
  const { formatDateTime } = useDisplayFormat();
  const qc = useQueryClient();
  const [searchParams, setSearchParams] = useSearchParams();

  const canManage = hasPermission('agents.manage');
  const queryDigestId = searchParams.get('digestId')?.trim() || null;
  const [selectedDigestId, setSelectedDigestId] = useState<string | null>(() => queryDigestId);
  const [consumedDigestId, setConsumedDigestId] = useState<string | null>(() => queryDigestId);
  const [copiedReport, setCopiedReport] = useState(false);

  if (queryDigestId && queryDigestId !== consumedDigestId) {
    setConsumedDigestId(queryDigestId);
    setSelectedDigestId(queryDigestId);
  }

  useEffect(() => {
    if (!queryDigestId) return;
    const next = new URLSearchParams(searchParams);
    next.delete('digestId');
    setSearchParams(next, { replace: true });
  }, [queryDigestId, searchParams, setSearchParams]);

  const digestsQuery = useQuery({
    queryKey: agentsKeys.digests,
    queryFn: ({ signal }) => agentsApi.listDigests(30, signal),
    refetchInterval: (query) => {
      const hasInFlight = (query.state.data ?? []).some(
        (item) => item.status === 'Pending' || item.status === 'Running',
      );
      return hasInFlight ? 3000 : false;
    },
  });

  const detailQuery = useQuery({
    queryKey: agentsKeys.digestDetail(selectedDigestId ?? ''),
    queryFn: ({ signal }) => agentsApi.getDigestDetail(selectedDigestId!, signal),
    enabled: Boolean(selectedDigestId),
  });

  const lastErrorRef = useRef<unknown>(null);
  useEffect(() => {
    const queryError = digestsQuery.error ?? detailQuery.error;
    if (!queryError || lastErrorRef.current === queryError) return;
    lastErrorRef.current = queryError;
    message.error(
      queryError instanceof ApiError ? queryError.localizedMessage : t('agents.loadError'),
    );
  }, [detailQuery.error, digestsQuery.error, message, t]);

  const triggerMutation = useMutation({
    mutationFn: () => agentsApi.triggerDigest(),
    onSuccess: async (res) => {
      message.success(
        res.deduplicated
          ? t('agents.digestsTriggerDeduplicated')
          : t('agents.digestsTriggerSuccess'),
      );
      setSelectedDigestId(res.digestId);
      await qc.invalidateQueries({ queryKey: agentsKeys.digests });
    },
    onError: (err) => {
      message.error(err instanceof ApiError ? err.localizedMessage : t('agents.loadError'));
    },
  });

  const columns: ColumnsType<AgentOpsDigestSummaryDto> = [
    {
      title: t('agents.digestsColTitle'),
      dataIndex: 'title',
      key: 'title',
      render: (_, record) => (
        <Space orientation="vertical" size={2}>
          <Typography.Text strong>{record.title}</Typography.Text>
          <Space size={4} wrap>
            <Tag>{record.triggerSource}</Tag>
            {record.providerNameSnapshot && record.modelSnapshot && (
              <Typography.Text type="secondary" style={{ fontSize: 12 }}>
                {record.providerNameSnapshot} · {record.modelSnapshot}
              </Typography.Text>
            )}
          </Space>
        </Space>
      ),
    },
    {
      title: t('agents.providersColStatus'),
      dataIndex: 'status',
      key: 'status',
      width: 120,
      render: (status: string) => (
        <Tag color={statusTagColor(status)}>{t(`monitoring.aiDiagnosisStatus.${status}`)}</Tag>
      ),
    },
    {
      title: t('agents.digestsColTokens'),
      key: 'tokens',
      width: 180,
      render: (_, record) =>
        record.inputTokens !== null || record.outputTokens !== null ? (
          <Typography.Text>
            {t('agents.tokenUsage', {
              input: record.inputTokens ?? 0,
              output: record.outputTokens ?? 0,
            })}
          </Typography.Text>
        ) : (
          <Typography.Text type="secondary">—</Typography.Text>
        ),
    },
    {
      title: t('agents.digestsColCreatedAt'),
      dataIndex: 'createdAtUtc',
      key: 'createdAtUtc',
      width: 180,
      render: (value: string) => formatDateTime(value),
    },
    {
      title: t('agents.providersColActions'),
      key: 'actions',
      width: 120,
      render: (_, record) => (
        <Button
          size="small"
          icon={<EyeOutlined />}
          data-testid={`digest-view-btn-${record.id}`}
          onClick={() => setSelectedDigestId(record.id)}
        >
          {t('agents.digestsActionView')}
        </Button>
      ),
    },
  ];

  const detail = detailQuery.data;

  return (
    <PageContainer
      title={t('agents.digestsTitle')}
      subTitle={t('agents.digestsSubtitle')}
      extra={[
        <Button
          key="refresh"
          icon={<ReloadOutlined />}
          onClick={() => {
            void qc.invalidateQueries({ queryKey: agentsKeys.digests });
          }}
        >
          {t('agents.actionRefresh')}
        </Button>,
        canManage ? (
          <Button
            key="trigger"
            type="primary"
            icon={<ThunderboltOutlined />}
            data-testid="digest-trigger-btn"
            loading={triggerMutation.isPending}
            onClick={() => triggerMutation.mutate()}
          >
            {t('agents.digestsActionTrigger')}
          </Button>
        ) : null,
      ].filter(Boolean)}
    >
      <Space orientation="vertical" size="middle" style={{ width: '100%' }}>
        <Alert
          type="info"
          showIcon
          icon={<FileTextOutlined />}
          title={t('agents.digestsPolicyBanner')}
        />

        <Card size="small">
          <Table<AgentOpsDigestSummaryDto>
            rowKey="id"
            loading={digestsQuery.isLoading}
            columns={columns}
            dataSource={digestsQuery.data ?? []}
            pagination={{ pageSize: 15, hideOnSinglePage: true }}
            locale={{ emptyText: <Empty description={t('agents.digestsEmpty')} /> }}
            scroll={{ x: 860 }}
          />
        </Card>
      </Space>

      <Drawer
        title={detail?.title ?? t('agents.digestsDetailTitle')}
        open={Boolean(selectedDigestId)}
        onClose={() => setSelectedDigestId(null)}
        size={760}
      >
        {detailQuery.isLoading ? (
          <Skeleton active paragraph={{ rows: 8 }} />
        ) : detailQuery.isError ? (
          <Empty description={t('agents.loadError')} />
        ) : detail ? (
          <Space orientation="vertical" size="middle" style={{ width: '100%' }}>
            <Space wrap size={6}>
              <Tag color={statusTagColor(detail.status)}>
                {t(`monitoring.aiDiagnosisStatus.${detail.status}`)}
              </Tag>
              <Tag>{detail.triggerSource}</Tag>
              {detail.durationMs !== null && (
                <Tag>{t('agents.toolDurationMs', { ms: detail.durationMs })}</Tag>
              )}
              {detail.providerNameSnapshot && detail.modelSnapshot && (
                <Typography.Text type="secondary">
                  {detail.providerNameSnapshot} · {detail.modelSnapshot}
                </Typography.Text>
              )}
            </Space>

            {detail.status === 'Failed' && (
              <Alert
                type="error"
                showIcon
                title={detail.errorMessage ?? t('agents.digestsFailedHint')}
              />
            )}

            {detail.stages.length > 0 && (
              <Card size="small" title={t('agents.digestsStagesTitle')}>
                <Steps
                  orientation="vertical"
                  size="small"
                  current={detail.stages.length}
                  items={detail.stages.map((stage) => ({
                    title: `${t(`agents.digestStage.${stage.stage}`)} (${stage.executorId})`,
                    content: t('agents.toolDurationMs', { ms: stage.durationMs }),
                    status: 'finish' as const,
                  }))}
                />
              </Card>
            )}

            {detail.reportMarkdown && (
              <Card
                size="small"
                title={t('agents.digestsReportTitle')}
                extra={
                  <Button
                    size="small"
                    type="text"
                    icon={copiedReport ? <CheckOutlined /> : <CopyOutlined />}
                    data-testid="digest-copy-report-btn"
                    onClick={() => {
                      if (!detail.reportMarkdown || !navigator.clipboard) return;
                      void navigator.clipboard.writeText(detail.reportMarkdown).then(() => {
                        setCopiedReport(true);
                        window.setTimeout(() => setCopiedReport(false), 1800);
                      });
                    }}
                  >
                    {copiedReport ? t('agents.actionCopied') : t('agents.digestsCopyReport')}
                  </Button>
                }
              >
                <AgentMarkdownViewer content={detail.reportMarkdown} />
              </Card>
            )}
          </Space>
        ) : null}
      </Drawer>
    </PageContainer>
  );
};

export default AgentDigestsPage;
