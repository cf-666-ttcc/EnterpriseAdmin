import { useState } from 'react';
import { useMutation, useQuery } from '@tanstack/react-query';
import { Alert, Button, Dropdown, Modal, Space, Table, Typography, Upload } from 'antd';
import { DownloadOutlined, UploadOutlined } from '@ant-design/icons';
import { Link } from 'react-router-dom';
import { useDisplayFormat } from '@/app/UserPreferencesContext';
import { downloadProtectedFile } from '@/api/client';
import { filesApi } from '@/features/files/api';
import { jobsApi } from '@/features/jobs/api';
import { jobsKeys } from '@/features/jobs/queryKeys';
import { formatApiErrorDescription } from '@/shared/formErrors';
import { useI18n } from '@/shared/i18n';
import { organizationApi } from './api';
import { positionsKeys } from './queryKeys';
import type { PositionListParams } from './types';

interface Props {
  canImport: boolean;
  canExport: boolean;
  filter: PositionListParams;
  current: string[];
  selected: string[];
  refresh: () => void;
}

export function PositionTransfers({ canImport, canExport, filter, current, selected, refresh }: Props) {
  const { formatDateTime, displayConfig } = useDisplayFormat();
  const { t } = useI18n();
  const [open, setOpen] = useState(false);
  const preview = useMutation({
    mutationFn: async (file: File) => {
      const { id } = await filesApi.upload(file, 'positions-csv');
      return organizationApi.previewPositions(id);
    },
  });
  const result = preview.data;
  const task = useMutation({
    mutationFn: organizationApi.enqueuePositionTask,
    onSuccess: () => setOpen(true),
  });
  const jobId = task.data?.jobId;
  const job = useQuery({
    queryKey: jobsKeys.detail(jobId),
    queryFn: ({ signal }) => jobsApi.get(jobId!, signal),
    enabled: !!jobId,
    refetchInterval: ({ state }) => state.error || ['Failed', 'Succeeded'].includes(state.data?.status ?? '') ? false : 1000,
  });
  const batch = useQuery({
    queryKey: positionsKeys.batch(result?.id),
    queryFn: ({ signal }) => organizationApi.getPositionBatch(result!.id, signal),
    enabled: !!result && job.data?.jobType === 'positions.import' && ['Failed', 'Succeeded'].includes(job.data.status),
  });
  const close = () => {
    if (job.data?.jobType === 'positions.import') refresh();
    setOpen(false);
    preview.reset();
    task.reset();
  };
  return (
    <Space wrap>
      {canImport && (
        <Button icon={<UploadOutlined />} onClick={() => { task.reset(); setOpen(true); }}>
          {t('organization.importCsv')}
        </Button>
      )}
      {canExport && (
        <Dropdown
          trigger={['click']}
          menu={{
            items: [
              { key: 'page', label: t('organization.exportPage', { count: current.length }), disabled: !current.length },
              { key: 'selected', label: t('organization.exportSelected', { count: selected.length }), disabled: !selected.length },
              { key: 'all', label: t('organization.exportAll') },
            ],
            onClick: ({ key }) => {
              if (key !== 'page' && key !== 'selected' && key !== 'all') {
                throw new Error(t('organization.exportUnknownMode'));
              }
              const mode = key;
              const { keyword, departmentId, isActive, category, createdFromUtc, createdToUtc, sortBy, sortDir } = filter;
              task.mutate({
                action: 'export',
                filter: {
                  keyword,
                  departmentId,
                  isActive,
                  category,
                  createdFromUtc,
                  createdToUtc,
                  timezone: displayConfig.timezone,
                  locale: displayConfig.locale,
                  sortBy,
                  sortDir,
                  mode,
                  ids: mode === 'page' ? current : mode === 'selected' ? selected : undefined,
                },
              });
            },
          }}
        >
          <Button icon={<DownloadOutlined />} loading={task.isPending}>
            {t('organization.exportCsv')}
          </Button>
        </Dropdown>
      )}
      {!open && task.error && <Alert type="error" title={formatApiErrorDescription(task.error)} />}
      <Modal
        open={open}
        title={jobId ? t('organization.transferTaskTitle') : t('organization.transferImportTitle')}
        width={680}
        onCancel={close}
        footer={null}
        maskClosable={false}
      >
        <Space orientation="vertical" size="middle" style={{ width: '100%' }}>
          {jobId ? (
            <>
              <Typography.Text copyable>{jobId}</Typography.Text>
              <Alert
                type={job.error || job.data?.status === 'Failed' ? 'error' : 'info'}
                title={
                  (job.error && formatApiErrorDescription(job.error)) ||
                  job.data?.errorMessage ||
                  (job.data?.status === 'Succeeded'
                    ? t('organization.transferSuccess')
                    : t('organization.transferRunning'))
                }
              />
              {batch.data && (
                <Typography.Text>
                  {t('organization.transferSummary', {
                    total: batch.data.valid + batch.data.invalid,
                    written: batch.data.written,
                  })}
                </Typography.Text>
              )}
              {batch.error && <Alert type="error" title={formatApiErrorDescription(batch.error)} />}
              <Space>
                {job.data?.canDownloadResult && (
                  <Button
                    type="primary"
                    icon={<DownloadOutlined />}
                    onClick={() => void downloadProtectedFile(jobsApi.getResultDownloadUrl(jobId), 'positions.csv')}
                  >
                    {t('organization.transferDownloadResult')}
                  </Button>
                )}
                <Link to="/jobs">{t('organization.transferGoJobs')}</Link>
              </Space>
            </>
          ) : (
            <>
              <Typography.Text type="secondary">{t('organization.transferLimitHint')}</Typography.Text>
              <Space wrap>
                <Button
                  icon={<DownloadOutlined />}
                  onClick={() => void downloadProtectedFile(organizationApi.positionTemplateUrl, 'positions-v1.csv')}
                >
                  {t('organization.transferDownloadTemplate')}
                </Button>
                <Upload
                  accept=".csv"
                  showUploadList={false}
                  disabled={preview.isPending || task.isPending}
                  beforeUpload={(file) => {
                    preview.mutate(file);
                    return false;
                  }}
                >
                  <Button loading={preview.isPending} icon={<UploadOutlined />}>
                    {t('organization.transferUploadPreview')}
                  </Button>
                </Upload>
              </Space>
              {preview.error && <Alert type="error" title={formatApiErrorDescription(preview.error)} />}
              {task.error && <Alert type="error" title={formatApiErrorDescription(task.error)} />}
              {result && (
                <>
                  <Alert
                    type={result.invalid ? 'warning' : 'success'}
                    title={t('organization.transferPreviewTitle', {
                      fileName: result.fileName,
                      valid: result.valid,
                      invalid: result.invalid,
                    })}
                    description={t('organization.transferPreviewExpires', {
                      time: formatDateTime(result.expiresAtUtc),
                    })}
                  />
                  {result.invalid > 0 && (
                    <Table
                      size="small"
                      dataSource={result.errors}
                      rowKey={(r) => [r.line, r.field, r.code].join('-')}
                      pagination={{ pageSize: 6 }}
                      columns={[
                        { title: t('organization.transferErrorLine'), dataIndex: 'line' },
                        { title: t('organization.transferErrorField'), dataIndex: 'field' },
                        { title: t('organization.transferErrorCode'), dataIndex: 'code' },
                        { title: t('organization.transferErrorSuggestion'), dataIndex: 'suggestion' },
                      ]}
                    />
                  )}
                  <Button
                    type="primary"
                    loading={task.isPending}
                    onClick={() =>
                      task.mutate({
                        action: result.invalid ? 'errors' : 'confirm',
                        preview: result,
                      })
                    }
                  >
                    {result.invalid
                      ? t('organization.transferGenerateErrors')
                      : t('organization.transferConfirmEnqueue')}
                  </Button>
                </>
              )}
            </>
          )}
        </Space>
      </Modal>
    </Space>
  );
}
