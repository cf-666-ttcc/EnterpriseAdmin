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
import { keepPreviousData, useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useSearchParams } from 'react-router-dom';
import { downloadProtectedFile } from '@/api/client';
import { useAuth } from '@/app/providers/AuthContext';
import { useDisplayFormat } from '@/app/providers/UserPreferencesContext';
import { AdminTable } from '@/shared/components/AdminTable';
import { DetailDrawer } from '@/shared/components/EditDrawer';
import { FilePreview, FileUpload } from '@/shared/components/FileComponents';
import { SearchForm } from '@/shared/components/SearchForm';
import { formatFileSize } from '@/shared/utils/format';
import { hasTranslation, useI18n } from '@/shared/i18n';
import { filesApi } from '../api';
import { filesKeys } from '../api/queryKeys';
import type { FileListItemDto } from '../types';

interface FileSearchValues {
  keyword?: string;
  purpose?: string;
  status?: string;
  contentType?: string;
  minSizeKb?: number;
  maxSizeKb?: number;
  dateRange?: [Dayjs, Dayjs];
}

const EMPTY_FILES: FileListItemDto[] = [];

export const FilesPage: React.FC = () => {
  const { message } = AntdApp.useApp();
  const { t } = useI18n();
  const { hasPermission } = useAuth();
  const statusMeta = useMemo<Record<string, { color: string; label: string }>>(
    () => ({
      Active: { color: 'success', label: t('files.statusActive') },
      Deleted: { color: 'warning', label: t('files.statusDeleted') },
      Expired: { color: 'default', label: t('files.statusExpired') },
      Missing: { color: 'error', label: t('files.statusMissing') },
    }),
    [t],
  );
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
    placeholderData: keepPreviousData,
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
      message.success(t('files.deletedSuccess'));
      setDetailFile(null);
      await qc.invalidateQueries({ queryKey: filesKeys.all });
    },
  });

  const restoreMutation = useMutation({
    mutationFn: (id: string) => filesApi.restoreMine(id),
    onSuccess: async (restored) => {
      message.success(t('files.restoredSuccess'));
      setDetailFile((prev) => (prev?.id === restored.id ? restored : prev));
      await qc.invalidateQueries({ queryKey: filesKeys.all });
    },
    onError: () => {
      // Refresh list because backend transitions missing files from Deleted -> Missing on 409 FILE_CONTENT_MISSING
      void qc.invalidateQueries({ queryKey: filesKeys.all });
    },
  });

  const deleteFile = deleteMutation.mutate;
  const restoreFile = restoreMutation.mutate;
  const restorePendingId = restoreMutation.isPending ? restoreMutation.variables : undefined;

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

  const purposes = useMemo(() => (purposesQuery.data?.purposes ?? []).map((item) => {
    const key = `files.purpose.${item.purpose}`;
    return hasTranslation(key) ? { ...item, label: t(key) } : item;
  }), [purposesQuery.data, t]);
  const purposeLabels = useMemo(() => new Map(
    purposes.map(({ purpose, label }) => [purpose, label]),
  ), [purposes]);

  const activePurposeSpec = useMemo(() => {
    return purposes.find((p) => p.purpose === uploadPurpose) ?? purposes[0];
  }, [purposes, uploadPurpose]);

  const fileStorageEnabled = purposesQuery.data?.fileStorageEnabled ?? true;

  const columns = useMemo<TableColumnsType<FileListItemDto>>(
    () => [
      { title: t('files.colName'), dataIndex: 'originalFileName', key: 'originalFileName', width: 220, ellipsis: true },
      {
        title: t('files.colPurpose'),
        dataIndex: 'purpose',
        key: 'purpose',
        width: 110,
        render: (p: string) => <Tag>{purposeLabels.get(p) ?? p}</Tag>,
      },
      { title: t('files.colType'), dataIndex: 'contentType', key: 'contentType', width: 150, ellipsis: true },
      {
        title: t('files.colSize'),
        dataIndex: 'sizeBytes',
        key: 'sizeBytes',
        width: 100,
        render: (bytes: number) => formatFileSize(bytes),
      },
      {
        title: t('common.status'),
        dataIndex: 'status',
        key: 'status',
        width: 100,
        render: (s: string) => {
          const meta = statusMeta[s] ?? { color: 'default', label: s };
          return <Tag color={meta.color}>{meta.label}</Tag>;
        },
      },
      {
        title: t('files.colLinks'),
        dataIndex: 'linkCount',
        key: 'linkCount',
        width: 90,
        render: (cnt: number) =>
          cnt > 0 ? (
            <Tag color="blue">{t('files.linkCount', { count: cnt })}</Tag>
          ) : (
            <Typography.Text type="secondary">{t('files.unlinked')}</Typography.Text>
          ),
      },
      {
        title: t('files.colUploadedAt'),
        dataIndex: 'createdAtUtc',
        key: 'createdAtUtc',
        width: 170,
        render: (v: string) => formatDateTime(v),
      },
      {
        title: t('files.colExpiresAt'),
        dataIndex: 'expiresAtUtc',
        key: 'expiresAtUtc',
        width: 170,
        render: (v?: string | null) => (v ? formatDateTime(v) : t('files.retainWithLinks')),
      },
      {
        title: t('common.actions'),
        key: 'actions',
        width: 240,
        fixed: 'right',
        render: (_, record) => (
          <Space size="small">
            <Button type="link" size="small" icon={<InfoCircleOutlined />} onClick={() => setDetailFile(record)}>
              {t('common.detail')}
            </Button>
            {record.canPreview && (
              <Button type="link" size="small" icon={<EyeOutlined />} onClick={() => setPreviewFile(record)}>
                {t('files.preview')}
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
                {t('files.download')}
              </Button>
            )}
            {record.status === 'Active' && (
              <Popconfirm
                title={t('files.deleteConfirm', { name: record.originalFileName })}
                description={
                  record.linkCount > 0
                    ? t('files.deleteLinkedDesc', { count: record.linkCount })
                    : t('files.deleteUnlinkedDesc')
                }
                onConfirm={() => deleteFile(record.id)}
                okText={t('common.confirm')}
                cancelText={t('common.cancel')}
              >
                <Button type="link" size="small" danger icon={<DeleteOutlined />}>
                  {t('common.delete')}
                </Button>
              </Popconfirm>
            )}
            {record.status === 'Deleted' && (
              <Button
                type="link"
                size="small"
                icon={<RollbackOutlined />}
                loading={restorePendingId === record.id}
                onClick={() => restoreFile(record.id)}
              >
                {t('files.restore')}
              </Button>
            )}
          </Space>
        ),
      },
    ],
    [deleteFile, downloadingId, formatDateTime, handleDownload, purposeLabels, restoreFile, restorePendingId, statusMeta, t],
  );

  const refetchFiles = listQuery.refetch;
  const handleRefresh = useCallback(() => {
    void refetchFiles();
  }, [refetchFiles]);

  const handlePageChange = useCallback(
    (nextPage: number, nextPageSize: number) =>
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
      }),
    [contentType, endDate, keyword, maxSizeKb, minSizeKb, purpose, startDate, status, updateUrl],
  );

  return (
    <PageContainer
      title={<h1>{t('files.title')}</h1>}
      content={t('files.subtitle')}
      extra={
        <Button
          type="primary"
          icon={<UploadOutlined />}
          disabled={!fileStorageEnabled || !activePurposeSpec}
          onClick={() => setUploadOpen(true)}
        >
          {t('files.uploadButton')}
        </Button>
      }
    >
      <div className="page-stack">
        {!fileStorageEnabled && (
          <Alert
            type="warning"
            showIcon
            title={t('files.disabledTitle')}
            description={t('files.disabledDesc')}
          />
        )}

        {canManageStats && statsQuery.data && (
          <Row gutter={[16, 16]}>
            <Col xs={12} md={6}>
              <Card size="small">
                <Statistic title={t('files.statActiveBytes')} value={formatFileSize(statsQuery.data.activeBytes)} />
              </Card>
            </Col>
            <Col xs={12} md={6}>
              <Card size="small">
                <Statistic
                  title={t('files.statActiveLinked')}
                  value={`${statsQuery.data.activeCount} / ${statsQuery.data.linkedCount}`}
                />
              </Card>
            </Col>
            <Col xs={12} md={6}>
              <Card size="small">
                <Statistic
                  title={t('files.statDeletedCleanup')}
                  value={`${statsQuery.data.deletedCount} / ${statsQuery.data.pendingCleanupCount}`}
                />
              </Card>
            </Col>
            <Col xs={12} md={6}>
              <Card size="small">
                <Statistic
                  title={t('files.statExpiredMissing')}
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
              <Form.Item name="keyword" label={t('files.colName')} style={{ marginBottom: 12 }}>
                <Input allowClear placeholder={t('files.filterNamePlaceholder')} style={{ width: 200 }} />
              </Form.Item>
              <Form.Item name="purpose" label={t('files.colPurpose')} style={{ marginBottom: 12 }}>
                <Select
                  allowClear
                  placeholder={t('files.filterPurposeAll')}
                  style={{ width: 140 }}
                  options={
                    purposes.length
                      ? purposes.map((p) => ({ value: p.purpose, label: p.label }))
                      : [
                          { value: 'general', label: t('files.purpose.general') },
                          { value: 'avatar', label: t('files.purpose.avatar') },
                        ]
                  }
                />
              </Form.Item>
              <Form.Item name="status" label={t('common.status')} style={{ marginBottom: 12 }}>
                <Select
                  allowClear
                  placeholder={t('files.filterStatusAll')}
                  style={{ width: 140 }}
                  options={[
                    { value: 'Active', label: t('files.statusActive') },
                    { value: 'Deleted', label: t('files.statusDeleted') },
                    { value: 'Expired', label: t('files.statusExpired') },
                    { value: 'Missing', label: t('files.statusMissing') },
                  ]}
                />
              </Form.Item>
            </>
          }
          advancedFields={
            <>
              <Form.Item name="contentType" label={t('files.colType')} style={{ marginBottom: 12 }}>
                <Input allowClear placeholder={t('files.filterTypePlaceholder')} style={{ width: 180 }} />
              </Form.Item>
              <Form.Item name="minSizeKb" label={t('files.filterMinSize')} style={{ marginBottom: 12 }}>
                <InputNumber min={0} placeholder={t('files.filterUnlimited')} style={{ width: 110 }} />
              </Form.Item>
              <Form.Item name="maxSizeKb" label={t('files.filterMaxSize')} style={{ marginBottom: 12 }}>
                <InputNumber min={0} placeholder={t('files.filterUnlimited')} style={{ width: 110 }} />
              </Form.Item>
              <Form.Item name="dateRange" label={t('files.filterUploadDate')} style={{ marginBottom: 12 }}>
                <DatePicker.RangePicker />
              </Form.Item>
            </>
          }
        />

        <AdminTable<FileListItemDto>
          tableKey="files.mine"
          rowKey="id"
          title={t('files.listTitle')}
          columns={columns}
          dataSource={listQuery.data?.items ?? EMPTY_FILES}
          loading={listQuery.isLoading || listQuery.isFetching}
          error={listQuery.isError ? listQuery.error : undefined}
          onRetry={handleRefresh}
          onRefresh={handleRefresh}
          total={listQuery.data?.total ?? 0}
          page={page}
          pageSize={pageSize}
          onPageChange={handlePageChange}
          emptyDescription={t('files.empty')}
        />

        <Modal
          open={uploadOpen}
          title={t('files.uploadButton')}
          width={600}
          onCancel={() => setUploadOpen(false)}
          footer={<Button onClick={() => setUploadOpen(false)}>{t('common.done')}</Button>}
          destroyOnHidden
        >
          <Space orientation="vertical" size={16} style={{ width: '100%' }}>
            <div>
              <Typography.Text style={{ marginRight: 8 }}>{t('files.uploadPurposeLabel')}</Typography.Text>
              <Select
                value={uploadPurpose}
                onChange={setUploadPurpose}
                style={{ width: 180 }}
                options={purposes.filter((p) => p.purpose === 'general' || p.purpose === 'avatar').map((p) => ({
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
          title={t('files.detailTitle')}
          onClose={() => setDetailFile(null)}
        >
          {detailFile && (
            <Space orientation="vertical" size={16} style={{ width: '100%' }}>
              <Descriptions bordered size="small" column={1}>
                <Descriptions.Item label={t('files.colName')}>{detailFile.originalFileName}</Descriptions.Item>
                <Descriptions.Item label={t('files.colPurpose')}>
                  {purposeLabels.get(detailFile.purpose) ?? detailFile.purpose}
                </Descriptions.Item>
                <Descriptions.Item label={t('files.detailMime')}>{detailFile.contentType}</Descriptions.Item>
                <Descriptions.Item label={t('files.detailSize')}>{formatFileSize(detailFile.sizeBytes)}</Descriptions.Item>
                <Descriptions.Item label={t('files.detailStatus')}>
                  <Tag color={statusMeta[detailFile.status]?.color ?? 'default'}>
                    {statusMeta[detailFile.status]?.label ?? detailFile.status}
                  </Tag>
                </Descriptions.Item>
                <Descriptions.Item label={t('files.colUploadedAt')}>{formatDateTime(detailFile.createdAtUtc)}</Descriptions.Item>
                <Descriptions.Item label={t('files.colExpiresAt')}>
                  {detailFile.expiresAtUtc ? formatDateTime(detailFile.expiresAtUtc) : t('files.retainLongTerm')}
                </Descriptions.Item>
                {detailFile.deletedAtUtc && (
                  <Descriptions.Item label={t('files.detailDeletedAt')}>
                    {formatDateTime(detailFile.deletedAtUtc)}
                  </Descriptions.Item>
                )}
              </Descriptions>

              <Card size="small" title={t('files.detailLinksTitle', { count: detailFile.linkCount })}>
                {detailFile.links.length === 0 ? (
                  <Typography.Text type="secondary">{t('files.detailLinksEmpty')}</Typography.Text>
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
