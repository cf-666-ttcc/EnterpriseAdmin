import React, { useEffect, useState } from 'react';
import {
  Alert,
  App as AntdApp,
  Checkbox,
  Form,
  InputNumber,
  Modal,
  Select,
  Space,
  Switch,
  Typography,
} from 'antd';
import { useMutation, useQueryClient } from '@tanstack/react-query';
import { ApiError } from '@/api/client';
import { applyApiFormError } from '@/shared/utils/formErrors';
import { useI18n } from '@/shared/i18n';
import { monitoringApi } from '../api';
import { monitoringKeys } from '../api/queryKeys';
import type { AlertRuleDto, AlertSeverity } from '../types';

interface RuleFormValues {
  threshold: number;
  consecutiveBreachesRequired: number;
  observationWindowSeconds: number;
  minSampleCount: number;
  severity: AlertSeverity;
  isEnabled: boolean;
  isThresholdConfirmed: boolean;
}

interface AlertRuleEditModalProps {
  rule: AlertRuleDto | null;
  open: boolean;
  onClose: () => void;
}

export const AlertRuleEditModal: React.FC<AlertRuleEditModalProps> = ({
  rule,
  open,
  onClose,
}) => {
  const { message } = AntdApp.useApp();
  const { t } = useI18n();
  const qc = useQueryClient();
  const [form] = Form.useForm<RuleFormValues>();
  const [conflictMsg, setConflictMsg] = useState<string | null>(null);
  const enabledWatch = Form.useWatch('isEnabled', form);

  useEffect(() => {
    if (open && rule) {
      form.setFieldsValue({
        threshold: rule.threshold,
        consecutiveBreachesRequired: rule.consecutiveBreachesRequired,
        observationWindowSeconds: rule.observationWindowSeconds,
        minSampleCount: rule.minSampleCount,
        severity: (rule.severity as AlertSeverity) || 'Warning',
        isEnabled: rule.isEnabled,
        isThresholdConfirmed: rule.isThresholdConfirmed,
      });
    }
  }, [form, open, rule]);

  const handleClose = () => {
    setConflictMsg(null);
    onClose();
  };

  const mutation = useMutation({
    mutationFn: (values: RuleFormValues) => {
      if (!rule) throw new Error('No alert rule selected');
      return monitoringApi.updateRule(rule.id, {
        threshold: values.threshold,
        consecutiveBreachesRequired: values.consecutiveBreachesRequired,
        observationWindowSeconds: values.observationWindowSeconds,
        minSampleCount: values.minSampleCount,
        severity: values.severity,
        isEnabled: values.isEnabled,
        isThresholdConfirmed: values.isThresholdConfirmed,
        rowVersion: rule.rowVersion,
      });
    },
    onSuccess: async () => {
      setConflictMsg(null);
      message.success(t('monitoring.ruleSaveSuccess'));
      await qc.invalidateQueries({ queryKey: monitoringKeys.rules });
      await qc.invalidateQueries({ queryKey: monitoringKeys.alertsAll });
      await qc.invalidateQueries({ queryKey: monitoringKeys.overview });
      handleClose();
    },
    onError: (err) => {
      if (err instanceof ApiError) {
        if (err.category === 'conflict') {
          setConflictMsg(err.localizedMessage || t('monitoring.conflictRefreshTip'));
          return;
        }
        const applied = applyApiFormError(form, err);
        if (applied.hasFieldErrors) {
          return;
        }
        message.error(err.localizedMessage);
        return;
      }
      message.error(t('monitoring.ruleSaveFailed'));
    },
  });

  const handleSubmit = async () => {
    setConflictMsg(null);
    const values = await form.validateFields();
    mutation.mutate(values);
  };

  return (
    <Modal
      title={rule ? `${t('monitoring.ruleEditTitle')}：${rule.name}` : t('monitoring.ruleEditTitle')}
      open={open}
      onCancel={handleClose}
      onOk={() => void handleSubmit()}
      confirmLoading={mutation.isPending}
      destroyOnClose
      width={560}
    >
      {rule && (
        <Space direction="vertical" size="middle" style={{ width: '100%' }}>
          <div>
            <Typography.Text code>{rule.ruleKey}</Typography.Text>{' '}
            <Typography.Text type="secondary">
              {rule.scope} · {rule.metricKey}
            </Typography.Text>
          </div>

          {rule.statusRangeNote && (
            <Alert type="info" showIcon message={rule.statusRangeNote} />
          )}

          {conflictMsg && <Alert type="warning" showIcon message={conflictMsg} />}

          <Form form={form} layout="vertical">
            <Form.Item
              name="threshold"
              label={`${t('monitoring.ruleFieldThreshold')} (${rule.unit})`}
              rules={[{ required: true }]}
            >
              <InputNumber style={{ width: '100%' }} min={0} max={1000000} precision={2} />
            </Form.Item>

            <Form.Item
              name="consecutiveBreachesRequired"
              label={t('monitoring.ruleFieldConsecutive')}
              rules={[{ required: true }]}
            >
              <InputNumber style={{ width: '100%' }} min={1} max={20} precision={0} />
            </Form.Item>

            <Form.Item
              name="observationWindowSeconds"
              label={t('monitoring.ruleFieldWindow')}
              rules={[{ required: true }]}
            >
              <InputNumber style={{ width: '100%' }} min={60} max={900} precision={0} />
            </Form.Item>

            <Form.Item
              name="minSampleCount"
              label={t('monitoring.ruleFieldMinSamples')}
              rules={[{ required: true }]}
            >
              <InputNumber style={{ width: '100%' }} min={0} max={100000} precision={0} />
            </Form.Item>

            <Form.Item
              name="severity"
              label={t('monitoring.ruleFieldSeverity')}
              rules={[{ required: true }]}
            >
              <Select
                options={[
                  { value: 'Critical', label: t('monitoring.severity.Critical') },
                  { value: 'Warning', label: t('monitoring.severity.Warning') },
                  { value: 'Info', label: t('monitoring.severity.Info') },
                ]}
              />
            </Form.Item>

            <Form.Item name="isEnabled" label={t('monitoring.ruleFieldEnabled')} valuePropName="checked">
              <Switch />
            </Form.Item>

            {enabledWatch === false && (
              <Alert
                type="warning"
                showIcon
                style={{ marginBottom: 16 }}
                message={t('monitoring.ruleDisableWarning')}
              />
            )}

            <Form.Item name="isThresholdConfirmed" valuePropName="checked" style={{ marginBottom: 0 }}>
              <Checkbox>{t('monitoring.ruleFieldConfirmed')}</Checkbox>
            </Form.Item>
          </Form>
        </Space>
      )}
    </Modal>
  );
};
