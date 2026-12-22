import React, { useEffect, useMemo, useState } from 'react';
import { PageContainer } from '@ant-design/pro-components/layout';
import {
  Button,
  DatePicker,
  Form,
  Input,
  Select,
  Typography,
  type TableColumnsType,
} from 'antd';
import { keepPreviousData, useQuery } from '@tanstack/react-query';
import { useSearchParams } from 'react-router-dom';
import { useDisplayFormat } from '@/app/providers/UserPreferencesContext';
import { AdminTable } from '@/shared/components/AdminTable';
import { SearchForm } from '@/shared/components/SearchForm';
import { useI18n } from '@/shared/i18n';
import { loggingApi } from '../api';
import { loggingKeys } from '../api/queryKeys';
import { DataOperationTag, JsonCodeBlock, TraceLink } from '../components/LogBadges';
import { LogDetailDrawer } from '../components/LogDetailDrawer';
import { TraceCorrelationDrawer } from '../components/TraceCorrelationDrawer';
import type { CorrelationTarget, FieldChangeLogDto, FieldChangeLogListParams } from '../types';
import { cleanText, toIsoRange, type DateRangeValue } from '../utils/filterUtils';

interface FieldChangeSearchValues {
  entityType?: string;
  entityId?: string;
  fieldName?: string;
  operation?: string;
  actorName?: string;
  traceId?: string;
  range?: DateRangeValue;
}

const EMPTY_ROWS: FieldChangeLogDto[] = [];

export const FieldChangeLogsPage: React.FC = () => {
  const { t } = useI18n();
  const { formatDateTime } = useDisplayFormat();
  const [searchParams, setSearchParams] = useSearchParams();
  const [form] = Form.useForm<FieldChangeSearchValues>();
  const [page, setPage] = useState(1);
  const [pageSize, setPageSize] = useState(20);
  const [extraFilters, setExtraFilters] = useState<
    Pick<FieldChangeLogListParams, 'operation' | 'traceId' | 'fromUtc' | 'toUtc'>
  >({});
  const [detail, setDetail] = useState<FieldChangeLogDto | null>(null);
  const [corrTarget, setCorrTarget] = useState<CorrelationTarget | null>(null);

  const urlEntityType = cleanText(searchParams.get('entityType'));
  const urlEntityId = cleanText(searchParams.get('entityId'));
  const urlFieldName = cleanText(searchParams.get('fieldName'));

  useEffect(() => {
    form.setFieldsValue({
      entityType: urlEntityType,
      entityId: urlEntityId,
      fieldName: urlFieldName,
    });
  }, [form, urlEntityId, urlEntityType, urlFieldName]);

  const listParams = useMemo<FieldChangeLogListParams>(
    () => ({
      entityType: urlEntityType,
      entityId: urlEntityId,
      fieldName: urlFieldName,
      ...extraFilters,
      page,
      pageSize,
    }),
    [extraFilters, page, pageSize, urlEntityId, urlEntityType, urlFieldName],
  );

  const query = useQuery({
    queryKey: loggingKeys.fieldChanges(listParams),
    queryFn: ({ signal }) => loggingApi.listFieldChanges(listParams, signal),
    placeholderData: keepPreviousData,
  });

  const handleSearch = (values: FieldChangeSearchValues) => {
    const { fromUtc, toUtc } = toIsoRange(values.range);
    setPage(1);
    setExtraFilters({
      operation: values.operation,
      traceId: cleanText(values.traceId),
      fromUtc,
      toUtc,
    });
    const sp = new URLSearchParams();
    const et = cleanText(values.entityType);
    const ei = cleanText(values.entityId);
    const fn = cleanText(values.fieldName);
    if (et) sp.set('entityType', et);
    if (ei) sp.set('entityId', ei);
    if (fn) sp.set('fieldName', fn);
    setSearchParams(sp, { replace: true });
  };

  const handleReset = () => {
    form.resetFields();
    setPage(1);
    setExtraFilters({});
    setSearchParams(new URLSearchParams(), { replace: true });
  };

  const columns = useMemo<TableColumnsType<FieldChangeLogDto>>(
    () => [
      {
        title: t('logging.colTime'),
        dataIndex: 'createdAtUtc',
        key: 'createdAtUtc',
        width: 176,
        render: (v: string) => formatDateTime(v),
      },
      {
        title: t('logging.colEntity'),
        dataIndex: 'entityType',
        key: 'entityType',
        width: 190,
        render: (v: string, row) => (
          <div>
            <Typography.Text strong>{v}</Typography.Text>
            <div>
              <Typography.Text type="secondary" style={{ fontSize: 12 }}>
                {row.entityId}
              </Typography.Text>
            </div>
          </div>
        ),
      },
      {
        title: t('logging.colField'),
        dataIndex: 'fieldName',
        key: 'fieldName',
        width: 160,
        render: (v: string, row) => (
          <div>
            <Typography.Text code>{v}</Typography.Text>
            {row.fieldDisplayName ? (
              <div>
                <Typography.Text type="secondary" style={{ fontSize: 12 }}>
                  {row.fieldDisplayName}
                </Typography.Text>
              </div>
            ) : null}
          </div>
        ),
      },
      {
        title: t('logging.colOperation'),
        dataIndex: 'operation',
        key: 'operation',
        width: 108,
        render: (v: string) => <DataOperationTag operation={v} />,
      },
      {
        title: t('logging.colBeforeValue'),
        dataIndex: 'beforeValue',
        key: 'beforeValue',
        width: 200,
        ellipsis: true,
        render: (v: string | null) =>
          v ?? <Typography.Text type="secondary">{t('logging.emptyNull')}</Typography.Text>,
      },
      {
        title: t('logging.colAfterValue'),
        dataIndex: 'afterValue',
        key: 'afterValue',
        width: 200,
        ellipsis: true,
        render: (v: string | null) =>
          v ?? <Typography.Text type="secondary">{t('logging.emptyNull')}</Typography.Text>,
      },
      {
        title: t('logging.colActor'),
        dataIndex: 'actorName',
        key: 'actorName',
        width: 120,
        render: (v: string | null) => v || '-',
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
        width: 90,
        fixed: 'right',
        render: (_, row) => (
          <Button type="link" size="small" onClick={() => setDetail(row)}>
            {t('logging.viewDetail')}
          </Button>
        ),
      },
    ],
    [formatDateTime, t],
  );

  return (
    <PageContainer title={t('logging.fieldChangesTitle')} subTitle={t('logging.fieldChangesSubtitle')}>
      <div style={{ display: 'flex', flexDirection: 'column', gap: 16 }}>
        <SearchForm<FieldChangeSearchValues>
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
              <Form.Item name="fieldName" label={t('logging.colField')}>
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
            </>
          }
          advancedFields={
            <>
              <Form.Item name="actorName" label={t('logging.colActor')}>
                <Input allowClear />
              </Form.Item>
              <Form.Item name="traceId" label={t('logging.colTraceId')}>
                <Input allowClear />
              </Form.Item>
              <Form.Item name="range" label={t('logging.filterTimeRange')}>
                <DatePicker.RangePicker showTime style={{ width: '100%' }} />
              </Form.Item>
            </>
          }
        />

        <AdminTable<FieldChangeLogDto>
          tableKey="logging-field-changes"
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
          scrollX={1420}
        />
      </div>

      <LogDetailDrawer
        open={Boolean(detail)}
        title={t('logging.fieldChangesDetailTitle')}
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
                { key: 'field', label: t('logging.colField'), value: `${detail.fieldName}${detail.fieldDisplayName ? ` (${detail.fieldDisplayName})` : ''}`, span: 2 },
                { key: 'actor', label: t('logging.colActor'), value: detail.actorName },
                { key: 'ip', label: t('logging.colClientIp'), value: detail.clientIp },
                { key: 'before', label: t('logging.colBeforeValue'), value: <JsonCodeBlock value={detail.beforeValue} maxHeight={180} />, span: 2 },
                { key: 'after', label: t('logging.colAfterValue'), value: <JsonCodeBlock value={detail.afterValue} maxHeight={180} />, span: 2 },
              ]
            : []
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
