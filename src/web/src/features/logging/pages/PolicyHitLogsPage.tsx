import React, { useMemo, useState } from 'react';
import { PageContainer } from '@ant-design/pro-components/layout';
import {
  Button,
  DatePicker,
  Form,
  Input,
  Select,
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
import { HttpMethodTag, PolicyDecisionTag, TraceLink } from '../components/LogBadges';
import { LogDetailDrawer } from '../components/LogDetailDrawer';
import { TraceCorrelationDrawer } from '../components/TraceCorrelationDrawer';
import type { CorrelationTarget, PolicyHitLogDto, PolicyHitLogListParams } from '../types';
import { cleanText, toIsoRange, type DateRangeValue } from '../utils/filterUtils';

interface PolicyHitSearchValues {
  policyType?: string;
  decision?: string;
  policyName?: string;
  actorName?: string;
  clientIp?: string;
  traceId?: string;
  range?: DateRangeValue;
}

const EMPTY_ROWS: PolicyHitLogDto[] = [];

export const PolicyHitLogsPage: React.FC = () => {
  const { t } = useI18n();
  const { formatDateTime } = useDisplayFormat();
  const [form] = Form.useForm<PolicyHitSearchValues>();
  const [page, setPage] = useState(1);
  const [pageSize, setPageSize] = useState(20);
  const [filters, setFilters] = useState<Omit<PolicyHitLogListParams, 'page' | 'pageSize'>>({});
  const [detail, setDetail] = useState<PolicyHitLogDto | null>(null);
  const [corrTarget, setCorrTarget] = useState<CorrelationTarget | null>(null);

  const listParams = useMemo<PolicyHitLogListParams>(
    () => ({ ...filters, page, pageSize }),
    [filters, page, pageSize],
  );

  const query = useQuery({
    queryKey: loggingKeys.policyHits(listParams),
    queryFn: ({ signal }) => loggingApi.listPolicyHits(listParams, signal),
    placeholderData: keepPreviousData,
  });

  const handleSearch = (values: PolicyHitSearchValues) => {
    const { fromUtc, toUtc } = toIsoRange(values.range);
    setPage(1);
    setFilters({
      policyType: values.policyType,
      decision: values.decision,
      policyName: cleanText(values.policyName),
      clientIp: cleanText(values.clientIp),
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

  const columns = useMemo<TableColumnsType<PolicyHitLogDto>>(
    () => [
      {
        title: t('logging.colTime'),
        dataIndex: 'createdAtUtc',
        key: 'createdAtUtc',
        width: 176,
        render: (v: string) => formatDateTime(v),
      },
      {
        title: t('logging.colDecision'),
        dataIndex: 'decision',
        key: 'decision',
        width: 100,
        render: (v: string) => <PolicyDecisionTag decision={v} />,
      },
      {
        title: t('logging.colPolicyType'),
        dataIndex: 'policyType',
        key: 'policyType',
        width: 150,
        render: (v: string) => <Tag color="gold">{v}</Tag>,
      },
      {
        title: t('logging.colPolicyName'),
        dataIndex: 'policyName',
        key: 'policyName',
        width: 210,
        ellipsis: true,
        render: (v: string, row) => (
          <div>
            <Typography.Text strong>{v}</Typography.Text>
            {row.denyReasonCode ? (
              <div>
                <Typography.Text type="danger" style={{ fontSize: 12 }}>
                  {row.denyReasonCode}
                </Typography.Text>
              </div>
            ) : null}
          </div>
        ),
      },
      {
        title: t('logging.colDataScope'),
        key: 'dataScope',
        width: 170,
        render: (_, row) =>
          row.dataScopeType ? (
            <span>
              <Tag>{row.dataScopeType}</Tag>
              {row.allowedDepartmentCount !== null && row.allowedDepartmentCount !== undefined
                ? `(${row.allowedDepartmentCount})`
                : ''}
            </span>
          ) : (
            row.matchedPermission || row.requiredPermissions || '-'
          ),
      },
      {
        title: t('logging.colEndpoint'),
        key: 'endpoint',
        width: 220,
        ellipsis: true,
        render: (_, row) =>
          row.requestPath ? (
            <span>
              <HttpMethodTag method={row.httpMethod} />
              <Typography.Text code>{row.requestPath}</Typography.Text>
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
    <PageContainer title={t('logging.policyHitsTitle')} subTitle={t('logging.policyHitsSubtitle')}>
      <div style={{ display: 'flex', flexDirection: 'column', gap: 16 }}>
        <SearchForm<PolicyHitSearchValues>
          form={form}
          onSearch={handleSearch}
          onReset={handleReset}
          loading={query.isFetching}
          primaryFields={
            <>
              <Form.Item name="policyType" label={t('logging.colPolicyType')}>
                <Select
                  allowClear
                  options={[
                    'Permission',
                    'DataScope',
                    'IpAllowlist',
                    'MaintenanceMode',
                    'Csrf',
                    'MustChangePassword',
                    'ModuleState',
                  ].map((v) => ({ label: v, value: v }))}
                />
              </Form.Item>
              <Form.Item name="decision" label={t('logging.colDecision')}>
                <Select
                  allowClear
                  options={[
                    { label: t('logging.decision.allow'), value: 'Allow' },
                    { label: t('logging.decision.deny'), value: 'Deny' },
                  ]}
                />
              </Form.Item>
              <Form.Item name="policyName" label={t('logging.colPolicyName')}>
                <Input allowClear />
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
              <Form.Item name="clientIp" label={t('logging.colClientIp')}>
                <Input allowClear />
              </Form.Item>
              <Form.Item name="range" label={t('logging.filterTimeRange')}>
                <DatePicker.RangePicker showTime style={{ width: '100%' }} />
              </Form.Item>
            </>
          }
        />

        <AdminTable<PolicyHitLogDto>
          tableKey="logging-policy-hits"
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
        title={t('logging.policyHitsDetailTitle')}
        traceId={detail?.traceId}
        onClose={() => setDetail(null)}
        onCorrelate={setCorrTarget}
        fields={
          detail
            ? [
                { key: 'time', label: t('logging.colTime'), value: formatDateTime(detail.createdAtUtc) },
                { key: 'decision', label: t('logging.colDecision'), value: <PolicyDecisionTag decision={detail.decision} /> },
                { key: 'type', label: t('logging.colPolicyType'), value: detail.policyType },
                { key: 'name', label: t('logging.colPolicyName'), value: detail.policyName },
                { key: 'reqPerm', label: t('logging.colRequiredPermissions'), value: detail.requiredPermissions },
                { key: 'matchPerm', label: t('logging.colMatchedPermission'), value: detail.matchedPermission },
                { key: 'scope', label: t('logging.colDataScope'), value: detail.dataScopeType },
                { key: 'depts', label: t('logging.colAllowedDepts'), value: detail.allowedDepartmentCount ?? '-' },
                { key: 'deny', label: t('logging.colFailureCode'), value: detail.denyReasonCode },
                { key: 'resource', label: t('logging.colResource'), value: detail.resourceType ? `${detail.resourceType}${detail.resourceId ? ` / ${detail.resourceId}` : ''}` : '-' },
                { key: 'endpoint', label: t('logging.colEndpoint'), value: `${detail.httpMethod ?? ''} ${detail.requestPath ?? ''}`.trim() || '-', span: 2 },
                { key: 'actor', label: t('logging.colActor'), value: detail.actorName },
                { key: 'ip', label: t('logging.colClientIp'), value: detail.clientIp },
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
