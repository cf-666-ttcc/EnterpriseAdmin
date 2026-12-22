import React, { useEffect, useMemo, useState } from 'react';
import { PageContainer } from '@ant-design/pro-components/layout';
import { Alert, Button, Card, DatePicker, Empty, Form, Input, InputNumber, Spin } from 'antd';
import { RobotOutlined } from '@ant-design/icons';
import { useQuery } from '@tanstack/react-query';
import { useSearchParams } from 'react-router-dom';
import { useAgentCopilot, useRegisterAgentContext } from '@/shared/agent/context';
import { SearchForm } from '@/shared/components/SearchForm';
import { useI18n } from '@/shared/i18n';
import { loggingApi } from '../api';
import { loggingKeys } from '../api/queryKeys';
import { CorrelationView } from '../components/TraceCorrelationDrawer';
import type { CorrelationTarget, LogCorrelationParams } from '../types';
import { cleanText, toIsoRange, type DateRangeValue } from '../utils/filterUtils';

interface CorrelationFormValues {
  traceId?: string;
  userId?: string;
  sessionId?: string;
  clientIp?: string;
  range?: DateRangeValue;
  maxItems?: number;
}

export const LogCorrelationPage: React.FC = () => {
  const { t } = useI18n();
  const copilot = useAgentCopilot();
  const [searchParams, setSearchParams] = useSearchParams();
  const [form] = Form.useForm<CorrelationFormValues>();
  const [extraParams, setExtraParams] = useState<{
    fromUtc?: string;
    toUtc?: string;
    limit: number;
  }>({ limit: 200 });

  const urlTraceId = cleanText(searchParams.get('traceId'));
  const urlUserId = cleanText(searchParams.get('userId'));
  const urlSessionId = cleanText(searchParams.get('sessionId'));
  const urlClientIp = cleanText(searchParams.get('clientIp'));

  useEffect(() => {
    form.setFieldsValue({
      traceId: urlTraceId,
      userId: urlUserId,
      sessionId: urlSessionId,
      clientIp: urlClientIp,
      maxItems: extraParams.limit,
    });
  }, [extraParams.limit, form, urlClientIp, urlSessionId, urlTraceId, urlUserId]);

  const queryParams = useMemo<LogCorrelationParams>(
    () => ({
      traceId: urlTraceId,
      userId: urlUserId,
      sessionId: urlSessionId,
      clientIp: urlClientIp,
      fromUtc: extraParams.fromUtc,
      toUtc: extraParams.toUtc,
      limit: extraParams.limit,
    }),
    [extraParams.fromUtc, extraParams.limit, extraParams.toUtc, urlClientIp, urlSessionId, urlTraceId, urlUserId],
  );

  const hasDimension = Boolean(
    queryParams.traceId || queryParams.userId || queryParams.sessionId || queryParams.clientIp,
  );

  useRegisterAgentContext(
    useMemo(() => {
      if (urlTraceId) {
        return {
          moduleKey: 'logging',
          routePath: '/logging/correlation',
          entityType: 'TraceId',
          entityId: urlTraceId,
          title: t('logging.tracePrefix', { trace: urlTraceId }),
        };
      }
      if (urlClientIp) {
        return {
          moduleKey: 'logging',
          routePath: '/logging/correlation',
          entityType: 'ClientIp',
          entityId: urlClientIp,
          title: t('logging.ipPrefix', { ip: urlClientIp }),
        };
      }
      return {
        moduleKey: 'logging',
        routePath: '/logging/correlation',
        title: t('logging.correlationTitle'),
      };
    }, [t, urlClientIp, urlTraceId]),
  );

  const correlationQuery = useQuery({
    queryKey: loggingKeys.correlate(queryParams),
    queryFn: ({ signal }) => loggingApi.correlate(queryParams, signal),
    enabled: hasDimension,
  });

  const handleSearch = (values: CorrelationFormValues) => {
    const { fromUtc, toUtc } = toIsoRange(values.range);
    setExtraParams({ fromUtc, toUtc, limit: values.maxItems ?? 200 });
    const sp = new URLSearchParams();
    const traceId = cleanText(values.traceId);
    const userId = cleanText(values.userId);
    const sessionId = cleanText(values.sessionId);
    const clientIp = cleanText(values.clientIp);
    if (traceId) sp.set('traceId', traceId);
    if (userId) sp.set('userId', userId);
    if (sessionId) sp.set('sessionId', sessionId);
    if (clientIp) sp.set('clientIp', clientIp);
    setSearchParams(sp, { replace: true });
  };

  const handleReset = () => {
    form.resetFields();
    setExtraParams({ limit: 200 });
    setSearchParams(new URLSearchParams(), { replace: true });
  };

  const handlePivot = (target: CorrelationTarget) => {
    const sp = new URLSearchParams();
    if (target.traceId) sp.set('traceId', target.traceId);
    if (target.userId) sp.set('userId', target.userId);
    if (target.sessionId) sp.set('sessionId', target.sessionId);
    if (target.clientIp) sp.set('clientIp', target.clientIp);
    setSearchParams(sp);
  };

  const primaryFields = useMemo(
    () => (
      <>
        <Form.Item name="traceId" label={t('logging.colTraceId')}>
          <Input allowClear placeholder={t('logging.placeholderTraceId')} />
        </Form.Item>
        <Form.Item name="clientIp" label={t('logging.colClientIp')}>
          <Input allowClear placeholder={t('logging.placeholderClientIp')} />
        </Form.Item>
        <Form.Item name="userId" label={t('logging.filterUserId')}>
          <Input allowClear placeholder={t('logging.placeholderUuid')} />
        </Form.Item>
        <Form.Item name="sessionId" label={t('logging.filterSessionId')}>
          <Input allowClear placeholder={t('logging.placeholderUuid')} />
        </Form.Item>
      </>
    ),
    [t],
  );

  const advancedFields = useMemo(
    () => (
      <>
        <Form.Item name="range" label={t('logging.filterTimeRange')}>
          <DatePicker.RangePicker showTime style={{ width: '100%' }} />
        </Form.Item>
        <Form.Item name="maxItems" label={t('logging.filterMaxItems')}>
          <InputNumber min={10} max={500} style={{ width: '100%' }} />
        </Form.Item>
      </>
    ),
    [t],
  );

  return (
    <PageContainer
      title={t('logging.correlationTitle')}
      subTitle={t('logging.correlationSubtitle')}
      extra={
        copilot ? (
          <Button
            icon={<RobotOutlined />}
            onClick={() => {
              const prompt = urlTraceId
                ? t('logging.aiExplainTracePrompt', { traceId: urlTraceId })
                : urlClientIp
                  ? t('logging.aiExplainIpPrompt', { clientIp: urlClientIp })
                  : t('logging.aiLogHealthTriagePrompt');
              copilot.openCopilot({
                agentSlug: 'log-analyst',
                prompt,
                autoSend: true,
              });
            }}
          >
            {hasDimension ? t('logging.aiExplainCorrelation') : t('logging.aiLogHealthTriage')}
          </Button>
        ) : null
      }
    >
      <div style={{ display: 'flex', flexDirection: 'column', gap: 16 }}>
        <SearchForm<CorrelationFormValues>
          form={form}
          onSearch={handleSearch}
          onReset={handleReset}
          primaryFields={primaryFields}
          advancedFields={advancedFields}
          loading={correlationQuery.isFetching}
        />

        {!hasDimension ? (
          <Card>
            <Empty description={t('logging.correlationPrompt')} />
          </Card>
        ) : correlationQuery.isLoading ? (
          <Card>
            <div style={{ textAlign: 'center', padding: 48 }}>
              <Spin />
            </div>
          </Card>
        ) : correlationQuery.isError ? (
          <Alert
            type="error"
            showIcon
            title={t('logging.loadError')}
            description={
              correlationQuery.error instanceof Error ? correlationQuery.error.message : undefined
            }
          />
        ) : correlationQuery.data ? (
          <CorrelationView result={correlationQuery.data} onCorrelate={handlePivot} />
        ) : null}
      </div>
    </PageContainer>
  );
};
