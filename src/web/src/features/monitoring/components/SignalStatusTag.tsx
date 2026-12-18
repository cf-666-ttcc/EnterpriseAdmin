import React from 'react';
import { Space, Tag } from 'antd';
import {
  CheckCircleOutlined,
  ClockCircleOutlined,
  CloseCircleOutlined,
  ExclamationCircleOutlined,
  InfoCircleOutlined,
  MinusCircleOutlined,
  QuestionCircleOutlined,
  WarningOutlined,
} from '@ant-design/icons';
import { useI18n } from '@/shared/i18n';
import type { AlertIncidentStatus, SignalSampleStatus } from '../types';

export const SignalStatusTag: React.FC<{
  status: SignalSampleStatus;
  isStale?: boolean;
}> = ({ status, isStale }) => {
  const { t } = useI18n();

  const renderPrimary = () => {
    switch (status) {
      case 'Ok':
        return (
          <Tag color="success" icon={<CheckCircleOutlined />}>
            {t('monitoring.signal.Ok')}
          </Tag>
        );
      case 'NoTraffic':
        return (
          <Tag color="blue" icon={<MinusCircleOutlined />}>
            {t('monitoring.signal.NoTraffic')}
          </Tag>
        );
      case 'Stale':
        return (
          <Tag color="warning" icon={<ClockCircleOutlined />}>
            {t('monitoring.signal.Stale')}
          </Tag>
        );
      case 'Failed':
        return (
          <Tag color="error" icon={<CloseCircleOutlined />}>
            {t('monitoring.signal.Failed')}
          </Tag>
        );
      case 'NotConfigured':
        return (
          <Tag color="default" icon={<InfoCircleOutlined />}>
            {t('monitoring.signal.NotConfigured')}
          </Tag>
        );
      case 'NotCollected':
      default:
        return (
          <Tag color="default" icon={<QuestionCircleOutlined />}>
            {t('monitoring.signal.NotCollected')}
          </Tag>
        );
    }
  };

  return (
    <Space size={4} wrap>
      {renderPrimary()}
      {isStale && status !== 'Stale' && (
        <Tag color="warning" icon={<ClockCircleOutlined />}>
          {t('monitoring.staleBadge')}
        </Tag>
      )}
    </Space>
  );
};

export const AlertStatusTag: React.FC<{ status: AlertIncidentStatus }> = ({ status }) => {
  const { t } = useI18n();
  switch (status) {
    case 'Active':
      return (
        <Tag color="error" icon={<ExclamationCircleOutlined />}>
          {t('monitoring.alertStatus.Active')}
        </Tag>
      );
    case 'Acknowledged':
      return (
        <Tag color="warning" icon={<ClockCircleOutlined />}>
          {t('monitoring.alertStatus.Acknowledged')}
        </Tag>
      );
    case 'Resolved':
      return (
        <Tag color="success" icon={<CheckCircleOutlined />}>
          {t('monitoring.alertStatus.Resolved')}
        </Tag>
      );
  }
};

export const AlertSeverityTag: React.FC<{ severity: string }> = ({ severity }) => {
  const { t } = useI18n();
  switch (severity) {
    case 'Critical':
      return (
        <Tag color="red" icon={<CloseCircleOutlined />}>
          {t('monitoring.severity.Critical')}
        </Tag>
      );
    case 'Warning':
      return (
        <Tag color="orange" icon={<WarningOutlined />}>
          {t('monitoring.severity.Warning')}
        </Tag>
      );
    default:
      return (
        <Tag color="blue" icon={<InfoCircleOutlined />}>
          {t('monitoring.severity.Info')}
        </Tag>
      );
  }
};
