import React, { useCallback, useEffect, useMemo, useState } from 'react';
import { PageContainer } from '@ant-design/pro-components/layout';
import {
  Alert,
  App as AntdApp,
  Button,
  Card,
  Col,
  DatePicker,
  Descriptions,
  Form,
  Input,
  InputNumber,
  Modal,
  Popconfirm,
  Row,
  Select,
  Space,
  Statistic,
  Tag,
  Typography,
  type TableColumnsType,
} from 'antd';
import {
  DeleteOutlined,
  DownloadOutlined,
  EyeOutlined,
  InfoCircleOutlined,
  RollbackOutlined,
  UploadOutlined,
} from '@ant-design/icons';
import dayjs, { type Dayjs } from 'dayjs';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useSearchParams } from 'react-router-dom';
import { downloadProtectedFile } from '@/api/client';
import { useAuth } from '@/app/AuthContext';
import { useDisplayFormat } from '@/app/UserPreferencesContext';
import { AdminTable } from '@/shared/components/AdminTable';
import { DetailDrawer } from '@/shared/components/EditDrawer';
import { FilePreview, FileUpload } from '@/shared/components/FileComponents';
import { SearchForm } from '@/shared/components/SearchForm';
import { formatFileSize } from '@/shared/format';
import { filesApi } from './api';
import { filesKeys } from './queryKeys';
import type { FileListItemDto } from './types';

interface FileSearchValues {
  keyword?: string;
  purpose?: string;
  status?: string;
  contentType?: string;
  minSizeKb?: number;
  maxSizeKb?: number;
  dateRange?: [Dayjs, Dayjs];
}

const STATUS_META: Record<string, { color: string; label: string }> = {
  Active: { color: 'success', label: '有效' },
  Deleted: { color: 'warning', label: '回收站' },
  Expired: { color: 'default', label: '已清理' },
  Missing: { color: 'error', label: '内容缺失' },
};

export const FilesPage: React.FC = () => {
  const { message } = AntdApp.useApp();
  const { hasPermission } = useAuth();
  const { formatDateTime, toUtcDateRange } = useDisplayFormat();
  const canManageStats = hasPermission('files.manage');
  const qc = useQueryClient();
  const [searchParams, setSearchParams] = useSearchParams();

  const rawPage = Number(searchParams.get('page') ?? '1');
  const rawPageSize = Number(searchParams.get('pageSize') ?? '20');
  const page = Number.isFinite(rawPage) ? Math.max(1, Math.trunc(rawPage)) : 1;
  const pageSize = Number.isFinite(rawPageSize) ? Math.min(100, Math.max(10, Math.trunc(rawPageSize))) : 20;
  const keyword = searchParams.get('keyword') ?? '';
  const purpose = searchParams.get('purpose') ?? undefined;
  const status = searchParams.get('status') ?? undefined;
  const contentType = searchParams.get('contentType') ?? undefined;
  const startDate = searchParams.get('startDate') ?? undefined;
  const endDate = searchParams.get('endDate') ?? undefined;
  const rawMinKb = searchParams.get('minSizeKb');
  const rawMaxKb = searchParams.get('maxSizeKb');
  const minSizeKb = rawMinKb !== null && rawMinKb !== '' && Number.isFinite(Number(rawMinKb)) && Number(rawMinKb) >= 0 ? Number(rawMinKb) : undefined;
  const maxSizeKb = rawMaxKb !== null && rawMaxKb !== '' && Number.isFinite(Number(rawMaxKb)) && Number(rawMaxKb) >= 0 ? Number(rawMaxKb) : undefined;

  const [searchForm] = Form.useForm<FileSearchValues>();
  const [uploadOpen, setUploadOpen] = useState(false);
  const [uploadPurpose, setUploadPurpose] = useState('general');
  const [previewFile, setPreviewFile] = useState<FileListItemDto | null>(null);
  const [detailFile, setDetailFile] = useState<FileListItemDto | null>(null);
  const [downloadingId, setDownloadingId] = useState<string | null>(null);

  useEffect(() => {
    const startD = startDate ? dayjs(startDate) : null;
    const endD = endDate ? dayjs(endDate) : null;
    searchForm.setFieldsValue({
      keyword: keyword || undefined,
      purpose,
      status,
      contentType,
      minSizeKb,
      maxSizeKb,
      dateRange: startD && endD && startD.isValid() && endD.isValid() ? [startD, endD] : undefined,
    });
  }, [contentType, endDate, keyword, maxSizeKb, minSizeKb, purpose, searchForm, startDate, status]);

  const purposesQuery = useQuery({
    queryKey: filesKeys.purposes,
    queryFn: ({ signal }) => filesApi.getPurposes(signal),
    staleTime: 60_000,
  });

  const statsQuery = useQuery({
    queryKey: filesKeys.stats,
    queryFn: ({ signal }) => filesApi.getStats(signal),
    enabled: canManageStats,
  });

  const listParams = useMemo(() => {
    const { fromUtc, toUtc } = toUtcDateRange(startDate, endDate);
    return {
      page,
      pageSize,
      keyword: keyword || undefined,
      purpose,
      status,
      contentType,
      minSizeBytes: minSizeKb !== undefined ? Math.round(minSizeKb * 1024) : undefined,
      maxSizeBytes: maxSizeKb !== undefined ? Math.round(maxSizeKb * 1024) : undefined,
      fromUtc,
      toUtc,
    };
  }, [contentType, endDate, keyword, maxSizeKb, minSizeKb, page, pageSize, purpose, startDate, status, toUtcDateRange]);

  const listQuery = useQuery({
    queryKey: filesKeys.list(listParams),
    queryFn: ({ signal }) => filesApi.listMine(listParams, signal),
  });

  const updateUrl = useCallback(
    (next: {
      page?: number;
      pageSize?: number;
      keyword?: string;
      purpose?: string;
      status?: string;
      contentType?: string;
      minSizeKb?: number;
      maxSizeKb?: number;
      startDate?: string;
      endDate?: string;
    }) => {
      const params = new URLSearchParams();
      if (next.page && next.page > 1) params.set('page', String(next.page));
      if (next.pageSize && next.pageSize !== 20) params.set('pageSize', String(next.pageSize));
      if (next.keyword?.trim()) params.set('keyword', next.keyword.trim());
      if (next.purpose) params.set('purpose', next.purpose);
      if (next.status) params.set('status', next.status);
      if (next.contentType) params.set('contentType', next.contentType);
      if (next.minSizeKb !== undefined && Number.isFinite(next.minSizeKb)) params.set('minSizeKb', String(next.minSizeKb));
      if (next.maxSizeKb !== undefined && Number.isFinite(next.maxSizeKb)) params.set('maxSizeKb', String(next.maxSizeKb));
      if (next.startDate) params.set('startDate', next.startDate);
      if (next.endDate) params.set('endDate', next.endDate);
      setSearchParams(params);
    },
    [setSearchParams],
  );

  const deleteMutation = useMutation({
    mutationFn: (id: string) => filesApi.deleteMine(id),
    onSuccess: async () => {
      message.success('文件已移入回收站，保留期内可恢复');
      setDetailFile(null);
      await qc.invalidateQueries({ queryKey: filesKeys.all });
    },
  });

  const restoreMutation = useMutation({
    mutationFn: (id: string) => filesApi.restoreMine(id),
    onSuccess: async (restored) => {
      message.success('文件已从回收站恢复');
      setDetailFile((prev) => (prev?.id === restored.id ? restored : prev));
      await qc.invalidateQueries({ queryKey: filesKeys.all });
    },
    onError: () => {
      // Refresh list because backend transitions missing files from Deleted -> Missing on 409 FILE_CONTENT_MISSING
      void qc.invalidateQueries({ queryKey: filesKeys.all });
    },
  });

  const handleDownload = useCallback(async (record: FileListItemDto) => {
    setDownloadingId(record.id);
    try {
      await downloadProtectedFile(filesApi.downloadUrl(record.id), record.originalFileName);
    } catch {
      // Global feedback is handled inside downloadProtectedFile
    } finally {
      setDownloadingId((prev) => (prev === record.id ? null : prev));
    }
  }, []);

  const purposeLabels = useMemo(() => new Map(
    purposesQuery.data?.purposes.map(({ purpose, label }) => [purpose, label]),
  ), [purposesQuery.data]);

  const activePurposeSpec = useMemo(() => {
    const list = purposesQuery.data?.purposes ?? [];
    return list.find((p) => p.purpose === uploadPurpose) ?? list[0];
  }, [purposesQuery.data?.purposes, uploadPurpose]);

  const fileStorageEnabled = purposesQuery.data?.fileStorageEnabled ?? true;

  const columns = useMemo<TableColumnsType<FileListItemDto>>(
    () => [
      { title: '文件名', dataIndex: 'originalFileName', key: 'originalFileName', width: 220, ellipsis: true },
      {
        title: '用途',
        dataIndex: 'purpose',
        key: 'purpose',
        width: 110,
        render: (p: string) => <Tag>{purposeLabels.get(p) ?? p}</Tag>,
      },
      { title: '类型', dataIndex: 'contentType', key: 'contentType', width: 150, ellipsis: true },
      {
        title: '大小',
        dataIndex: 'sizeBytes',
        key: 'sizeBytes',
        width: 100,
        render: (bytes: number) => formatFileSize(bytes),
      },
      {
        title: '状态',
        dataIndex: 'status',
        key: 'status',
        width: 100,
        render: (s: string) => {
          const meta = STATUS_META[s] ?? { color: 'default', label: s };
          return <Tag color={meta.color}>{meta.label}</Tag>;
        },
      },
      {
        title: '引用数',
        dataIndex: 'linkCount',
        key: 'linkCount',
        width: 90,
        render: (cnt: number) =>
          cnt > 0 ? <Tag color="blue">{cnt} 处引用</Tag> : <Typography.Text type="secondary">未引用</Typography.Text>,
      },
      {
        title: '上传时间',
        dataIndex: 'createdAtUtc',
        key: 'createdAtUtc',
        width: 170,
        render: (v: string) => formatDateTime(v),
      },
      {
        title: '到期时间',
        dataIndex: 'expiresAtUtc',
        key: 'expiresAtUtc',
        width: 170,
        render: (v?: string | null) => (v ? formatDateTime(v) : '随引用保留'),
      },
      {
        title: '操作',
        key: 'actions',
        width: 240,
        fixed: 'right',
        render: (_, record) => (
          <Space size="small">
            <Button type="link" size="small" icon={<InfoCircleOutlined />} onClick={() => setDetailFile(record)}>
              详情
            </Button>
            {record.canPreview && (
              <Button type="link" size="small" icon={<EyeOutlined />} onClick={() => setPreviewFile(record)}>
                预览
              </Button>
            )}
            {record.canDownload && (
              <Button
                type="link"
                size="small"
                icon={<DownloadOutlined />}
                loading={downloadingId === record.id}
                onClick={() => void handleDownload(record)}
              >
                下载
              </Button>
            )}
            {record.status === 'Active' && (
              <Popconfirm
                title={`确认删除文件「${record.originalFileName}」？`}
                description={
                  record.linkCount > 0
                    ? `该文件当前存在 ${record.linkCount} 处有效引用，请先解除引用。`
                    : '删除后文件将进入回收站并在 24 小时后由后台清理任务回收。'
                }
                onConfirm={() => deleteMutation.mutate(record.id)}
                okText="确认"
                cancelText="取消"
              >
                <Button type="link" size="small" danger icon={<DeleteOutlined />}>
                  删除
                </Button>
              </Popconfirm>
            )}
            {record.status === 'Deleted' && (
              <Button
                type="link"
                size="small"
                icon={<RollbackOutlined />}
                loading={restoreMutation.isPending && restoreMutation.variables === record.id}
                onClick={() => restoreMutation.mutate(record.id)}
              >
                恢复
              </Button>
            )}
          </Space>
        ),
      },
    ],
    [deleteMutation, downloadingId, formatDateTime, handleDownload, purposeLabels, restoreMutation],
  );

  return (
    <PageContainer
      title={<h1>我的文件</h1>}
      content="管理本人上传的文件、查看引用位置、在线预览与回收站恢复；后台任务导出结果请在任务中心下载"
      extra={
        <Button
          type="primary"
          icon={<UploadOutlined />}
          disabled={!fileStorageEnabled || !activePurposeSpec}
          onClick={() => setUploadOpen(true)}
        >
          上传文件
        </Button>
      }
    >
      <div className="page-stack">
        {!fileStorageEnabled && (
          <Alert
            type="warning"
            showIcon
            title="当前环境未启用文件服务"
            description="文件上传、预览与恢复暂不可用，其余系统与组织管理功能不受影响。"
          />
        )}

        {canManageStats && statsQuery.data && (
          <Row gutter={[16, 16]}>
            <Col xs={12} md={6}>
              <Card size="small">
                <Statistic title="全站有效文件占用" value={formatFileSize(statsQuery.data.activeBytes)} />
              </Card>
            </Col>
            <Col xs={12} md={6}>
              <Card size="small">
                <Statistic
                  title="有效 / 已引用文件"
                  value={`${statsQuery.data.activeCount} / ${statsQuery.data.linkedCount}`}
                />
              </Card>
            </Col>
            <Col xs={12} md={6}>
              <Card size="small">
                <Statistic
                  title="回收站 / 待清理"
                  value={`${statsQuery.data.deletedCount} / ${statsQuery.data.pendingCleanupCount}`}
                />
              </Card>
            </Col>
            <Col xs={12} md={6}>
              <Card size="small">
                <Statistic
                  title="已清理 / 内容缺失"
                  value={`${statsQuery.data.expiredCount} / ${statsQuery.data.missingCount}`}
                />
              </Card>
            </Col>
          </Row>
        )}

        <SearchForm<FileSearchValues>
          form={searchForm}
          loading={listQuery.isFetching}
          defaultExpanded={Boolean(contentType || startDate || endDate || minSizeKb !== undefined || maxSizeKb !== undefined)}
          onSearch={(values) => {
            updateUrl({
              page: 1,
              pageSize,
              keyword: values.keyword,
              purpose: values.purpose,
              status: values.status,
              contentType: values.contentType,
              minSizeKb: values.minSizeKb,
              maxSizeKb: values.maxSizeKb,
              startDate: values.dateRange?.[0]?.format('YYYY-MM-DD'),
              endDate: values.dateRange?.[1]?.format('YYYY-MM-DD'),
            });
          }}
          onReset={() => updateUrl({ page: 1, pageSize })}
          primaryFields={
            <>
              <Form.Item name="keyword" label="文件名" style={{ marginBottom: 12 }}>
                <Input allowClear placeholder="按文件名搜索" style={{ width: 200 }} />
              </Form.Item>
              <Form.Item name="purpose" label="用途" style={{ marginBottom: 12 }}>
                <Select
                  allowClear
                  placeholder="全部用途"
                  style={{ width: 140 }}
                  options={
                    purposesQuery.data?.purposes.length
                      ? purposesQuery.data.purposes.map((p) => ({ value: p.purpose, label: p.label }))
                      : [
                          { value: 'general', label: '通用文件' },
                          { value: 'avatar', label: '个人头像' },
                        ]
                  }
                />
              </Form.Item>
              <Form.Item name="status" label="状态" style={{ marginBottom: 12 }}>
                <Select
                  allowClear
                  placeholder="全部状态"
                  style={{ width: 140 }}
                  options={[
                    { value: 'Active', label: '有效' },
                    { value: 'Deleted', label: '回收站' },
                    { value: 'Expired', label: '已清理' },
                    { value: 'Missing', label: '内容缺失' },
                  ]}
                />
              </Form.Item>
            </>
          }
          advancedFields={
            <>
              <Form.Item name="contentType" label="类型" style={{ marginBottom: 12 }}>
                <Input allowClear placeholder="如 image/png 或 pdf" style={{ width: 180 }} />
              </Form.Item>
              <Form.Item name="minSizeKb" label="最小大小(KB)" style={{ marginBottom: 12 }}>
                <InputNumber min={0} placeholder="不限" style={{ width: 110 }} />
              </Form.Item>
              <Form.Item name="maxSizeKb" label="最大大小(KB)" style={{ marginBottom: 12 }}>
                <InputNumber min={0} placeholder="不限" style={{ width: 110 }} />
              </Form.Item>
              <Form.Item name="dateRange" label="上传日期" style={{ marginBottom: 12 }}>
                <DatePicker.RangePicker />
              </Form.Item>
            </>
          }
        />

        <AdminTable<FileListItemDto>
          tableKey="files.mine"
          rowKey="id"
          title="文件列表"
          columns={columns}
          dataSource={listQuery.data?.items ?? []}
          loading={listQuery.isLoading || listQuery.isFetching}
          error={listQuery.isError ? listQuery.error : undefined}
          onRetry={() => void listQuery.refetch()}
          onRefresh={() => void listQuery.refetch()}
          total={listQuery.data?.total ?? 0}
          page={page}
          pageSize={pageSize}
          onPageChange={(nextPage, nextPageSize) =>
            updateUrl({
              page: nextPage,
              pageSize: nextPageSize,
              keyword,
              purpose,
              status,
              contentType,
              minSizeKb,
              maxSizeKb,
              startDate,
              endDate,
            })
          }
          emptyDescription="暂无上传文件"
        />

        <Modal
          open={uploadOpen}
          title="上传文件"
          width={600}
          onCancel={() => setUploadOpen(false)}
          footer={<Button onClick={() => setUploadOpen(false)}>完成</Button>}
          destroyOnHidden
        >
          <Space orientation="vertical" size={16} style={{ width: '100%' }}>
            <div>
              <Typography.Text style={{ marginRight: 8 }}>上传用途：</Typography.Text>
              <Select
                value={uploadPurpose}
                onChange={setUploadPurpose}
                style={{ width: 180 }}
                options={(purposesQuery.data?.purposes ?? []).filter(p => p.purpose === 'general' || p.purpose === 'avatar').map((p) => ({
                  value: p.purpose,
                  label: p.label,
                }))}
              />
            </div>
            {activePurposeSpec && (
              <FileUpload
                purposeSpec={activePurposeSpec}
                disabled={!fileStorageEnabled}
                onUploaded={async () => {
                  await qc.cancelQueries({ queryKey: filesKeys.list(listParams) });
                  await qc.invalidateQueries({ queryKey: filesKeys.all });
                }}
              />
            )}
          </Space>
        </Modal>

        <DetailDrawer
          open={Boolean(detailFile)}
          title="文件详情"
          onClose={() => setDetailFile(null)}
        >
          {detailFile && (
            <Space orientation="vertical" size={16} style={{ width: '100%' }}>
              <Descriptions bordered size="small" column={1}>
                <Descriptions.Item label="文件名">{detailFile.originalFileName}</Descriptions.Item>
                <Descriptions.Item label="用途">
                  {purposeLabels.get(detailFile.purpose) ?? detailFile.purpose}
                </Descriptions.Item>
                <Descriptions.Item label="MIME 类型">{detailFile.contentType}</Descriptions.Item>
                <Descriptions.Item label="文件大小">{formatFileSize(detailFile.sizeBytes)}</Descriptions.Item>
                <Descriptions.Item label="当前状态">
                  <Tag color={STATUS_META[detailFile.status]?.color ?? 'default'}>
                    {STATUS_META[detailFile.status]?.label ?? detailFile.status}
                  </Tag>
                </Descriptions.Item>
                <Descriptions.Item label="上传时间">{formatDateTime(detailFile.createdAtUtc)}</Descriptions.Item>
                <Descriptions.Item label="到期时间">
                  {detailFile.expiresAtUtc ? formatDateTime(detailFile.expiresAtUtc) : '长期保留（存在有效引用）'}
                </Descriptions.Item>
                {detailFile.deletedAtUtc && (
                  <Descriptions.Item label="移入回收站时间">
                    {formatDateTime(detailFile.deletedAtUtc)}
                  </Descriptions.Item>
                )}
              </Descriptions>

              <Card size="small" title={`关联引用（${detailFile.linkCount}）`}>
                {detailFile.links.length === 0 ? (
                  <Typography.Text type="secondary">当前暂无业务引用，达到保留期后将自动清理。</Typography.Text>
                ) : (
                  <Space orientation="vertical" size={8} style={{ width: '100%' }}>
                    {detailFile.links.map((link) => (
                      <div key={link.id}>
                        <Tag color="blue">{link.resourceType}</Tag>
                        <Typography.Text code>{link.resourceId}</Typography.Text>
                        <Typography.Text type="secondary" style={{ marginLeft: 8, fontSize: 12 }}>
                          {formatDateTime(link.createdAtUtc)}
                        </Typography.Text>
                      </div>
                    ))}
                  </Space>
                )}
              </Card>
            </Space>
          )}
        </DetailDrawer>

        <FilePreview file={previewFile} onClose={() => setPreviewFile(null)} />
      </div>
    </PageContainer>
  );
};
