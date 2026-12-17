import React from 'react';
import { ProCard } from '@ant-design/pro-components/card';
import { Alert, Button, Empty, Skeleton, Space, Tag, Typography } from 'antd';
import {
  CheckCircleOutlined,
  ClockCircleOutlined,
  CloseCircleOutlined,
  ReloadOutlined,
  ScheduleOutlined,
  SyncOutlined,
} from '@ant-design/icons';
import { useQuery } from '@tanstack/react-query';
import { Link } from 'react-router-dom';
import { useAuth } from '@/app/AuthContext';
import { jobLabels } from '@/app/features';
import { useDisplayFormat } from '@/app/UserPreferencesContext';
import { formatApiErrorDescription } from '@/shared/formErrors';
import { useI18n } from '@/shared/i18n';
import { jobsApi } from './api';
import { jobsKeys } from './queryKeys';
import type { JobStatus } from './types';

const STATUS_STYLE: Record<JobStatus, { color: string; icon: React.ReactNode }> = {
  Pending: { color: 'default', icon: <ClockCircleOutlined /> },
  Running: { color: 'processing', icon: <SyncOutlined spin /> },
  Succeeded: { color: 'success', icon: <CheckCircleOutlined /> },
  Failed: { color: 'error', icon: <CloseCircleOutlined /> },
};

export const RecentJobsCard: React.FC = () => {
  const { t } = useI18n();
  const { isModuleEnabled } = useAuth();
  const { formatDateTime } = useDisplayFormat();
  const enabled = isModuleEnabled('jobs');

  const query = useQuery({
    queryKey: jobsKeys.recentCard,
    queryFn: ({ signal }) => jobsApi.listRecent(5, signal),
    enabled,
    retry: false,
  });

  if (!enabled) return null;

  const items = query.data?.items ?? [];

  const resolveJobLabel = (jobType: string) => {
    const key = `jobs.label.${jobType}`;
    const translated = t(key);
    if (translated !== key) return translated;
    return jobLabels.get(jobType) ?? jobType;
  };

  return (
    <ProCard
      data-testid="dashboard-card-recent-jobs"
      title={
        <Space size={6}>
          <ScheduleOutlined />
          <span>{t('jobs.cardRecentTitle')}</span>
        </Space>
      }
      extra={
        <Space size={4}>
          <Button
            type="text"
            size="small"
            aria-label={t('common.refresh')}
            icon={<ReloadOutlined />}
            loading={query.isFetching}
            onClick={() => void query.refetch()}
          />
          <Link to="/jobs">{t('common.viewAll')}</Link>
        </Space>
      }
    >
      {query.isLoading ? (
        <Skeleton active paragraph={{ rows: 3 }} />
      ) : query.isError ? (
        <Alert
          type="error"
          showIcon
          data-testid="dashboard-card-recent-jobs-error"
          title={t('jobs.cardRecentError')}
          description={formatApiErrorDescription(query.error)}
          action={
            <Button
              size="small"
              data-testid="dashboard-card-recent-jobs-retry"
              onClick={() => void query.refetch()}
            >
              {t('common.retry')}
            </Button>
          }
        />
      ) : items.length === 0 ? (
        <Empty image={Empty.PRESENTED_IMAGE_SIMPLE} description={t('jobs.cardRecentEmpty')} />
      ) : (
        <Space orientation="vertical" size={8} style={{ width: '100%' }}>
          {items.map((job) => {
            const style = STATUS_STYLE[job.status] ?? { color: 'default', icon: null };
            return (
              <div
                key={job.id}
                style={{
                  display: 'flex',
                  justifyContent: 'space-between',
                  alignItems: 'center',
                  gap: 8,
                }}
              >
                <Space size={6} style={{ minWidth: 0 }}>
                  <Tag color={style.color} icon={style.icon}>
                    {t(`jobs.status.${job.status}`)}
                  </Tag>
                  <Link
                    to={`/jobs?jobId=${encodeURIComponent(job.id)}`}
                    style={{ overflow: 'hidden', textOverflow: 'ellipsis', whiteSpace: 'nowrap' }}
                  >
                    {resolveJobLabel(job.jobType)}
                  </Link>
                </Space>
                <Typography.Text type="secondary" style={{ fontSize: 12, flexShrink: 0 }}>
                  {formatDateTime(job.createdAtUtc)}
                </Typography.Text>
              </div>
            );
          })}
        </Space>
      )}
    </ProCard>
  );
};

export default RecentJobsCard;
