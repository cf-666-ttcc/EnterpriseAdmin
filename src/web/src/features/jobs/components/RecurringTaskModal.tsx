import { ModalForm } from '@ant-design/pro-components/form';
import React, { useEffect, useMemo, useState } from 'react';
import { Alert, App as AntdApp, Button, Form, Input, Select, Space, Switch, Typography } from 'antd';
import { useMutation, useQueryClient } from '@tanstack/react-query';
import { useDirtyGuard } from '@/shared/hooks/useDirtyGuard';
import { useI18n } from '@/shared/i18n';
import { applyApiFormError } from '@/shared/utils/formErrors';
import { recurringTasksApi } from '../api';
import { recurringTasksKeys } from '../api/queryKeys';
import type {
  CreateRecurringTaskRequest,
  RecurringTaskDto,
  RecurringTaskTemplateDto,
  UpdateRecurringTaskRequest,
} from '../types';

interface RecurringTaskFormValues {
  taskKey: string;
  name: string;
  templateKey: string;
  cronExpression: string;
  timezone: string;
  payloadJson?: string;
  description?: string;
  isEnabled: boolean;
}

export interface RecurringTaskModalProps {
  task: RecurringTaskDto | null;
  templates: RecurringTaskTemplateDto[];
  onClose: () => void;
}

const VALID_FIELDS = new Set([
  'taskKey',
  'name',
  'templateKey',
  'cronExpression',
  'timezone',
  'payloadJson',
  'description',
]);

const TIMEZONE_OPTIONS = [
  'Asia/Shanghai',
  'UTC',
  'America/Los_Angeles',
  'America/New_York',
  'Europe/London',
  'Asia/Tokyo',
].map((tz) => ({ label: tz, value: tz }));

export const RecurringTaskModal: React.FC<RecurringTaskModalProps> = ({
  task,
  templates,
  onClose,
}) => {
  const { message } = AntdApp.useApp();
  const { t } = useI18n();
  const qc = useQueryClient();
  const [form] = Form.useForm<RecurringTaskFormValues>();
  const [isDirty, setIsDirty] = useState(false);
  const [bannerError, setBannerError] = useState<string | null>(null);
  const isEdit = task !== null;

  useDirtyGuard(isDirty);

  const selectedTemplateKey = Form.useWatch('templateKey', form);
  const selectedTemplate = useMemo(
    () => templates.find((item) => item.templateKey === selectedTemplateKey),
    [selectedTemplateKey, templates],
  );

  useEffect(() => {
    if (task) {
      form.setFieldsValue({
        taskKey: task.taskKey,
        name: task.name,
        templateKey: task.templateKey,
        cronExpression: task.cronExpression,
        timezone: task.timezone,
        payloadJson: task.payloadJson ?? '{}',
        description: task.description ?? '',
        isEnabled: task.isEnabled,
      });
    } else {
      const firstEnabled = templates.find((item) => item.moduleEnabled) ?? templates[0];
      form.setFieldsValue({
        taskKey: '',
        name: '',
        templateKey: firstEnabled?.templateKey ?? '',
        cronExpression: firstEnabled?.defaultCron ?? '0 2 * * *',
        timezone: 'Asia/Shanghai',
        payloadJson: firstEnabled?.defaultPayloadJson ?? '{}',
        description: '',
        isEnabled: true,
      });
    }
  }, [form, task, templates]);

  const mutation = useMutation({
    mutationFn: (vals: RecurringTaskFormValues) => {
      if (task) {
        const payload: UpdateRecurringTaskRequest = {
          name: vals.name,
          description: vals.description?.trim() || null,
          cronExpression: vals.cronExpression,
          timezone: vals.timezone,
          payloadJson: vals.payloadJson?.trim() || null,
          isEnabled: vals.isEnabled,
        };
        return recurringTasksApi.update(task.id, payload);
      }

      const payload: CreateRecurringTaskRequest = {
        taskKey: vals.taskKey,
        name: vals.name,
        description: vals.description?.trim() || null,
        templateKey: vals.templateKey,
        cronExpression: vals.cronExpression,
        timezone: vals.timezone,
        payloadJson: vals.payloadJson?.trim() || null,
        isEnabled: vals.isEnabled,
      };
      return recurringTasksApi.create(payload);
    },
    onSuccess: async () => {
      message.success(t(isEdit ? 'jobs.recurringUpdateSuccess' : 'jobs.recurringCreateSuccess'));
      setIsDirty(false);
      await qc.invalidateQueries({ queryKey: recurringTasksKeys.all });
      onClose();
    },
    onError: (err) => {
      const applied = applyApiFormError(form, err, {
        validFields: VALID_FIELDS,
        fallbackMessage: t('jobs.recurringSaveFailed'),
        alwaysShowBanner: true,
      });
      setBannerError(applied.bannerMessage);
    },
  });

  const presets = [
    { label: t('jobs.recurringPreset10m'), cron: '*/10 * * * *' },
    { label: t('jobs.recurringPresetHourly'), cron: '0 * * * *' },
    { label: t('jobs.recurringPresetDaily2am'), cron: '0 2 * * *' },
    { label: t('jobs.recurringPresetWeeklyMon'), cron: '0 2 * * 1' },
  ];

  return (
    <ModalForm<RecurringTaskFormValues>
      title={isEdit ? t('jobs.recurringEdit') : t('jobs.recurringCreate')}
      open
      form={form}
      width={600}
      onValuesChange={() => setIsDirty(true)}
      modalProps={{
        destroyOnHidden: true,
        okText: t(isEdit ? 'common.save' : 'common.create'),
        cancelText: t('common.cancel'),
        onCancel: () => {
          setIsDirty(false);
          onClose();
        },
      }}
      submitter={{ submitButtonProps: { loading: mutation.isPending } }}
      onFinish={async (vals) => {
        setBannerError(null);
        try {
          await mutation.mutateAsync(vals);
          return true;
        } catch {
          return false;
        }
      }}
    >
      {bannerError && (
        <Alert
          type="error"
          showIcon
          title={bannerError}
          style={{ marginBottom: 16 }}
        />
      )}
      <Form.Item
        label={t('jobs.recurringFieldTemplate')}
        name="templateKey"
        rules={[{ required: true }]}
        extra={selectedTemplate?.description}
      >
        <Select
          disabled={isEdit}
          data-testid="recurring-template-select"
          options={templates.map((item) => ({
            value: item.templateKey,
            disabled: !item.moduleEnabled,
            label: item.moduleEnabled
              ? `${item.displayName} (${item.templateKey})`
              : `${item.displayName} (${t('jobs.recurringTemplateDisabledTag')})`,
          }))}
          onChange={(val) => {
            if (isEdit) return;
            const tpl = templates.find((item) => item.templateKey === val);
            if (tpl) {
              form.setFieldsValue({
                cronExpression: tpl.defaultCron,
                payloadJson: tpl.defaultPayloadJson || '{}',
              });
            }
          }}
        />
      </Form.Item>
      <Form.Item
        label={t('jobs.recurringFieldKey')}
        name="taskKey"
        rules={[{ required: true }]}
        extra={t('jobs.recurringFieldKeyHelp')}
      >
        <Input
          disabled={isEdit}
          data-testid="recurring-task-key-input"
          placeholder={t('jobs.recurringFieldKeyPlaceholder')}
        />
      </Form.Item>
      <Form.Item
        label={t('jobs.recurringFieldName')}
        name="name"
        rules={[{ required: true }]}
      >
        <Input data-testid="recurring-task-name-input" />
      </Form.Item>
      <Form.Item
        label={t('jobs.recurringFieldCron')}
        name="cronExpression"
        rules={[{ required: true }]}
        extra={
          <Space wrap size={4} style={{ marginTop: 4 }}>
            <Typography.Text type="secondary">
              {t('jobs.recurringFieldCronPresets')}
            </Typography.Text>
            {presets.map((preset) => (
              <Button
                key={preset.cron}
                type="link"
                size="small"
                onClick={() => {
                  form.setFieldValue('cronExpression', preset.cron);
                  setIsDirty(true);
                }}
              >
                {preset.label}
              </Button>
            ))}
          </Space>
        }
      >
        <Input data-testid="recurring-cron-input" placeholder="0 2 * * *" />
      </Form.Item>
      <Form.Item
        label={t('jobs.recurringFieldTimezone')}
        name="timezone"
        rules={[{ required: true }]}
      >
        <Select showSearch options={TIMEZONE_OPTIONS} data-testid="recurring-timezone-select" />
      </Form.Item>
      <Form.Item label={t('jobs.recurringFieldPayload')} name="payloadJson">
        <Input.TextArea
          rows={3}
          data-testid="recurring-payload-input"
          placeholder={t('jobs.recurringFieldPayloadPlaceholder')}
        />
      </Form.Item>
      <Form.Item label={t('jobs.recurringFieldDescription')} name="description">
        <Input.TextArea rows={2} maxLength={500} />
      </Form.Item>
      <Form.Item
        label={t('jobs.recurringFieldEnabled')}
        name="isEnabled"
        valuePropName="checked"
      >
        <Switch data-testid="recurring-enabled-switch" />
      </Form.Item>
    </ModalForm>
  );
};
