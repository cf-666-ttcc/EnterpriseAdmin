import React, { useEffect, useState } from 'react';
import { Alert, App as AntdApp, Form, Input, Modal } from 'antd';
import { useMutation, useQueryClient } from '@tanstack/react-query';
import { UserSelect } from '@/shared/components/OrgSelectors';
import { applyApiFormError } from '@/shared/formErrors';
import { useI18n } from '@/shared/i18n';
import { schedulesApi } from './api';
import { schedulesKeys } from './queryKeys';
import type { JobScheduleDto } from './types';

interface HandoverFormValues {
  newOwnerId: string;
  reason?: string;
}

export interface ScheduleHandoverModalProps {
  schedule: JobScheduleDto | null;
  onClose: () => void;
}

export const ScheduleHandoverModal: React.FC<ScheduleHandoverModalProps> = ({
  schedule,
  onClose,
}) => {
  const { message } = AntdApp.useApp();
  const { t } = useI18n();
  const qc = useQueryClient();
  const [form] = Form.useForm<HandoverFormValues>();
  const [errorBanner, setErrorBanner] = useState<string | null>(null);

  const prevScheduleIdRef = React.useRef<string | null>(null);
  if ((schedule?.id ?? null) !== prevScheduleIdRef.current) {
    prevScheduleIdRef.current = schedule?.id ?? null;
    if (errorBanner !== null) {
      setErrorBanner(null);
    }
  }

  useEffect(() => {
    if (schedule) {
      form.resetFields();
    }
  }, [form, schedule]);

  const mutation = useMutation({
    mutationFn: (values: HandoverFormValues) => {
      if (!schedule) throw new Error('Missing schedule');
      return schedulesApi.handover(schedule.id, {
        rowVersion: schedule.rowVersion,
        newOwnerId: values.newOwnerId,
        reason: values.reason?.trim() || undefined,
      });
    },
    onSuccess: async () => {
      message.success(t('schedules.msgHandoverDone'));
      await qc.invalidateQueries({ queryKey: schedulesKeys.all });
      onClose();
    },
    onError: (err) => {
      const applied = applyApiFormError(form, err, {
        validFields: new Set(['newOwnerId', 'reason']),
        fallbackMessage: t('schedules.handoverFailed'),
      });
      setErrorBanner(applied.bannerMessage);
    },
  });

  return (
    <Modal
      open={Boolean(schedule)}
      title={t('schedules.handoverTitle')}
      okText={t('schedules.handoverSubmit')}
      cancelText={t('common.cancel')}
      destroyOnHidden
      confirmLoading={mutation.isPending}
      onCancel={() => {
        if (!mutation.isPending) onClose();
      }}
      onOk={() => form.submit()}
      data-testid="schedule-handover-modal"
    >
      <Alert
        type="info"
        showIcon
        title={t('schedules.handoverNotice')}
        style={{ marginBottom: 16 }}
      />
      {errorBanner && (
        <Alert type="error" showIcon title={errorBanner} style={{ marginBottom: 16 }} />
      )}
      <Form<HandoverFormValues>
        form={form}
        layout="vertical"
        onFinish={(values) => {
          setErrorBanner(null);
          mutation.mutate(values);
        }}
      >
        <Form.Item
          name="newOwnerId"
          label={t('schedules.handoverNewOwner')}
          rules={[{ required: true, message: t('schedules.handoverNewOwnerRequired') }]}
        >
          <UserSelect placeholder={t('common.selectUser')} />
        </Form.Item>
        <Form.Item name="reason" label={t('common.reason')}>
          <Input.TextArea rows={3} maxLength={500} placeholder={t('common.reasonPlaceholder')} />
        </Form.Item>
      </Form>
    </Modal>
  );
};
