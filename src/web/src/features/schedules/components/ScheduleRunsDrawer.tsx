import React, { useMemo, useState } from 'react';
import { App as AntdApp, Button, Empty, Space, Table, Tag, Tooltip, Typography, type TableColumnsType } from 'antd';
import {
  CheckCircleOutlined,
  ClockCircleOutlined,
  CloseCircleOutlined,
  DownloadOutlined,
  MinusCircleOutlined,
  RedoOutlined,
  ReloadOutlined,
  SyncOutlined,
} from '@ant-design/icons';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useNavigate } from 'react-router-dom';
import { downloadProtectedFile } from '@/api/client';
import { useDisplayFormat } from '@/app/providers/UserPreferencesContext';
import { DetailDrawer } from '@/shared/components/EditDrawer';
import { formatDateTime as formatDateTimeWithOptions } from '@/shared/utils/format';
import { useI18n } from '@/shared/i18n';
import { schedulesApi } from '../api';
import { schedulesKeys } from '../api/queryKeys';
import type { JobScheduleDto, ScheduleRunDto, ScheduleRunStatus } from '../types';

export interface ScheduleRunsDrawerProps {
  schedule: JobScheduleDto | null;
  canRun: boolean;
  onClose: () => void;
}

const RUN_STATUS_STYLE: Record<ScheduleRunStatus, { color: string; icon: React.ReactNode }> = {
  Pending: { color: 'default', icon: <ClockCircleOutlined /> },
  Running: { color: 'processing', icon: <SyncOutlined spin /> },
  Succeeded: { color: 'success', icon: <CheckCircleOutlined /> },
  Failed: { color: 'error', icon: <CloseCircleOutlined /> },
  Skipped: { color: 'warning', icon: <MinusCircleOutlined /> },
  Expired: { color: 'default', icon: <MinusCircleOutlined /> },
};

export const ScheduleRunsDrawer: React.FC<ScheduleRunsDrawerProps> = ({
  schedule,
  canRun,
  onClose,
}) => {
  const { message } = AntdApp.useApp();
  const { t } = useI18n();
  const { formatDateTime, displayConfig } = useDisplayFormat();
  const navigate = useNavigate();
  const qc = useQueryClient();
  const [page, setPage] = useState(1);
  const [pageSize, setPageSize] = useState(20);
  const [downloadingRunId, setDownloadingRunId] = useState<string | null>(null);

  const query = useQuery({
    queryKey: schedulesKeys.runs(schedule?.id ?? null, page, pageSize),
    queryFn: ({ signal }) => schedulesApi.listRuns(schedule!.id, page, pageSize, signal),
    enabled: Boolean(schedule?.id),
    refetchInterval: (q) => {
      const active = q.state.data?.items.some(
        (r) => r.status === 'Pending' || r.status === 'Running',
      );
      return active ? 5_000 : false;
    },
  });

  const retryMutation = useMutation({
    mutationFn: (runId: string) => schedulesApi.retryRun(schedule!.id, runId),
    onSuccess: async () => {
      message.success(t('schedules.msgRetried'));
      await qc.invalidateQueries({ queryKey: schedulesKeys.all });
    },
  });

  const handleDownload = async (run: ScheduleRunDto) => {
    if (!run.jobId || !run.canDownloadResult) return;
    setDownloadingRunId(run.id);
    try {
      await downloadProtectedFile(
        schedulesApi.getJobResultDownloadUrl(run.jobId),
        `schedule-run-${run.id.slice(0, 8)}.csv`,
      );
    } catch {
      // Global API client callbacks surface structured ProblemDetails errors
    } finally {
      setDownloadingRunId(null);
    }
  };

  const formatSkipOrError = (run: ScheduleRunDto): string | null => {
    if (run.skipReason) {
      const key = `schedules.skipReason.${run.skipReason}`;
      const translated = t(key);
      const label = translated !== key ? translated : run.skipReason;
      return run.errorMessage ? `${label} (${run.errorMessage})` : label;
    }
    return run.errorMessage || null;
  };

  const columns = useMemo<TableColumnsType<ScheduleRunDto>>(
    () => [
      {
        title: t('schedules.runsColTrigger'),
        dataIndex: 'triggerType',
        key: 'triggerType',
        width: 105,
        render: (val: ScheduleRunDto['triggerType']) => (
          <Tag>{t(`schedules.trigger.${val}`)}</Tag>
        ),
      },
      {
        title: t('schedules.runsColScheduledAt'),
        dataIndex: 'scheduledAtUtc',
        key: 'scheduledAtUtc',
        width: 210,
        render: (val: string | null | undefined) => {
          if (!val) return '-';
          const scheduleTz = schedule?.timezone;
          const inScheduleTz = scheduleTz
            ? formatDateTimeWithOptions(val, undefined, {
                timezone: scheduleTz,
                dateFormat: displayConfig.dateFormat,
              })
            : null;
          const inDisplayTz = formatDateTime(val);
          return (
            <Space orientation="vertical" size={0}>
              <span>{inDisplayTz}</span>
              {inScheduleTz && scheduleTz && scheduleTz !== displayConfig.timezone && (
                <Typography.Text type="secondary" style={{ fontSize: 12 }}>
                  {scheduleTz}: {inScheduleTz}
                </Typography.Text>
              )}
            </Space>
          );
        },
      },
      {
        title: t('schedules.runsColStatus'),
        dataIndex: 'status',
        key: 'status',
        width: 110,
        render: (status: ScheduleRunStatus) => {
          const style = RUN_STATUS_STYLE[status] ?? { color: 'default', icon: null };
          return (
            <Tag color={style.color} icon={style.icon} data-testid={`schedule-run-status-${status}`}>
              {t(`schedules.runStatus.${status}`)}
            </Tag>
          );
        },
      },
      {
        title: t('schedules.runsColStartedAt'),
        dataIndex: 'startedAtUtc',
        key: 'startedAtUtc',
        width: 165,
        render: (val: string | null | undefined) => formatDateTime(val),
      },
      {
        title: t('schedules.runsColFinishedAt'),
        dataIndex: 'finishedAtUtc',
        key: 'finishedAtUtc',
        width: 165,
        render: (val: string | null | undefined) => formatDateTime(val),
      },
      {
        title: t('schedules.runsColAttempts'),
        dataIndex: 'attempts',
        key: 'attempts',
        width: 85,
      },
      {
        title: t('schedules.runsColDetail'),
        key: 'detail',
        width: 220,
        ellipsis: true,
        render: (_, run) => {
          const detail = formatSkipOrError(run);
          if (!detail) return '-';
          return (
            <Tooltip title={detail}>
              <Typography.Text type={run.status === 'Failed' ? 'danger' : 'secondary'}>
                {detail}
              </Typography.Text>
            </Tooltip>
          );
        },
      },
      {
        title: t('schedules.runsColJob'),
        dataIndex: 'jobId',
        key: 'jobId',
        width: 125,
        render: (jobId: string | null | undefined) =>
          jobId ? (
            <Button
              type="link"
              size="small"
              style={{ padding: 0 }}
              onClick={() => {
                onClose();
                navigate(`/jobs?jobId=${encodeURIComponent(jobId)}`);
              }}
            >
              {jobId.slice(0, 8)}
            </Button>
          ) : (
            '-'
          ),
      },
      {
        title: t('common.actions'),
        key: 'actions',
        width: 160,
        fixed: 'right',
        render: (_, run) => (
          <Space size={4}>
            {/* Strictly gated by backend-computed canDownloadResult; schedules.read alone must never allow downloads */}
            {run.canDownloadResult && run.jobId && (
              <Button
                type="link"
                size="small"
                icon={<DownloadOutlined />}
                data-testid={`schedule-run-download-${run.id}`}
                loading={downloadingRunId === run.id}
                onClick={() => void handleDownload(run)}
              >
                {t('schedules.runsDownloadResult')}
              </Button>
            )}
            {canRun && run.canRetry && (
              <Button
                type="link"
                size="small"
                icon={<RedoOutlined />}
                data-testid={`schedule-run-retry-${run.id}`}
                loading={retryMutation.isPending && retryMutation.variables === run.id}
                onClick={() => retryMutation.mutate(run.id)}
              >
                {t('schedules.runsRetry')}
              </Button>
            )}
          </Space>
        ),
      },
    ],
    // eslint-disable-next-line react-hooks/exhaustive-deps
    [canRun, displayConfig.dateFormat, displayConfig.timezone, downloadingRunId, formatDateTime, navigate, onClose, retryMutation, schedule?.timezone, t],
  );

  return (
    <DetailDrawer
      open={Boolean(schedule)}
      title={t('schedules.runsTitle', { name: schedule?.name ?? '' })}
      width={980}
      loading={query.isLoading}
      error={query.error}
      onRetry={() => void query.refetch()}
      onClose={onClose}
      extra={
        <Button
          size="small"
          icon={<ReloadOutlined />}
          loading={query.isFetching}
          onClick={() => void query.refetch()}
        >
          {t('common.refresh')}
        </Button>
      }
    >
      <div data-testid="schedule-runs-drawer">
        <Table<ScheduleRunDto>
          rowKey="id"
          size="small"
          columns={columns}
          dataSource={query.data?.items ?? []}
          loading={query.isFetching}
          scroll={{ x: 1120 }}
          locale={{ emptyText: <Empty description={t('schedules.runsEmpty')} /> }}
          pagination={{
            current: page,
            pageSize,
            total: query.data?.total ?? 0,
            showSizeChanger: true,
            showTotal: (total) => t('schedules.runsTotal', { total }),
            onChange: (p, ps) => {
              setPage(p);
              setPageSize(ps);
            },
          }}
        />
      </div>
    </DetailDrawer>
  );
};
