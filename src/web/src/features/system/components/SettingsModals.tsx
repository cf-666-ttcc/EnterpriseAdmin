import React from 'react';
import { Alert, Form, Input, Modal, Space, Typography, type ButtonProps } from 'antd';
import { useDisplayFormat } from '@/app/providers/UserPreferencesContext';
import { ChangeDiff, type ChangeDiffItem } from '@/shared/components/ChangeDiff';
import { useI18n } from '@/shared/i18n';
import type { SettingDiffEntry, SettingGroupDto, SettingRevisionDto } from '../types';

function extractRevisionDiffItems(
  revision: SettingRevisionDto,
  labelByKey: ReadonlyMap<string, string>,
): ChangeDiffItem[] {
  const raw = revision.diff;
  if (Array.isArray(raw)) {
    return raw.map((entry: SettingDiffEntry) => ({
      key: entry.key,
      label: labelByKey.get(entry.key) ?? entry.key,
      before: entry.oldValue ?? '',
      after: entry.newValue ?? '',
    }));
  }
  if (raw && typeof raw === 'object') {
    return Object.entries(raw).map(([key, change]) => ({
      key,
      label: labelByKey.get(key) ?? key,
      before: change?.oldValue ?? '',
      after: change?.newValue ?? '',
    }));
  }
  return Object.entries(revision.values ?? {}).map(([key, value]) => ({
    key,
    label: labelByKey.get(key) ?? key,
    before: '',
    after: value ?? '',
  }));
}

interface AuditDiffReasonModalProps {
  title: string;
  notice: string;
  diffItems: ChangeDiffItem[];
  okText?: string;
  confirmLoading: boolean;
  modalTestId: string;
  diffTestId: string;
  reasonTestId: string;
  confirmTestId: string;
  onCancel: () => void;
  onConfirm: (reason: string) => void;
}

const AuditDiffReasonModal: React.FC<AuditDiffReasonModalProps> = ({
  title,
  notice,
  diffItems,
  okText,
  confirmLoading,
  modalTestId,
  diffTestId,
  reasonTestId,
  confirmTestId,
  onCancel,
  onConfirm,
}) => {
  const { t } = useI18n();
  const [form] = Form.useForm<{ reason: string }>();

  return (
    <Modal
      open
      width={700}
      title={title}
      okText={okText ?? t('common.confirm')}
      cancelText={t('common.cancel')}
      confirmLoading={confirmLoading}
      onCancel={() => {
        if (!confirmLoading) onCancel();
      }}
      onOk={() => form.submit()}
      okButtonProps={{ 'data-testid': confirmTestId } as ButtonProps}
    >
      <div data-testid={modalTestId}>
        <Alert type="info" showIcon title={notice} style={{ marginBottom: 16 }} />
        <ChangeDiff items={diffItems} data-testid={diffTestId} />
        <Form<{ reason: string }>
          form={form}
          layout="vertical"
          style={{ marginTop: 16 }}
          onFinish={({ reason }) => onConfirm(reason)}
        >
          <Form.Item
            name="reason"
            label={t('common.reason')}
            rules={[{ required: true, whitespace: true, message: t('common.reasonRequired') }]}
          >
            <Input.TextArea
              rows={3}
              maxLength={500}
              placeholder={t('common.reasonPlaceholder')}
              data-testid={reasonTestId}
            />
          </Form.Item>
        </Form>
      </div>
    </Modal>
  );
};

export interface SettingSaveConfirmModalProps {
  pendingSave: {
    group: SettingGroupDto;
    diffItems: ChangeDiffItem[];
  };
  confirmLoading: boolean;
  getGroupLabel: (groupKey: string, fallback?: string | null) => string;
  labelDiffItem: (item: ChangeDiffItem) => ChangeDiffItem;
  onCancel: () => void;
  onConfirm: (reason: string) => void;
}

export const SettingSaveConfirmModal: React.FC<SettingSaveConfirmModalProps> = ({
  pendingSave,
  confirmLoading,
  getGroupLabel,
  labelDiffItem,
  onCancel,
  onConfirm,
}) => {
  const { t } = useI18n();
  return (
    <AuditDiffReasonModal
      title={t('system.settingsDiffTitle', {
        group: getGroupLabel(pendingSave.group.group, pendingSave.group.displayName),
      })}
      notice={t('system.settingsDiffNotice')}
      diffItems={pendingSave.diffItems.map(labelDiffItem)}
      confirmLoading={confirmLoading}
      modalTestId="settings-diff-modal"
      diffTestId="settings-change-diff"
      reasonTestId="settings-reason-input"
      confirmTestId="settings-confirm-save-btn"
      onCancel={onCancel}
      onConfirm={onConfirm}
    />
  );
};

export interface SettingRevisionDiffModalProps {
  revision: SettingRevisionDto;
  labelByKey: ReadonlyMap<string, string>;
  getGroupLabel: (groupKey: string, fallback?: string | null) => string;
  onCancel: () => void;
}

export const SettingRevisionDiffModal: React.FC<SettingRevisionDiffModalProps> = ({
  revision,
  labelByKey,
  getGroupLabel,
  onCancel,
}) => {
  const { t } = useI18n();
  const { formatDateTime } = useDisplayFormat();

  return (
    <Modal
      open
      width={680}
      footer={null}
      title={t('system.settingsHistoryDiffModalTitle', {
        version: revision.versionNumber,
        group: getGroupLabel(revision.group),
      })}
      onCancel={onCancel}
    >
      <Space orientation="vertical" size={12} style={{ width: '100%' }}>
        <Typography.Text type="secondary">
          {revision.actorName} · {formatDateTime(revision.createdAtUtc)} · {revision.reason}
        </Typography.Text>
        <ChangeDiff items={extractRevisionDiffItems(revision, labelByKey)} />
      </Space>
    </Modal>
  );
};

export interface SettingRestoreModalProps {
  restoreTarget: {
    revision: SettingRevisionDto;
    diffItems: ChangeDiffItem[];
  };
  confirmLoading: boolean;
  getGroupLabel: (groupKey: string, fallback?: string | null) => string;
  labelDiffItem: (item: ChangeDiffItem) => ChangeDiffItem;
  onCancel: () => void;
  onConfirm: (reason: string) => void;
}

export const SettingRestoreModal: React.FC<SettingRestoreModalProps> = ({
  restoreTarget,
  confirmLoading,
  getGroupLabel,
  labelDiffItem,
  onCancel,
  onConfirm,
}) => {
  const { t } = useI18n();
  return (
    <AuditDiffReasonModal
      title={t('system.settingsRestoreModalTitle', {
        version: restoreTarget.revision.versionNumber,
        group: getGroupLabel(restoreTarget.revision.group),
      })}
      notice={t('system.settingsRestoreNotice', {
        group: getGroupLabel(restoreTarget.revision.group),
      })}
      diffItems={restoreTarget.diffItems.map(labelDiffItem)}
      okText={t('system.settingsRestoreConfirm')}
      confirmLoading={confirmLoading}
      modalTestId="settings-restore-modal"
      diffTestId="settings-restore-diff"
      reasonTestId="settings-restore-reason-input"
      confirmTestId="settings-restore-confirm-btn"
      onCancel={onCancel}
      onConfirm={onConfirm}
    />
  );
};
