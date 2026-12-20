import React from 'react';
import {
  Alert,
  Card,
  Col,
  Descriptions,
  Row,
  Space,
  Statistic,
  Tag,
  Typography,
} from 'antd';
import {
  CloudSyncOutlined,
  DashboardOutlined,
  DatabaseOutlined,
  FolderOutlined,
} from '@ant-design/icons';
import { useI18n } from '@/shared/i18n';
import { SignalStatusTag } from './SignalStatusTag';
import type {
  BackgroundProcessingSignalDto,
  DependencyProbeDto,
  FileStorageSignalDto,
  ServiceLivenessDto,
} from '../types';

type SampleFooterRenderer = (
  dataSource: string,
  lastSuccessAtUtc: string | null,
  lastAttemptAtUtc: string | null,
  isStale: boolean,
  errorSummary: string | null,
) => React.ReactNode;

export interface ServiceHealthCardsProps {
  service: Pick<
    ServiceLivenessDto,
    'version' | 'edition' | 'uptimeSeconds' | 'startedAtUtc' | 'liveStatus' | 'dataSource'
  >;
  database: Pick<
    DependencyProbeDto,
    | 'status'
    | 'ready'
    | 'durationMs'
    | 'pendingOutageStartedAtUtc'
    | 'dataSource'
    | 'lastSuccessAtUtc'
    | 'lastAttemptAtUtc'
    | 'isStale'
    | 'errorSummary'
  >;
  fileStorage: Pick<
    FileStorageSignalDto,
    | 'status'
    | 'enabled'
    | 'ready'
    | 'provider'
    | 'availableFreeSpaceBytes'
    | 'dataSource'
    | 'lastSuccessAtUtc'
    | 'lastAttemptAtUtc'
    | 'isStale'
    | 'errorSummary'
  >;
  backgroundProcessing: Pick<
    BackgroundProcessingSignalDto,
    | 'status'
    | 'workerState'
    | 'activeServerCount'
    | 'totalWorkers'
    | 'dataSource'
    | 'lastSuccessAtUtc'
    | 'lastAttemptAtUtc'
    | 'isStale'
    | 'errorSummary'
  >;
  formatDateTime: (value: string) => string;
  formatBytes: (bytes: number | null | undefined) => string;
  formatDuration: (seconds: number | null | undefined) => string;
  renderSampleFooter: SampleFooterRenderer;
}

export const ServiceHealthCards: React.FC<ServiceHealthCardsProps> = ({
  service,
  database,
  fileStorage,
  backgroundProcessing,
  formatDateTime,
  formatBytes,
  formatDuration,
  renderSampleFooter,
}) => {
  const { t } = useI18n();

  return (
    <Card title={t('monitoring.sectionService')}>
      <Row gutter={[16, 16]}>
        <Col xs={24} md={12} xl={6}>
          <Card
            size="small"
            title={
              <Space>
                <DashboardOutlined />
                <span>{t('monitoring.cardProcessLive')}</span>
              </Space>
            }
            extra={
              <Tag color={service.liveStatus === 'Healthy' ? 'success' : 'error'}>
                {service.liveStatus === 'Healthy'
                  ? t('monitoring.stateHealthy')
                  : t('monitoring.stateUnhealthy')}
              </Tag>
            }
          >
            <Descriptions column={1} size="small">
              <Descriptions.Item label={t('monitoring.serviceVersion')}>
                {service.version} ({service.edition})
              </Descriptions.Item>
              <Descriptions.Item label={t('monitoring.serviceUptime')}>
                {formatDuration(service.uptimeSeconds)}
              </Descriptions.Item>
              <Descriptions.Item label={t('monitoring.serviceStartedAt')}>
                {formatDateTime(service.startedAtUtc)}
              </Descriptions.Item>
              <Descriptions.Item label={t('monitoring.dataSource')}>
                <Typography.Text code style={{ fontSize: 12 }}>
                  {service.dataSource}
                </Typography.Text>
              </Descriptions.Item>
            </Descriptions>
          </Card>
        </Col>

        <Col xs={24} md={12} xl={6}>
          <Card
            size="small"
            title={
              <Space>
                <DatabaseOutlined />
                <span>{t('monitoring.cardDatabaseReady')}</span>
              </Space>
            }
            extra={<SignalStatusTag status={database.status} isStale={database.isStale} />}
          >
            <Statistic
              value={
                database.ready === true
                  ? t('monitoring.stateReady')
                  : database.ready === false
                    ? t('monitoring.stateNotReady')
                    : t('monitoring.stateUnknown')
              }
              styles={{
                content: {
                  fontSize: 20,
                  color:
                    database.ready === true
                      ? '#3f8600'
                      : database.ready === false
                        ? '#cf1322'
                        : undefined,
                },
              }}
            />
            {database.durationMs !== null && (
              <Typography.Text type="secondary" style={{ fontSize: 12 }}>
                {t('monitoring.probeDurationWithMs', { ms: database.durationMs })}
              </Typography.Text>
            )}
            {database.pendingOutageStartedAtUtc && (
              <Alert
                style={{ marginTop: 8 }}
                type="error"
                showIcon
                title={t('monitoring.pendingDbOutage', {
                  time: formatDateTime(database.pendingOutageStartedAtUtc),
                })}
              />
            )}
            {renderSampleFooter(
              database.dataSource,
              database.lastSuccessAtUtc,
              database.lastAttemptAtUtc,
              database.isStale,
              database.errorSummary,
            )}
          </Card>
        </Col>

        <Col xs={24} md={12} xl={6}>
          <Card
            size="small"
            title={
              <Space>
                <FolderOutlined />
                <span>{t('monitoring.cardFileStorageReady')}</span>
              </Space>
            }
            extra={<SignalStatusTag status={fileStorage.status} isStale={fileStorage.isStale} />}
          >
            <Statistic
              value={
                !fileStorage.enabled
                  ? t('monitoring.stateDisabled')
                  : fileStorage.ready === true
                    ? t('monitoring.stateReady')
                    : fileStorage.ready === false
                      ? t('monitoring.stateNotReady')
                      : t('monitoring.stateUnknown')
              }
              styles={{
                content: {
                  fontSize: 20,
                  color:
                    fileStorage.ready === true
                      ? '#3f8600'
                      : fileStorage.ready === false
                        ? '#cf1322'
                        : undefined,
                },
              }}
            />
            <Typography.Text type="secondary" style={{ fontSize: 12 }}>
              {fileStorage.provider}
              {fileStorage.availableFreeSpaceBytes !== null
                ? ` · ${t('monitoring.storageFreeSpace')}：${formatBytes(fileStorage.availableFreeSpaceBytes)}`
                : ''}
            </Typography.Text>
            {renderSampleFooter(
              fileStorage.dataSource,
              fileStorage.lastSuccessAtUtc,
              fileStorage.lastAttemptAtUtc,
              fileStorage.isStale,
              fileStorage.errorSummary,
            )}
          </Card>
        </Col>

        <Col xs={24} md={12} xl={6}>
          <Card
            size="small"
            title={
              <Space>
                <CloudSyncOutlined />
                <span>{t('monitoring.cardWorkerState')}</span>
              </Space>
            }
            extra={
              <SignalStatusTag
                status={backgroundProcessing.status}
                isStale={backgroundProcessing.isStale}
              />
            }
          >
            <Statistic
              value={t(`monitoring.worker.${backgroundProcessing.workerState}`)}
              styles={{
                content: {
                  fontSize: 18,
                  color:
                    backgroundProcessing.workerState === 'Active'
                      ? '#3f8600'
                      : backgroundProcessing.workerState === 'HeartbeatStale' ||
                          backgroundProcessing.workerState === 'NoActiveServer' ||
                          backgroundProcessing.workerState === 'Unavailable'
                        ? '#cf1322'
                        : undefined,
                },
              }}
            />
            <Typography.Text type="secondary" style={{ fontSize: 12 }}>
              {t('monitoring.jobsActiveServers')}：
              {backgroundProcessing.activeServerCount !== null
                ? `${backgroundProcessing.activeServerCount} / ${backgroundProcessing.totalWorkers ?? 0}`
                : '—'}
            </Typography.Text>
            {renderSampleFooter(
              backgroundProcessing.dataSource,
              backgroundProcessing.lastSuccessAtUtc,
              backgroundProcessing.lastAttemptAtUtc,
              backgroundProcessing.isStale,
              backgroundProcessing.errorSummary,
            )}
          </Card>
        </Col>
      </Row>
    </Card>
  );
};
