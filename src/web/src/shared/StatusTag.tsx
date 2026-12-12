import React from 'react';
import { Tag } from 'antd';
import {
  CheckCircleOutlined,
  ClockCircleOutlined,
  CloseCircleOutlined,
  EditOutlined,
  RollbackOutlined,
} from '@ant-design/icons';
import type { ExpenseStatus } from '@/api/types';

interface StatusMeta {
  label: string;
  color: string;
  icon: React.ReactNode;
}

const EXPENSE_STATUS_META: Record<ExpenseStatus, StatusMeta> = {
  Draft: {
    label: '草稿',
    color: 'default',
    icon: <EditOutlined />,
  },
  PendingApproval: {
    label: '待审批',
    color: 'processing',
    icon: <ClockCircleOutlined />,
  },
  Approved: {
    label: '已通过',
    color: 'success',
    icon: <CheckCircleOutlined />,
  },
  Rejected: {
    label: '已驳回',
    color: 'error',
    icon: <CloseCircleOutlined />,
  },
  Withdrawn: {
    label: '已撤回',
    color: 'warning',
    icon: <RollbackOutlined />,
  },
};

export const EXPENSE_STATUS_OPTIONS: { label: string; value: ExpenseStatus }[] = [
  { label: '草稿', value: 'Draft' },
  { label: '待审批', value: 'PendingApproval' },
  { label: '已通过', value: 'Approved' },
  { label: '已驳回', value: 'Rejected' },
  { label: '已撤回', value: 'Withdrawn' },
];

export interface StatusTagProps {
  status: ExpenseStatus;
}

/**
 * Accessible status tag combining icon + text (never color-only).
 */
export const StatusTag: React.FC<StatusTagProps> = ({ status }) => {
  const meta = EXPENSE_STATUS_META[status] ?? {
    label: status,
    color: 'default',
    icon: null,
  };

  return (
    <Tag icon={meta.icon} color={meta.color}>
      {meta.label}
    </Tag>
  );
};
