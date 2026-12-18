import { useMemo, useState } from 'react';
import { Alert, App, DatePicker, Form, Modal, Radio, Select, Space, Typography } from 'antd';
import { useMutation, useQueryClient } from '@tanstack/react-query';
import type { Dayjs } from 'dayjs';
import { useDisplayFormat } from '@/app/providers/UserPreferencesContext';
import { zonedWallTimeToUtcIso } from '@/shared/utils/format';
import { useI18n } from '@/shared/i18n';
import { getTimezoneOptions } from '@/shared/utils/format';
import { applyApiFormError } from '@/shared/utils/formErrors';
import { announcementsApi } from '../api';
import { announcementsKeys, notificationsKeys } from '../api/queryKeys';
import type { AudiencePreviewView } from '../types';

interface ScheduleFormValues {
  scheduledLocal: Dayjs | null;
  timezone: string;
  expiresLocal?: Dayjs | null;
}

export interface AnnouncementPublishModalProps {
  announcementId: string;
  previewData: AudiencePreviewView;
  onClose: () => void;
}

const VALID_SCHEDULE_FIELDS = new Set(['scheduledLocal', 'timezone', 'expiresLocal']);
const SCHEDULE_FIELD_ALIAS = {
  scheduledAtUtc: 'scheduledLocal',
  expiresAtUtc: 'expiresLocal',
};

export function AnnouncementPublishModal({
  announcementId,
  previewData,
  onClose,
}: AnnouncementPublishModalProps) {
  const { message } = App.useApp();
  const { t } = useI18n();
  const { displayConfig } = useDisplayFormat();
  const qc = useQueryClient();
  const [scheduleForm] = Form.useForm<ScheduleFormValues>();
  const [publishMode, setPublishMode] = useState<'immediate' | 'scheduled'>('immediate');

  const timezoneOptions = useMemo(() => {
    const base = getTimezoneOptions(t);
    if (displayConfig.timezone && !base.some((o) => o.value === displayConfig.timezone)) {
      base.unshift({ value: displayConfig.timezone, label: displayConfig.timezone });
    }
    return base;
  }, [displayConfig.timezone, t]);

  const invalidateAll = () =>
    Promise.all([
      qc.invalidateQueries({ queryKey: announcementsKeys.all }),
      qc.invalidateQueries({ queryKey: notificationsKeys.all }),
    ]);

  const publishMutation = useMutation({
    mutationFn: () => announcementsApi.publish(announcementId, previewData),
    onSuccess: async () => {
      void message.success(t('notifications.publishSuccess'));
      onClose();
      await invalidateAll();
    },
    onError: () => onClose(),
  });

  const scheduleMutation = useMutation({
    mutationFn: async (values: ScheduleFormValues) => {
      if (!values.scheduledLocal) {
        throw new Error(t('notifications.scheduleAtRequired'));
      }
      const scheduledAtUtc = zonedWallTimeToUtcIso(
        values.scheduledLocal.format('YYYY-MM-DD HH:mm:ss'),
        values.timezone,
      );
      if (!scheduledAtUtc) {
        throw new Error(t('notifications.scheduleAtRequired'));
      }
      const expiresAtUtc = values.expiresLocal
        ? zonedWallTimeToUtcIso(
            values.expiresLocal.format('YYYY-MM-DD HH:mm:ss'),
            values.timezone,
          )
        : null;
      return announcementsApi.schedule(announcementId, {
        version: previewData.version,
        scheduledAtUtc,
        timezone: values.timezone,
        expiresAtUtc,
      });
    },
    onSuccess: async () => {
      void message.success(t('notifications.scheduleSuccess'));
      onClose();
      await invalidateAll();
    },
    onError: (err) => {
      applyApiFormError(scheduleForm, err, {
        validFields: VALID_SCHEDULE_FIELDS,
        fieldAlias: SCHEDULE_FIELD_ALIAS,
        fallbackMessage: t('notifications.scheduleFailed'),
      });
    },
  });

  const handleConfirm = () => {
    if (publishMode === 'scheduled') {
      scheduleForm.submit();
    } else {
      publishMutation.mutate();
    }
  };

  return (
    <Modal
      open
      title={t('notifications.previewModalTitle')}
      width={640}
      okText={
        publishMode === 'scheduled'
          ? t('notifications.scheduleSubmit')
          : t('notifications.modeImmediate')
      }
      cancelText={t('common.cancel')}
      confirmLoading={publishMutation.isPending || scheduleMutation.isPending}
      onCancel={onClose}
      onOk={handleConfirm}
    >
      <Space orientation="vertical" size={12} style={{ width: '100%' }} data-testid="announcement-publish-modal">
        <h3 style={{ margin: 0 }}>{previewData.title}</h3>
        <p style={{ whiteSpace: 'pre-wrap', margin: 0 }}>{previewData.body}</p>
        <Alert
          type="info"
          showIcon
          title={t('notifications.previewCount', { count: previewData.count ?? 0 })}
          description={
            <Space orientation="vertical" size={4}>
              {previewData.sample?.length ? (
                <span>{previewData.sample.join('、')}</span>
              ) : null}
              {previewData.ruleSummary && <span>{previewData.ruleSummary}</span>}
            </Space>
          }
        />

        <Radio.Group
          value={publishMode}
          optionType="button"
          buttonStyle="solid"
          data-testid="announcement-publish-mode"
          onChange={(e) => {
            setPublishMode(e.target.value);
          }}
          options={[
            { value: 'immediate', label: t('notifications.modeImmediate') },
            {
              value: 'scheduled',
              label: t('notifications.modeScheduled'),
            },
          ]}
        />

        {publishMode === 'scheduled' ? (
          <>
            <Alert
              type="info"
              showIcon
              data-testid="announcement-dynamic-audience-notice"
              title={t('notifications.previewDynamicNotice')}
            />
            <Form<ScheduleFormValues>
              form={scheduleForm}
              layout="vertical"
              initialValues={{
                scheduledLocal: null,
                timezone: displayConfig.timezone,
                expiresLocal: null,
              }}
              onFinish={(values) => scheduleMutation.mutate(values)}
            >
              <Form.Item
                name="scheduledLocal"
                label={t('notifications.scheduleAtLabel')}
                rules={[{ required: true, message: t('notifications.scheduleAtRequired') }]}
              >
                <DatePicker
                  showTime
                  format="YYYY-MM-DD HH:mm:ss"
                  style={{ width: '100%' }}
                  data-testid="announcement-schedule-time"
                />
              </Form.Item>
              <Form.Item
                name="timezone"
                label={t('notifications.scheduleTzLabel')}
                rules={[{ required: true, message: t('notifications.scheduleTzRequired') }]}
              >
                <Select
                  showSearch
                  options={timezoneOptions}
                  data-testid="announcement-schedule-tz"
                />
              </Form.Item>
              <Form.Item name="expiresLocal" label={t('notifications.scheduleExpiresLabel')}>
                <DatePicker
                  showTime
                  format="YYYY-MM-DD HH:mm:ss"
                  style={{ width: '100%' }}
                  data-testid="announcement-schedule-expires"
                />
              </Form.Item>
            </Form>
          </>
        ) : (
          <Typography.Text type="secondary" style={{ fontSize: 12 }}>
            {t('notifications.previewImmediateNotice')}
          </Typography.Text>
        )}
      </Space>
    </Modal>
  );
}
