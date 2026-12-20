import { PageContainer } from '@ant-design/pro-components/layout';
import { ProTable, type ProColumns } from '@ant-design/pro-components/table';
import React, { useMemo, useState } from 'react';
import { Button, Card, Col, Empty, Row, Statistic, Tag, Typography } from 'antd';
import {
  CloudDownloadOutlined,
  CloudUploadOutlined,
  CloseCircleOutlined,
  DatabaseOutlined,
  FileTextOutlined,
  ReloadOutlined,
} from '@ant-design/icons';
import { keepPreviousData, useQuery } from '@tanstack/react-query';
import type { Dayjs } from 'dayjs';
import { auditApi } from '../api';
import { structuredLogsKeys } from '../api/queryKeys';
import { TraceTimelineDrawer } from '../components/TraceTimelineDrawer';
import type { FileLogDto } from '../types';
import { formatBytes, toUtcIso } from '../utils/logFormatters';
import { useDisplayFormat } from '@/app/providers/UserPreferencesContext';
import { useI18n } from '@/shared/i18n';
import { useResizableColumns } from '@/shared/hooks/useResizableColumns';

interface FileSearchValues {
  action?: string;
  outcome?: string;
  fileName?: string;
  purpose?: string;
  actorName?: string;
  traceId?: string;
  timeRange?: [Dayjs | string | null, Dayjs | string | null] | null;
}

export const FileLogsPage: React.FC = () => {
  const { t } = useI18n();
  const { formatDateTime } = useDisplayFormat();
  const [page, setPage] = useState(1);
  const [pageSize, setPageSize] = useState(20);
  const [filters, setFilters] = useState<{
    action?: string;
    outcome?: string;
    fileName?: string;
    purpose?: string;
    actorName?: string;
    traceId?: string;
    fromUtc?: string;
    toUtc?: string;
  }>({});
  const [activeTraceId, setActiveTraceId] = useState<string | null>(null);

  const listParams = useMemo(() => ({ page, pageSize, ...filters }), [page, pageSize, filters]);

  const summaryQuery = useQuery({
    queryKey: structuredLogsKeys.filesSummary,
    queryFn: ({ signal }) => auditApi.getFileLogSummary(signal),
  });

  const listQuery = useQuery({
    queryKey: structuredLogsKeys.filesList(listParams),
    queryFn: ({ signal }) => auditApi.listFileLogs(listParams, signal),
    placeholderData: keepPreviousData,
  });

  const actionMeta = useMemo<Record<string, { label: string; color: string }>>(
    () => ({
      Upload: { label: t('audit.logs.fileActionUpload'), color: 'green' },
      Download: { label: t('audit.logs.fileActionDownload'), color: 'blue' },
      Preview: { label: t('audit.logs.fileActionPreview'), color: 'cyan' },
      Delete: { label: t('audit.logs.fileActionDelete'), color: 'red' },
      Restore: { label: t('audit.logs.fileActionRestore'), color: 'purple' },
      JobResultDownload: { label: t('audit.logs.fileActionJobResultDownload'), color: 'geekblue' },
    }),
    [t],
  );

  const columns = useMemo<ProColumns<FileLogDto>[]>(
    () => [
      {
        title: t('audit.colTime'),
        dataIndex: 'createdAtUtc',
        key: 'createdAtUtc',
        width: 175,
        search: false,
        render: (_, r) => formatDateTime(r.createdAtUtc),
      },
      {
        title: t('audit.logs.fileColAction'),
        dataIndex: 'action',
        key: 'action',
        width: 125,
        valueType: 'select',
        valueEnum: {
          Upload: { text: t('audit.logs.fileActionUpload') },
          Download: { text: t('audit.logs.fileActionDownload') },
          Preview: { text: t('audit.logs.fileActionPreview') },
          Delete: { text: t('audit.logs.fileActionDelete') },
          Restore: { text: t('audit.logs.fileActionRestore') },
          JobResultDownload: { text: t('audit.logs.fileActionJobResultDownload') },
        },
        fieldProps: { placeholder: t('audit.logs.fileActionPlaceholder'), allowClear: true },
        render: (_, r) => {
          const meta = actionMeta[r.action] ?? { label: r.action, color: 'default' };
          return <Tag color={meta.color}>{meta.label}</Tag>;
        },
      },
      {
        title: t('audit.logs.fileColName'),
        dataIndex: 'originalFileName',
        key: 'fileName',
        width: 240,
        ellipsis: true,
        fieldProps: { placeholder: t('audit.logs.fileNamePlaceholder'), allowClear: true },
      },
      {
        title: t('audit.logs.fileColSize'),
        dataIndex: 'sizeBytes',
        key: 'sizeBytes',
        width: 100,
        search: false,
        render: (_, r) => formatBytes(r.sizeBytes),
      },
      {
        title: t('audit.logs.fileColPurpose'),
        dataIndex: 'purpose',
        key: 'purpose',
        width: 140,
        ellipsis: true,
        fieldProps: { placeholder: t('audit.logs.filePurposePlaceholder'), allowClear: true },
        render: (_, r) => (r.purpose ? <Tag>{r.purpose}</Tag> : '-'),
      },
      {
        title: t('audit.logs.fileColOutcome'),
        dataIndex: 'outcome',
        key: 'outcome',
        width: 105,
        valueType: 'select',
        valueEnum: {
          Success: { text: t('audit.outcomeSuccess') },
          Failed: { text: t('audit.outcomeFailure') },
          Denied: { text: t('audit.outcomeDenied') },
        },
        fieldProps: { placeholder: t('audit.logs.fileOutcomePlaceholder'), allowClear: true },
        render: (_, r) => (
          <Tag color={r.outcome === 'Success' ? 'success' : r.outcome === 'Denied' ? 'warning' : 'error'}>
            {r.outcome}
          </Tag>
        ),
      },
      {
        title: t('audit.logs.fileColFailureCode'),
        dataIndex: 'failureCode',
        key: 'failureCode',
        width: 140,
        search: false,
        render: (_, r) => (r.failureCode ? <Tag color="error">{r.failureCode}</Tag> : '-'),
      },
      {
        title: t('audit.colActor'),
        dataIndex: 'actorName',
        key: 'actorName',
        width: 130,
        fieldProps: { placeholder: t('audit.actorNamePlaceholder'), allowClear: true },
        render: (_, r) => r.actorName || t('audit.actorSystem'),
      },
      {
        title: t('audit.colClientIp'),
        dataIndex: 'clientIp',
        key: 'clientIp',
        width: 130,
        search: false,
        render: (_, r) => r.clientIp || '-',
      },
      {
        title: t('audit.detailTraceId'),
        dataIndex: 'traceId',
        key: 'traceId',
        width: 170,
        ellipsis: true,
        fieldProps: { placeholder: t('audit.tracePlaceholder'), allowClear: true },
        render: (_, r) =>
          r.traceId ? (
            <Typography.Link onClick={() => setActiveTraceId(r.traceId)}>{r.traceId}</Typography.Link>
          ) : (
            '-'
          ),
      },
      {
        title: t('audit.colTimeRange'),
        dataIndex: 'timeRange',
        key: 'timeRange',
        hideInTable: true,
        valueType: 'dateTimeRange',
        fieldProps: { showTime: true, placeholder: [t('audit.rangeStart'), t('audit.rangeEnd')] },
      },
    ],
    [actionMeta, formatDateTime, t],
  );

  const { columns: resizableColumns, components: tableComponents } = useResizableColumns(columns, {
    tableKey: 'logs.files',
  });

  const summary = summaryQuery.data;

  return (
    <PageContainer
      title={<h1>{t('audit.logs.fileTitle')}</h1>}
      content={t('audit.logs.fileSubtitle')}
      extra={
        <Button
          icon={<ReloadOutlined />}
          loading={listQuery.isFetching || summaryQuery.isFetching}
          onClick={() => {
            void listQuery.refetch();
            void summaryQuery.refetch();
          }}
        >
          {t('common.refresh')}
        </Button>
      }
    >
      <div className="page-stack">
        <Row gutter={[16, 16]}>
          <Col xs={24} sm={12} lg={6}>
            <Card>
              <Statistic
                title={t('audit.logs.fileSummaryTotal24h')}
                value={summary?.total24h ?? 0}
                prefix={<FileTextOutlined />}
                loading={summaryQuery.isLoading}
              />
            </Card>
          </Col>
          <Col xs={24} sm={12} lg={6}>
            <Card>
              <Statistic
                title={`${t('audit.logs.fileSummaryUpload')} / ${t('audit.logs.fileSummaryDownload')}`}
                value={`${summary?.uploadCount ?? 0} / ${(summary?.downloadCount ?? 0) + (summary?.previewCount ?? 0)}`}
                prefix={summary?.uploadCount ? <CloudUploadOutlined /> : <CloudDownloadOutlined />}
                loading={summaryQuery.isLoading}
              />
            </Card>
          </Col>
          <Col xs={24} sm={12} lg={6}>
            <Card>
              <Statistic
                title={t('audit.logs.fileSummaryFailed')}
                value={summary?.failedCount ?? 0}
                prefix={<CloseCircleOutlined />}
                loading={summaryQuery.isLoading}
              />
            </Card>
          </Col>
          <Col xs={24} sm={12} lg={6}>
            <Card>
              <Statistic
                title={t('audit.logs.fileSummaryBytes')}
                value={formatBytes(summary?.totalBytes24h ?? 0)}
                prefix={<DatabaseOutlined />}
                loading={summaryQuery.isLoading}
              />
            </Card>
          </Col>
        </Row>

        <ProTable<FileLogDto, FileSearchValues>
          headerTitle={t('audit.logs.fileTableTitle')}
          dateFormatter={false}
          search={{ labelWidth: 'auto', defaultCollapsed: false }}
          options={{ reload: () => void listQuery.refetch(), density: true, setting: true }}
          onSubmit={(values) => {
            const range = Array.isArray(values.timeRange) ? values.timeRange : null;
            setFilters({
              action: values.action || undefined,
              outcome: values.outcome || undefined,
              fileName: values.fileName?.trim() || undefined,
              purpose: values.purpose?.trim() || undefined,
              actorName: values.actorName?.trim() || undefined,
              traceId: values.traceId?.trim() || undefined,
              fromUtc: toUtcIso(range?.[0]),
              toUtc: toUtcIso(range?.[1]),
            });
            setPage(1);
          }}
          onReset={() => {
            setFilters({});
            setPage(1);
          }}
          rowKey="id"
          columns={resizableColumns}
          components={tableComponents}
          dataSource={listQuery.data?.items ?? []}
          loading={listQuery.isLoading || listQuery.isFetching}
          scroll={{ x: 1200 }}
          locale={{ emptyText: <Empty description={t('audit.logs.fileEmpty')} /> }}
          pagination={{
            current: page,
            pageSize,
            total: listQuery.data?.total ?? 0,
            showSizeChanger: true,
            pageSizeOptions: ['10', '20', '50', '100'],
            showTotal: (tot) => t('audit.logs.fileTotal', { total: tot }),
            onChange: (p, ps) => {
              setPage(p);
              setPageSize(ps);
            },
          }}
        />

        <TraceTimelineDrawer traceId={activeTraceId} onClose={() => setActiveTraceId(null)} />
      </div>
    </PageContainer>
  );
};

export default FileLogsPage;
