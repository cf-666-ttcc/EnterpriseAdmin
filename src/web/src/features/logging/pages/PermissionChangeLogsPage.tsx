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
import { useDisplayFormat } from '@/app/providers/UserPreferencesContext';
import { AdminTable } from '@/shared/components/AdminTable';
import { SearchForm } from '@/shared/components/SearchForm';
import { useI18n } from '@/shared/i18n';
import { loggingApi } from '../api';
import { loggingKeys } from '../api/queryKeys';
import { DataOperationTag, JsonCodeBlock, TraceLink } from '../components/LogBadges';
import { LogDetailDrawer } from '../components/LogDetailDrawer';
import { TraceCorrelationDrawer } from '../components/TraceCorrelationDrawer';
import type {
  CorrelationTarget,
  PermissionChangeLogDto,
  PermissionChangeLogListParams,
} from '../types';
import { cleanText, toIsoRange, type DateRangeValue } from '../utils/filterUtils';

interface PermissionChangeSearchValues {
  changeCategory?: string;
  operation?: string;
  targetType?: string;
  permissionCode?: string;
  actorName?: string;
  traceId?: string;
  range?: DateRangeValue;
}

const EMPTY_ROWS: PermissionChangeLogDto[] = [];

export const PermissionChangeLogsPage: React.FC = () => {
  const { t } = useI18n();
  const { formatDateTime } = useDisplayFormat();
  const [form] = Form.useForm<PermissionChangeSearchValues>();
  const [page, setPage] = useState(1);
  const [pageSize, setPageSize] = useState(20);
  const [filters, setFilters] = useState<Omit<PermissionChangeLogListParams, 'page' | 'pageSize'>>(
    {},
  );
  const [detail, setDetail] = useState<PermissionChangeLogDto | null>(null);
  const [corrTarget, setCorrTarget] = useState<CorrelationTarget | null>(null);

  const listParams = useMemo<PermissionChangeLogListParams>(
    () => ({ ...filters, page, pageSize }),
    [filters, page, pageSize],
  );

  const query = useQuery({
    queryKey: loggingKeys.permissionChanges(listParams),
    queryFn: ({ signal }) => loggingApi.listPermissionChanges(listParams, signal),
    placeholderData: keepPreviousData,
  });

  const handleSearch = (values: PermissionChangeSearchValues) => {
    const { fromUtc, toUtc } = toIsoRange(values.range);
    setPage(1);
    setFilters({
      changeCategory: values.changeCategory,
      operation: values.operation,
      targetType: cleanText(values.targetType),
      permissionCode: cleanText(values.permissionCode),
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

  const columns = useMemo<TableColumnsType<PermissionChangeLogDto>>(
    () => [
      {
        title: t('logging.colTime'),
        dataIndex: 'createdAtUtc',
        key: 'createdAtUtc',
        width: 176,
        render: (v: string) => formatDateTime(v),
      },
      {
        title: t('logging.colChangeCategory'),
        dataIndex: 'changeCategory',
        key: 'changeCategory',
        width: 150,
        render: (v: string) => <Tag color="magenta">{v}</Tag>,
      },
      {
        title: t('logging.colOperation'),
        dataIndex: 'operation',
        key: 'operation',
        width: 110,
        render: (v: string) => <DataOperationTag operation={v} />,
      },
      {
        title: t('logging.colTarget'),
        key: 'target',
        width: 210,
        render: (_, row) => (
          <div>
            <Typography.Text strong>{row.targetName || row.targetId}</Typography.Text>
            <div>
              <Typography.Text type="secondary" style={{ fontSize: 12 }}>
                {row.targetType} · {row.targetId}
              </Typography.Text>
            </div>
          </div>
        ),
      },
      {
        title: t('logging.colPermissionCode'),
        dataIndex: 'permissionCode',
        key: 'permissionCode',
        width: 170,
        render: (v: string | null) => (v ? <Typography.Text code>{v}</Typography.Text> : '-'),
      },
      {
        title: t('logging.colScopeDiff'),
        key: 'scopeDiff',
        width: 180,
        render: (_, row) =>
          row.scopeBefore || row.scopeAfter ? (
            <span>
              {row.scopeBefore ?? '-'} → {row.scopeAfter ?? '-'}
            </span>
          ) : (
            '-'
          ),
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
    <PageContainer
      title={t('logging.permissionChangesTitle')}
      subTitle={t('logging.permissionChangesSubtitle')}
    >
      <div style={{ display: 'flex', flexDirection: 'column', gap: 16 }}>
        <SearchForm<PermissionChangeSearchValues>
          form={form}
          onSearch={handleSearch}
          onReset={handleReset}
          loading={query.isFetching}
          primaryFields={
            <>
              <Form.Item name="changeCategory" label={t('logging.colChangeCategory')}>
                <Select
                  allowClear
                  options={[
                    'Role',
                    'RoleGrant',
                    'UserRole',
                    'Menu',
                    'DataScope',
                  ].map((v) => ({ label: v, value: v }))}
                />
              </Form.Item>
              <Form.Item name="permissionCode" label={t('logging.colPermissionCode')}>
                <Input allowClear />
              </Form.Item>
              <Form.Item name="actorName" label={t('logging.colActor')}>
                <Input allowClear />
              </Form.Item>
              <Form.Item name="traceId" label={t('logging.colTraceId')}>
                <Input allowClear />
              </Form.Item>
            </>
          }
          advancedFields={
            <>
              <Form.Item name="operation" label={t('logging.colOperation')}>
                <Select
                  allowClear
                  options={['Insert', 'Update', 'Delete'].map((v) => ({
                    label: t(`logging.op.${v}`),
                    value: v,
                  }))}
                />
              </Form.Item>
              <Form.Item name="targetType" label={t('logging.colTarget')}>
                <Input allowClear />
              </Form.Item>
              <Form.Item name="range" label={t('logging.filterTimeRange')}>
                <DatePicker.RangePicker showTime style={{ width: '100%' }} />
              </Form.Item>
            </>
          }
        />

        <AdminTable<PermissionChangeLogDto>
          tableKey="logging-permission-changes"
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
          scrollX={1380}
        />
      </div>

      <LogDetailDrawer
        open={Boolean(detail)}
        title={t('logging.permissionChangesDetailTitle')}
        traceId={detail?.traceId}
        onClose={() => setDetail(null)}
        onCorrelate={setCorrTarget}
        fields={
          detail
            ? [
                { key: 'time', label: t('logging.colTime'), value: formatDateTime(detail.createdAtUtc) },
                { key: 'cat', label: t('logging.colChangeCategory'), value: detail.changeCategory },
                { key: 'op', label: t('logging.colOperation'), value: <DataOperationTag operation={detail.operation} /> },
                { key: 'perm', label: t('logging.colPermissionCode'), value: detail.permissionCode },
                { key: 'target', label: t('logging.colTarget'), value: `${detail.targetType} / ${detail.targetName || detail.targetId}`, span: 2 },
                { key: 'scope', label: t('logging.colScopeDiff'), value: `${detail.scopeBefore ?? '-'} → ${detail.scopeAfter ?? '-'}`, span: 2 },
                { key: 'actor', label: t('logging.colActor'), value: detail.actorName },
                { key: 'ip', label: t('logging.colClientIp'), value: detail.clientIp },
              ]
            : []
        }
        extra={
          detail && (detail.beforeJson || detail.afterJson) ? (
            <Space direction="vertical" size={12} style={{ width: '100%' }}>
              {detail.beforeJson ? (
                <Card size="small" title={t('logging.colBeforeValue')}>
                  <JsonCodeBlock value={detail.beforeJson} maxHeight={220} />
                </Card>
              ) : null}
              {detail.afterJson ? (
                <Card size="small" title={t('logging.colAfterValue')}>
                  <JsonCodeBlock value={detail.afterJson} maxHeight={220} />
                </Card>
              ) : null}
            </Space>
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
