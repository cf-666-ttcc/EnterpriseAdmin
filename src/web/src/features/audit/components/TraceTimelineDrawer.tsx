import React from 'react';
import {
  Drawer,
  Empty,
  Space,
  Spin,
  Tag,
  Timeline,
  Typography,
} from 'antd';
import { useQuery } from '@tanstack/react-query';
import { useDisplayFormat } from '@/app/providers/UserPreferencesContext';
import { useI18n } from '@/shared/i18n';
import { auditApi } from '../api';
import { structuredLogsKeys } from '../api/queryKeys';
import type { TraceTimelineEntryDto } from '../types';

export interface TraceTimelineDrawerProps {
  traceId: string | null;
  onClose: () => void;
}

const CATEGORY_COLORS = new Map<string, string>([
  ['login', 'cyan'],
  ['operation', 'blue'],
  ['exception', 'error'],
  ['diff', 'purple'],
  ['message', 'geekblue'],
  ['request', 'default'],
  ['event', 'gold'],
  ['file', 'green'],
]);

function getDotColor(entry: TraceTimelineEntryDto): string {
  if (entry.category === 'exception') return 'red';
  const lower = (entry.status || '').toLowerCase();
  if (lower.includes('fail') || lower.includes('error') || lower.includes('denied') || lower.includes('locked')) {
    return 'red';
  }
  if (lower.startsWith('5')) return 'red';
  if (lower.startsWith('4')) return 'orange';
  return 'blue';
}

export const TraceTimelineDrawer: React.FC<TraceTimelineDrawerProps> = ({ traceId, onClose }) => {
  const { t } = useI18n();
  const { formatDateTime } = useDisplayFormat();
  const trimmed = traceId?.trim() || null;

  const query = useQuery({
    queryKey: structuredLogsKeys.traceTimeline(trimmed),
    queryFn: ({ signal }) => auditApi.getTraceTimeline(trimmed!, signal),
    enabled: Boolean(trimmed),
  });

  const data = query.data;

  return (
    <Drawer
      title={t('audit.logs.traceTimelineTitle')}
      open={Boolean(trimmed)}
      onClose={onClose}
      size="large"
      destroyOnHidden
    >
      {trimmed && (
        <Space orientation="vertical" size={16} style={{ width: '100%' }}>
          <Space wrap>
            <Typography.Text strong>{t('audit.detailTraceId')}</Typography.Text>
            <Typography.Text code copyable>
              {trimmed}
            </Typography.Text>
            {data && (
              <Tag color="processing">
                {t('audit.logs.traceTimelineTotal', { count: data.totalCount })}
              </Tag>
            )}
          </Space>

          {data?.countsByCategory && Object.keys(data.countsByCategory).length > 0 && (
            <Space wrap size={[6, 6]}>
              {Object.entries(data.countsByCategory).map(([cat, count]) => (
                <Tag key={cat} color={CATEGORY_COLORS.get(cat) ?? 'default'}>
                  {t(`audit.logs.traceCategory.${cat}` as never, { defaultValue: cat })}: {count}
                </Tag>
              ))}
            </Space>
          )}

          {query.isLoading ? (
            <div style={{ textAlign: 'center', padding: 32 }}>
              <Spin />
            </div>
          ) : !data || data.entries.length === 0 ? (
            <Empty description={t('audit.logs.traceTimelineEmpty')} />
          ) : (
            <Timeline
              items={data.entries.map((entry) => ({
                key: `${entry.category}-${entry.id}`,
                color: getDotColor(entry),
                content: (
                  <Space orientation="vertical" size={2} style={{ width: '100%' }}>
                    <Space wrap size={6}>
                      <Tag color={CATEGORY_COLORS.get(entry.category) ?? 'default'}>
                        {t(`audit.logs.traceCategory.${entry.category}` as never, {
                          defaultValue: entry.category,
                        })}
                      </Tag>
                      <Typography.Text strong>{entry.title}</Typography.Text>
                      <Tag>{entry.status}</Tag>
                      {entry.durationMs !== null && entry.durationMs !== undefined && (
                        <Typography.Text type="secondary" style={{ fontSize: 12 }}>
                          {t('audit.logs.durationMsValue', { ms: entry.durationMs })}
                        </Typography.Text>
                      )}
                    </Space>
                    <Space wrap size={12}>
                      <Typography.Text type="secondary" style={{ fontSize: 12 }}>
                        {formatDateTime(entry.createdAtUtc)}
                      </Typography.Text>
                      {entry.actorName && (
                        <Typography.Text type="secondary" style={{ fontSize: 12 }}>
                          {entry.actorName}
                        </Typography.Text>
                      )}
                    </Space>
                    {entry.summary && (
                      <Typography.Paragraph
                        type="secondary"
                        style={{ marginBottom: 0, fontSize: 12, wordBreak: 'break-word' }}
                        ellipsis={{ rows: 3, expandable: true }}
                      >
                        {entry.summary}
                      </Typography.Paragraph>
                    )}
                  </Space>
                ),
              }))}
            />
          )}
        </Space>
      )}
    </Drawer>
  );
};
