import React from 'react';
import { Card, Col, Row, Typography } from 'antd';
import { useI18n } from '@/shared/i18n';
import { SignalStatusTag } from './SignalStatusTag';
import type { ExternalSourcesSummaryDto } from '../types';

export interface UnconfiguredSourcesCardProps {
  sources: ExternalSourcesSummaryDto;
}

export const UnconfiguredSourcesCard: React.FC<UnconfiguredSourcesCardProps> = ({ sources }) => {
  const { t } = useI18n();

  return (
    <Card title={t('monitoring.sectionUnconfigured')}>
      <Row gutter={[16, 16]}>
        <Col xs={24} md={8}>
          <Card
            size="small"
            title={t('monitoring.historySourceTitle')}
            extra={<SignalStatusTag status={sources.historyQueryStatus} />}
          >
            <Typography.Paragraph type="secondary" style={{ marginBottom: 0 }}>
              {sources.historyQueryNote}
            </Typography.Paragraph>
          </Card>
        </Col>
        <Col xs={24} md={8}>
          <Card
            size="small"
            title={t('monitoring.hostMetricsTitle')}
            extra={<SignalStatusTag status={sources.hostMetricsStatus} />}
          >
            <Typography.Paragraph type="secondary" style={{ marginBottom: 0 }}>
              {sources.hostMetricsNote}
            </Typography.Paragraph>
          </Card>
        </Col>
        <Col xs={24} md={8}>
          <Card
            size="small"
            title={t('monitoring.dbResourceTitle')}
            extra={<SignalStatusTag status={sources.dbResourceMetricsStatus} />}
          >
            <Typography.Paragraph type="secondary" style={{ marginBottom: 0 }}>
              {sources.dbResourceMetricsNote}
            </Typography.Paragraph>
          </Card>
        </Col>
      </Row>
    </Card>
  );
};
