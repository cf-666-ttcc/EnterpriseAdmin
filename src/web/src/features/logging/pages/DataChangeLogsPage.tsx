import React, { useMemo, useState } from 'react';
import { PageContainer } from '@ant-design/pro-components/layout';
import {
  Button,
  Card,
  DatePicker,
  Form,
  Input,
  Select,
  Space,
  Tag,
  Typography,
  type TableColumnsType,
} from 'antd';
import { keepPreviousData, useQuery } from '@tanstack/react-query';
import { Link } from 'react-router-dom';
import { useDisplayFormat } from '@/app/providers/UserPreferencesContext';
import { AdminTable } from '@/shared/components/AdminTable';
import { SearchForm } from '@/shared/components/SearchForm';
import { useI18n } from '@/shared/i18n';
import { loggingApi } from '../api';
import { loggingKeys } from '../api/queryKeys';
import { DataOperationTag, JsonCodeBlock, TraceLink } from '../components/LogBadges';
import { LogDetailDrawer } from '../components/LogDetailDrawer';
import { TraceCorrelationDrawer } from '../components/TraceCorrelationDrawer';
import type { CorrelationTarget, DataChangeLogDto, DataChangeLogListParams } from '../types';
import { cleanText, toIsoRange, type DateRangeValue } from '../utils/filterUtils';

interface DataChangeSearchValues {
  entityType?: string;
  entityId?: string;
  operation?: string;
  actorName?: string;
  traceId?: string;
  range?: DateRangeValue;
}

const EMPTY_ROWS: DataChangeLogDto[] = [];

export const DataChangeLogsPage: React.FC = () => {
  const { t } = useI18n();
  const { formatDateTime } = useDisplayFormat();
  const [form] = Form.useForm<DataChangeSearchValues>();
  const [page, setPage] = useState(1);
  const [pageSize, setPageSize] = useState(20);
  const [filters, setFilters] = useState<Omit<DataChangeLogListParams, 'page' | 'pageSize'>>({});
  const [detail, setDetail] = useState<DataChangeLogDto | null>(null);
  const [corrTarget, setCorrTarget] = useState<CorrelationTarget | null>(null);

  const listParams = useMemo<DataChangeLogListParams>(
    () => ({ ...filters, page, pageSize }),
    [filters, page, pageSize],
  );

  const query = useQuery({
    queryKey: loggingKeys.dataChanges(listParams),
    queryFn: ({ signal }) => loggingApi.listDataChanges(listParams, signal),
    placeholderData: keepPreviousData,
  });

  const handleSearch = (values: DataChangeSearchValues) => {
    const { fromUtc, toUtc } = toIsoRange(values.range);
    setPage(1);
    setFilters({
      entityType: cleanText(values.entityType),
      entityId: cleanText(values.entityId),
      operation: values.operation,
      traceId: cleanText(values.traceId),
      fromUtc,
      toUtc,
    });
  };

  const handleReset = () => {
    form.resetFields();
    setPage(1);
    setFilters({});
  };

  const columns = useMemo<TableColumnsType<DataChangeLogDto>>(
    () => [
      {
        title: t('logging.colTime'),
        dataIndex: 'createdAtUtc',
        key: 'createdAtUtc',
        width: 176,
        render: (v: string) => formatDateTime(v),
      },
      {
        title: t('logging.colOperation'),
        dataIndex: 'operation',
        key: 'operation',
        width: 112,
        render: (v: string) => <DataOperationTag operation={v} />,
      },
      {
        title: t('logging.colEntity'),
        dataIndex: 'entityType',
        key: 'entityType',
        width: 220,
        render: (v: string, row) => (
          <div>
            <Typography.Text strong>{v}</Typography.Text>
            <div>
              <Typography.Text type="secondary" style={{ fontSize: 12 }}>
                {row.tableName} · {row.entityId}
              </Typography.Text>
            </div>
          </div>
        ),
      },
      {
        title: t('logging.colChangedFields'),
        dataIndex: 'changedFieldCount',
        key: 'changedFieldCount',
        width: 110,
        render: (v: number) => <Tag>{v}</Tag>,
      },
      {
        title: t('logging.colActor'),
        dataIndex: 'actorName',
        key: 'actorName',
        width: 130,
        render: (v: string | null) => v || '-',
      },
      {
        title: t('logging.colClientIp'),
        dataIndex: 'clientIp',
        key: 'clientIp',
        width: 140,
        render: (v: string | null) =>
          v ? (
            <Typography.Link onClick={() => setCorrTarget({ clientIp: v })} style={{ fontFamily: 'monospace' }}>
              {v}
            </Typography.Link>
          ) : (
            '-'
          ),
      },
      {
        title: t('logging.colTraceId'),
        dataIndex: 'traceId',
        key: 'traceId',
        width: 150,
        render: (v: string) => <TraceLink traceId={v} onCorrelate={setCorrTarget} />,
      },
      {
        title: t('common.actions'),
        key: 'actions',
        width: 165,
        fixed: 'right',
        render: (_, row) => (
          <Space size={4}>
            <Button type="link" size="small" onClick={() => setDetail(row)}>
              {t('logging.viewDetail')}
            </Button>
            <Link
              to={`/logging/field-changes?entityType=${encodeURIComponent(row.entityType)}&entityId=${encodeURIComponent(row.entityId)}`}
            >
              {t('logging.viewFieldHistory')}
            </Link>
          </Space>
        ),
      },
    ],
    [formatDateTime, t],
  );

  return (
    <PageContainer title={t('logging.dataChangesTitle')} subTitle={t('logging.dataChangesSubtitle')}>
      <div style={{ display: 'flex', flexDirection: 'column', gap: 16 }}>
        <SearchForm<DataChangeSearchValues>
          form={form}
          onSearch={handleSearch}
          onReset={handleReset}
          loading={query.isFetching}
          primaryFields={
            <>
              <Form.Item name="entityType" label={t('logging.colEntity')}>
                <Input allowClear />
              </Form.Item>
              <Form.Item name="entityId" label={t('logging.colEntityId')}>
                <Input allowClear />
              </Form.Item>
              <Form.Item name="operation" label={t('logging.colOperation')}>
                <Select
                  allowClear
                  options={['Insert', 'Update', 'Delete', 'SoftDelete', 'Restore'].map((v) => ({
                    label: t(`logging.op.${v}`),
                    value: v,
                  }))}
                />
              </Form.Item>
              <Form.Item name="traceId" label={t('logging.colTraceId')}>
                <Input allowClear />
              </Form.Item>
            </>
          }
          advancedFields={
            <>
              <Form.Item name="actorName" label={t('logging.colActor')}>
                <Input allowClear />
              </Form.Item>
              <Form.Item name="range" label={t('logging.filterTimeRange')}>
                <DatePicker.RangePicker showTime style={{ width: '100%' }} />
              </Form.Item>
            </>
          }
        />

        <AdminTable<DataChangeLogDto>
          tableKey="logging-data-changes"
          rowKey="id"
          columns={columns}
          dataSource={query.data?.items ?? EMPTY_ROWS}
          loading={query.isLoading || query.isFetching}
          error={query.error}
          onRetry={() => void query.refetch()}
          total={query.data?.total ?? 0}
          page={page}
          pageSize={pageSize}
          onPageChange={(p, ps) => {
            setPage(p);
            setPageSize(ps);
          }}
          onRefresh={() => void query.refetch()}
          emptyDescription={t('logging.empty')}
          scrollX={1260}
        />
      </div>

      <LogDetailDrawer
        open={Boolean(detail)}
        title={t('logging.dataChangesDetailTitle')}
        traceId={detail?.traceId}
        onClose={() => setDetail(null)}
        onCorrelate={setCorrTarget}
        fields={
          detail
            ? [
                { key: 'time', label: t('logging.colTime'), value: formatDateTime(detail.createdAtUtc) },
                { key: 'op', label: t('logging.colOperation'), value: <DataOperationTag operation={detail.operation} /> },
                { key: 'entity', label: t('logging.colEntity'), value: detail.entityType },
                { key: 'table', label: t('logging.colTableName'), value: detail.tableName },
                { key: 'entityId', label: t('logging.colEntityId'), value: detail.entityId, span: 2 },
                { key: 'actor', label: t('logging.colActor'), value: detail.actorName },
                { key: 'ip', label: t('logging.colClientIp'), value: detail.clientIp },
              ]
            : []
        }
        extra={
          detail?.summaryJson ? (
            <Card size="small" title={t('logging.colDiffSummary')}>
              <JsonCodeBlock value={detail.summaryJson} maxHeight={360} />
            </Card>
          ) : null
        }
      />

      <TraceCorrelationDrawer
        target={corrTarget}
        onClose={() => setCorrTarget(null)}
        onChangeTarget={setCorrTarget}
      />
    </PageContainer>
  );
};
