import React, { useMemo, useState } from 'react';
import { Alert, Button, Card, Input, Segmented, Space, Tag } from 'antd';
import { CheckOutlined, CloseOutlined, SafetyCertificateOutlined } from '@ant-design/icons';
import { useI18n } from '@/shared/i18n';
import type { AgentApprovalDecisionItem, AgentPendingApprovalDto } from '../types';

interface AgentApprovalCardProps {
  approval: AgentPendingApprovalDto;
  disabled: boolean;
  onDecide: (requestId: string, approved: boolean, reason?: string) => void;
}

interface AgentBatchApprovalPanelProps {
  approvals: AgentPendingApprovalDto[];
  disabled: boolean;
  onSubmitBatch: (decisions: AgentApprovalDecisionItem[]) => void;
}

function formatJsonPretty(raw: string): string {
  try {
    return JSON.stringify(JSON.parse(raw), null, 2);
  } catch {
    return raw;
  }
}

export const AgentApprovalCard: React.FC<AgentApprovalCardProps> = ({
  approval,
  disabled,
  onDecide,
}) => {
  const { t } = useI18n();
  const [rejectReason, setRejectReason] = useState('');

  const formattedArgs = useMemo(
    () => formatJsonPretty(approval.argumentsJson),
    [approval.argumentsJson],
  );

  return (
    <Card
      size="small"
      className="aui-approval-card"
      data-testid={`agent-approval-card-${approval.requestId}`}
    >
      <Space orientation="vertical" size="small" style={{ width: '100%' }}>
        <Alert
          type="warning"
          showIcon
          icon={<SafetyCertificateOutlined />}
          title={t('agents.approvalCardTitle')}
          description={t('agents.approvalCardDesc', { tool: approval.toolName })}
        />
        <pre className="aui-approval-pre">{formattedArgs}</pre>
        <Input
          value={rejectReason}
          onChange={(e) => setRejectReason(e.target.value)}
          maxLength={500}
          disabled={disabled}
          placeholder={t('agents.approvalReasonPlaceholder')}
        />
        <Space>
          <Button
            type="primary"
            icon={<CheckOutlined />}
            disabled={disabled}
            data-testid={`agent-approve-btn-${approval.requestId}`}
            onClick={() => onDecide(approval.requestId, true)}
          >
            {t('agents.actionApprove')}
          </Button>
          <Button
            danger
            icon={<CloseOutlined />}
            disabled={disabled}
            data-testid={`agent-reject-btn-${approval.requestId}`}
            onClick={() => onDecide(approval.requestId, false, rejectReason.trim() || undefined)}
          >
            {t('agents.actionReject')}
          </Button>
        </Space>
      </Space>
    </Card>
  );
};

export const AgentBatchApprovalPanel: React.FC<AgentBatchApprovalPanelProps> = ({
  approvals,
  disabled,
  onSubmitBatch,
}) => {
  const { t } = useI18n();
  const [decisionsById, setDecisionsById] = useState<Record<string, boolean>>({});
  const [reasonsById, setReasonsById] = useState<Record<string, string>>({});

  const getDecision = (requestId: string) => decisionsById[requestId] ?? true;

  const submitAll = (overrideAll?: boolean) => {
    const items: AgentApprovalDecisionItem[] = approvals.map((item) => {
      const approved = overrideAll ?? getDecision(item.requestId);
      const trimmedReason = (reasonsById[item.requestId] ?? '').trim();
      return {
        requestId: item.requestId,
        approved,
        reason: approved ? null : (trimmedReason || null),
      };
    });
    onSubmitBatch(items);
  };

  return (
    <Card
      size="small"
      className="aui-approval-card"
      data-testid="agent-batch-approval-panel"
    >
      <Space orientation="vertical" size="small" style={{ width: '100%' }}>
        <Alert
          type="warning"
          showIcon
          icon={<SafetyCertificateOutlined />}
          title={t('agents.approvalBatchTitle', { count: approvals.length })}
          description={t('agents.approvalBatchDesc')}
        />
        {approvals.map((approval) => {
          const isApproved = getDecision(approval.requestId);
          return (
            <Card
              key={approval.requestId}
              size="small"
              className="aui-approval-subcard"
              data-testid={`agent-approval-card-${approval.requestId}`}
            >
              <Space orientation="vertical" size={6} style={{ width: '100%' }}>
                <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', gap: 8, flexWrap: 'wrap' }}>
                  <Tag color="gold">{approval.toolName}</Tag>
                  <Segmented
                    size="small"
                    disabled={disabled}
                    value={isApproved ? 'approve' : 'reject'}
                    data-testid={`agent-batch-toggle-${approval.requestId}`}
                    options={[
                      { label: t('agents.actionApprove'), value: 'approve' },
                      { label: t('agents.actionReject'), value: 'reject' },
                    ]}
                    onChange={(val) =>
                      setDecisionsById((prev) => ({
                        ...prev,
                        [approval.requestId]: val === 'approve',
                      }))
                    }
                  />
                </div>
                <pre className="aui-approval-pre" style={{ padding: 8 }}>
                  {formatJsonPretty(approval.argumentsJson)}
                </pre>
                {!isApproved && (
                  <Input
                    size="small"
                    value={reasonsById[approval.requestId] ?? ''}
                    onChange={(e) =>
                      setReasonsById((prev) => ({
                        ...prev,
                        [approval.requestId]: e.target.value,
                      }))
                    }
                    maxLength={500}
                    disabled={disabled}
                    placeholder={t('agents.approvalReasonPlaceholder')}
                  />
                )}
              </Space>
            </Card>
          );
        })}
        <Space wrap>
          <Button
            type="primary"
            icon={<CheckOutlined />}
            disabled={disabled}
            data-testid="agent-batch-submit-btn"
            onClick={() => submitAll()}
          >
            {t('agents.approvalBatchSubmitBtn', { count: approvals.length })}
          </Button>
          <Button
            disabled={disabled}
            data-testid="agent-batch-approve-all-btn"
            onClick={() => submitAll(true)}
          >
            {t('agents.approvalBatchApproveAllBtn')}
          </Button>
          <Button
            danger
            icon={<CloseOutlined />}
            disabled={disabled}
            data-testid="agent-batch-reject-all-btn"
            onClick={() => submitAll(false)}
          >
            {t('agents.approvalBatchRejectAllBtn')}
          </Button>
        </Space>
      </Space>
    </Card>
  );
};
