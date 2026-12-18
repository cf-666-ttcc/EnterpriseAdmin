import React from 'react';
import { Card, Col, Progress, Row, Space, Statistic, Tag, Typography } from 'antd';
import {
  ClusterOutlined,
  DashboardOutlined,
  DatabaseOutlined,
  SafetyCertificateOutlined,
} from '@ant-design/icons';
import { useI18n } from '@/shared/i18n';
import type { CacheBackendStatsDto } from '../types';

export interface CacheOverviewCardsProps {
  backend?: CacheBackendStatsDto;
  loading?: boolean;
}

function formatEstimatedSize(bytes: number): string {
  if (bytes < 1024) return `${bytes} B`;
  const kb = bytes / 1024;
  if (kb < 1024) return `${kb.toFixed(1)} KB`;
  const mb = kb / 1024;
  return `${mb.toFixed(2)} MB`;
}

export const CacheOverviewCards: React.FC<CacheOverviewCardsProps> = ({ backend, loading }) => {
  const { t } = useI18n();

  const limitBytes = backend ? backend.memorySizeLimitMb * 1024 * 1024 : 0;
  const usedBytes = backend?.currentEstimatedSizeBytes;
  const usedPercent =
    usedBytes !== null && usedBytes !== undefined && limitBytes > 0
      ? Math.min(100, Math.round((usedBytes / limitBytes) * 1000) / 10)
      : 0;

  return (
    <Row gutter={[16, 16]}>
      <Col xs={24} sm={12} xl={6}>
        <Card loading={loading} size="small" data-testid="cache-card-provider">
          <Space orientation="vertical" size={6} style={{ width: '100%' }}>
            <Space size={6}>
              <ClusterOutlined />
              <Typography.Text type="secondary">{t('cache.cardProvider')}</Typography.Text>
            </Space>
            <Space size={8} wrap>
              <Typography.Title level={4} style={{ margin: 0 }}>
                {backend?.provider ?? '-'}
              </Typography.Title>
              {backend && (
                <Tag color={backend.isDistributed ? 'purple' : 'blue'}>
                  {backend.isDistributed
                    ? t('cache.cardProviderDistributed')
                    : t('cache.cardProviderInMemory')}
                </Tag>
              )}
            </Space>
            <Typography.Text type="secondary" style={{ fontSize: 12 }}>
              {t('cache.cardDefaultTtl', { minutes: backend?.defaultExpirationMinutes ?? 5 })}
            </Typography.Text>
          </Space>
        </Card>
      </Col>

      <Col xs={24} sm={12} xl={6}>
        <Card loading={loading} size="small" data-testid="cache-card-memory">
          <Space orientation="vertical" size={6} style={{ width: '100%' }}>
            <Space size={6}>
              <DatabaseOutlined />
              <Typography.Text type="secondary">{t('cache.cardMemory')}</Typography.Text>
            </Space>
            {usedBytes !== null && usedBytes !== undefined && backend ? (
              <>
                <Typography.Title level={4} style={{ margin: 0 }}>
                  {formatEstimatedSize(usedBytes)}
                </Typography.Title>
                <Progress
                  percent={usedPercent}
                  size="small"
                  showInfo={false}
                  status={usedPercent >= 90 ? 'exception' : 'active'}
                />
                <Typography.Text type="secondary" style={{ fontSize: 12 }}>
                  {t('cache.cardMemoryUsed', {
                    used: formatEstimatedSize(usedBytes),
                    limit: backend.memorySizeLimitMb,
                  })}
                </Typography.Text>
              </>
            ) : (
              <Typography.Text type="secondary">{t('cache.cardMemoryUnavailable')}</Typography.Text>
            )}
          </Space>
        </Card>
      </Col>

      <Col xs={24} sm={12} xl={6}>
        <Card loading={loading} size="small" data-testid="cache-card-stats">
          <Statistic
            title={
              <Space size={6}>
                <DashboardOutlined />
                <span>{t('cache.cardGlobalStats')}</span>
              </Space>
            }
            value={
              backend?.hitRatioPercent !== null && backend?.hitRatioPercent !== undefined
                ? backend.hitRatioPercent
                : '-'
            }
            suffix={
              backend?.hitRatioPercent !== null && backend?.hitRatioPercent !== undefined ? '%' : ''
            }
          />
          <Space orientation="vertical" size={0} style={{ marginTop: 4 }}>
            <Typography.Text type="secondary" style={{ fontSize: 12 }}>
              {t('cache.cardEntryCount', { count: backend?.currentEntryCount ?? 0 })}
            </Typography.Text>
            <Typography.Text type="secondary" style={{ fontSize: 12 }}>
              {t('cache.cardHitMissSummary', {
                hits: backend?.totalHits ?? 0,
                misses: backend?.totalMisses ?? 0,
              })}
            </Typography.Text>
          </Space>
        </Card>
      </Col>

      <Col xs={24} sm={12} xl={6}>
        <Card loading={loading} size="small" data-testid="cache-card-auth">
          <Space orientation="vertical" size={6} style={{ width: '100%' }}>
            <Space size={6}>
              <SafetyCertificateOutlined />
              <Typography.Text type="secondary">{t('cache.cardAuthState')}</Typography.Text>
            </Space>
            <Typography.Title level={4} style={{ margin: 0 }}>
              {t('cache.cardAuthGeneration', { generation: backend?.authGeneration ?? 0 })}
            </Typography.Title>
            <Typography.Text type="secondary" style={{ fontSize: 12 }}>
              {t('cache.cardAuthTrackedTags', { count: backend?.authTrackedTagCount ?? 0 })}
            </Typography.Text>
          </Space>
        </Card>
      </Col>
    </Row>
  );
};
