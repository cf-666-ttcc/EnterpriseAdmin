import React from 'react';
import { Tag } from 'antd';
import {
  CheckCircleOutlined,
  ClockCircleOutlined,
  CloseCircleOutlined,
  EditOutlined,
  RollbackOutlined,
} from '@ant-design/icons';
import { useI18n } from '@/shared/i18n';
import { EXPENSE_STATUS_KEYS } from '../constants/status';
import type { ExpenseStatus } from '../types';

interface StatusMeta {
  color: string;
  icon: React.ReactNode;
}

const EXPENSE_STATUS_META: Record<ExpenseStatus, StatusMeta> = {
  Draft: {
    color: 'default',
    icon: <EditOutlined />,
  },
  PendingApproval: {
    color: 'processing',
    icon: <ClockCircleOutlined />,
  },
  Approved: {
    color: 'success',
    icon: <CheckCircleOutlined />,
  },
  Rejected: {
    color: 'error',
    icon: <CloseCircleOutlined />,
  },
  Withdrawn: {
    color: 'warning',
    icon: <RollbackOutlined />,
  },
};

export interface StatusTagProps {
  status: ExpenseStatus;
}

/**
 * Accessible status tag combining icon + text (never color-only).
 */
export const StatusTag: React.FC<StatusTagProps> = ({ status }) => {
  const { t } = useI18n();
  const meta = EXPENSE_STATUS_META[status];

  return (
    <Tag icon={meta?.icon} color={meta?.color ?? 'default'}>
      {meta ? t(EXPENSE_STATUS_KEYS[status]) : status}
    </Tag>
  );
};
