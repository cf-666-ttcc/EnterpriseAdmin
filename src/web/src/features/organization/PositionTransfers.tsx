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
  const { formatDateTime } = useDisplayFormat();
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
      {canImport && <Button icon={<UploadOutlined />} onClick={() => { task.reset(); setOpen(true); }}>导入 CSV</Button>}
      {canExport && <Dropdown trigger={['click']} menu={{
        items: [
          { key: 'page', label: '当前页（' + current.length + '）', disabled: !current.length },
          { key: 'selected', label: '已勾选（' + selected.length + '）', disabled: !selected.length },
          { key: 'all', label: '全部筛选结果' },
        ],
        onClick: ({ key }) => {
          if (key !== 'page' && key !== 'selected' && key !== 'all') throw new Error('未知导出方式');
          const mode = key;
          const { keyword, departmentId, isActive, sortBy, sortDir } = filter;
          task.mutate({
            action: 'export',
            filter: { keyword, departmentId, isActive, sortBy, sortDir, mode,
              ids: mode === 'page' ? current : mode === 'selected' ? selected : undefined },
          });
        },
      }}><Button icon={<DownloadOutlined />} loading={task.isPending}>导出 CSV</Button></Dropdown>}
      {!open && task.error && <Alert type="error" title={task.error.message} />}
      <Modal open={open} title={jobId ? '岗位处理任务' : '导入岗位 · CSV v1'} width={680}
        onCancel={close} footer={null} maskClosable={false}>
        <Space orientation="vertical" size="middle" style={{ width: '100%' }}>
          {jobId ? <>
            <Typography.Text copyable>{jobId}</Typography.Text>
            <Alert type={job.error || job.data?.status === 'Failed' ? 'error' : 'info'}
              title={job.error?.message || job.data?.errorMessage || (job.data?.status === 'Succeeded' ? '处理成功' : '任务处理中…')} />
            {batch.data && <Typography.Text>共 {batch.data.valid + batch.data.invalid} 行，已写入 {batch.data.written} 行</Typography.Text>}
            {batch.error && <Alert type="error" title={batch.error.message} />}
            <Space>
              {job.data?.canDownloadResult && <Button type="primary" icon={<DownloadOutlined />}
                onClick={() => void downloadProtectedFile(jobsApi.getResultDownloadUrl(jobId), 'positions.csv')}>下载结果</Button>}
              <Link to="/jobs">查看任务中心</Link>
            </Space>
          </> : <>
            <Typography.Text type="secondary">仅新增岗位，每批最多 1,000 行。排序留空时为 0。</Typography.Text>
            <Space wrap>
              <Button icon={<DownloadOutlined />} onClick={() => void downloadProtectedFile(
                organizationApi.positionTemplateUrl, 'positions-v1.csv')}>下载 v1 模板</Button>
              <Upload accept=".csv" showUploadList={false} disabled={preview.isPending || task.isPending}
                beforeUpload={file => { preview.mutate(file); return false; }}>
                <Button loading={preview.isPending} icon={<UploadOutlined />}>上传并预检</Button>
              </Upload>
            </Space>
            {preview.error && <Alert type="error" title={preview.error.message} />}
            {task.error && <Alert type="error" title={task.error.message} />}
            {result && <>
              <Alert type={result.invalid ? 'warning' : 'success'}
                title={result.fileName + ' · 有效 ' + result.valid + ' 行，错误 ' + result.invalid + ' 行，已写入 0 行'}
                description={'预览有效至 ' + formatDateTime(result.expiresAtUtc)} />
              {result.invalid > 0 && <Table size="small" dataSource={result.errors}
                rowKey={r => [r.line, r.field, r.code].join('-')} pagination={{ pageSize: 6 }} columns={[
                  { title: '原始行', dataIndex: 'line' }, { title: '列', dataIndex: 'field' },
                  { title: '错误码', dataIndex: 'code' }, { title: '修正建议', dataIndex: 'suggestion' },
                ]} />}
              <Button type="primary" loading={task.isPending} onClick={() => task.mutate({
                action: result.invalid ? 'errors' : 'confirm', preview: result,
              })}>{result.invalid ? '生成错误报告' : '确认入队'}</Button>
            </>}
          </>}
        </Space>
      </Modal>
    </Space>
  );
}
