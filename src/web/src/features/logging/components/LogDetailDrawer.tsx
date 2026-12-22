import React from 'react';
import { Button, Descriptions, Drawer, Space } from 'antd';
import { BranchesOutlined } from '@ant-design/icons';
import { useI18n } from '@/shared/i18n';
import type { CorrelationTarget } from '../types';

export interface LogDetailField {
  key: string;
  label: string;
  value: React.ReactNode;
  span?: number;
}

interface LogDetailDrawerProps {
  open: boolean;
  title: string;
  traceId?: string | null;
  fields: LogDetailField[];
  extra?: React.ReactNode;
  onClose: () => void;
  onCorrelate?: (target: CorrelationTarget) => void;
}

export const LogDetailDrawer: React.FC<LogDetailDrawerProps> = ({
  open,
  title,
  traceId,
  fields,
  extra,
  onClose,
  onCorrelate,
}) => {
  const { t } = useI18n();
  return (
    <Drawer
      open={open}
      onClose={onClose}
      size="large"
      styles={{ wrapper: { width: 'min(760px, 92vw)' } }}
      title={title}
      extra={
        traceId && onCorrelate ? (
          <Button
            type="primary"
            ghost
            icon={<BranchesOutlined />}
            onClick={() => {
              onClose();
              onCorrelate({ traceId });
            }}
          >
            {t('logging.openCorrelation')}
          </Button>
        ) : null
      }
    >
      <Space direction="vertical" size={16} style={{ width: '100%' }}>
        <Descriptions column={2} bordered size="small">
          {fields.map((f) => (
            <Descriptions.Item key={f.key} label={f.label} span={f.span ?? 1}>
              {f.value ?? '-'}
            </Descriptions.Item>
          ))}
        </Descriptions>
        {extra}
      </Space>
    </Drawer>
  );
};
