import React, { useEffect, useMemo, useState } from 'react';
import {
  Alert,
  App as AntdApp,
  Button,
  DatePicker,
  Divider,
  Form,
  Input,
  Radio,
  Select,
  Space,
  Table,
  Tag,
  Typography,
} from 'antd';
import { EyeOutlined } from '@ant-design/icons';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import dayjs, { type Dayjs } from 'dayjs';
import { ApiError } from '@/api/client';
import { useDisplayFormat } from '@/app/UserPreferencesContext';
import { EditDrawer } from '@/shared/components/EditDrawer';
import { UserSelect } from '@/shared/components/OrgSelectors';
import { getTimezoneOptions } from '@/shared/format';
import { applyApiFormError } from '@/shared/formErrors';
import { useDirtyGuard } from '@/shared/hooks/useDirtyGuard';
import { useI18n } from '@/shared/i18n';
import { schedulesApi } from './api';
import { schedulesKeys } from './queryKeys';
import { utcIsoToZonedWallTime, zonedWallTimeToUtcIso } from './timezoneUtils';
import type {
  JobScheduleDto,
  SchedulableJobCatalogItem,
  ScheduleKind,
  ScheduleMisfirePolicy,
  ScheduleOverlapPolicy,
  SchedulePreviewDto,
} from './types';

interface ScheduleFormValues {
  name: string;
  jobType: string;
  scheduleKind: ScheduleKind;
  cronExpression?: string;
  oneShotLocal?: Dayjs | null;
  timezone: string;
  ownerId?: string;
  overlapPolicy: ScheduleOverlapPolicy;
  misfirePolicy: ScheduleMisfirePolicy;
  payloadJson: string;
  expiresLocal?: Dayjs | null;
}

export interface ScheduleEditorDrawerProps {
  open: boolean;
  editingId: string | null;
  catalog: readonly SchedulableJobCatalogItem[];
  onClose: () => void;
}

const CRON_PRESETS = [
  { cron: '0 2 * * *', labelKey: 'schedules.presetDaily02' },
  { cron: '30 2 * * *', labelKey: 'schedules.presetDaily0230' },
  { cron: '0 * * * *', labelKey: 'schedules.presetHourly' },
  { cron: '0 3 * * 1', labelKey: 'schedules.presetWeeklyMon' },
] as const;

export const ScheduleEditorDrawer: React.FC<ScheduleEditorDrawerProps> = ({
  open,
  editingId,
  catalog,
  onClose,
}) => {
  const { message } = AntdApp.useApp();
  const { locale, t } = useI18n();
  const { displayConfig, formatDateTime } = useDisplayFormat();
  const qc = useQueryClient();
  const [form] = Form.useForm<ScheduleFormValues>();

  const [isDirty, setIsDirty] = useState(false);
  const [errorMessage, setErrorMessage] = useState<string | null>(null);
  const [conflictMessage, setConflictMessage] = useState<string | null>(null);
  const [previewResult, setPreviewResult] = useState<SchedulePreviewDto | null>(null);
  const [previewError, setPreviewError] = useState<string | null>(null);

  useDirtyGuard(open && isDirty);

  const detailQuery = useQuery({
    queryKey: schedulesKeys.detail(editingId),
    queryFn: ({ signal }) => schedulesApi.get(editingId!, signal),
    enabled: open && Boolean(editingId),
    staleTime: 0,
  });

  const scheduleKind = Form.useWatch('scheduleKind', form) ?? 'Cron';
  const selectedJobType = Form.useWatch('jobType', form);
  const selectedTimezone = Form.useWatch('timezone', form) ?? displayConfig.timezone;

  const selectedCatalogItem = useMemo(
    () => catalog.find((item) => item.jobType === selectedJobType),
    [catalog, selectedJobType],
  );

  const creatableCatalog = useMemo(
    () => catalog.filter((item) => item.allowManualCreate),
    [catalog],
  );

  const timezoneOptions = useMemo(() => {
    const base = getTimezoneOptions(t);
    if (selectedTimezone && !base.some((opt) => opt.value === selectedTimezone)) {
      base.unshift({ value: selectedTimezone, label: selectedTimezone });
    }
    return base;
  }, [selectedTimezone, t]);

  const [prevSessionKey, setPrevSessionKey] = useState<string>('');
  const sessionKey = open ? `${editingId ?? 'new'}:${detailQuery.data?.rowVersion ?? ''}` : 'closed';
  if (sessionKey !== prevSessionKey) {
    setPrevSessionKey(sessionKey);
    setIsDirty(false);
    setErrorMessage(null);
    setConflictMessage(null);
    setPreviewResult(null);
    setPreviewError(null);
  }

  const populateFormFields = (item: JobScheduleDto) => {
    const oneShotWall = item.oneShotAtUtc
      ? utcIsoToZonedWallTime(item.oneShotAtUtc, item.timezone)
      : null;
    const expiresWall = item.expiresAtUtc
      ? utcIsoToZonedWallTime(item.expiresAtUtc, item.timezone)
      : null;
    form.setFieldsValue({
      name: item.name,
      jobType: item.jobType,
      scheduleKind: item.scheduleKind,
      cronExpression: item.cronExpression ?? '',
      oneShotLocal: oneShotWall ? dayjs(oneShotWall, 'YYYY-MM-DD HH:mm:ss') : null,
      timezone: item.timezone,
      ownerId: item.ownerId,
      overlapPolicy: item.overlapPolicy,
      misfirePolicy: item.misfirePolicy,
      payloadJson: item.payloadJson || '{}',
      expiresLocal: expiresWall ? dayjs(expiresWall, 'YYYY-MM-DD HH:mm:ss') : null,
    });
  };

  const first = creatableCatalog[0];
  useEffect(() => {
    if (!open || editingId) return;
    form.resetFields();
    form.setFieldsValue({
      name: '',
      jobType: first?.jobType,
      scheduleKind: 'Cron',
      cronExpression: '0 2 * * *',
      oneShotLocal: null,
      timezone: displayConfig.timezone,
      overlapPolicy: 'Skip',
      misfirePolicy: first?.defaultMisfirePolicy ?? 'Skip',
      payloadJson: '{}',
      expiresLocal: null,
    });
  }, [first?.jobType, first?.defaultMisfirePolicy, displayConfig.timezone, editingId, form, open]);

  useEffect(() => {
    if (open && editingId && detailQuery.data) {
      populateFormFields(detailQuery.data);
    }
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [open, editingId, detailQuery.data?.rowVersion]);

  const buildUtcScheduleFields = (values: Partial<ScheduleFormValues>) => {
    const tz = values.timezone || displayConfig.timezone;
    const oneShotAtUtc =
      values.scheduleKind === 'OneShot' && values.oneShotLocal
        ? zonedWallTimeToUtcIso(values.oneShotLocal.format('YYYY-MM-DD HH:mm:ss'), tz)
        : null;
    const expiresAtUtc = values.expiresLocal
      ? zonedWallTimeToUtcIso(values.expiresLocal.format('YYYY-MM-DD HH:mm:ss'), tz)
      : null;
    return { oneShotAtUtc, expiresAtUtc, timezone: tz };
  };

  const previewMutation = useMutation({
    mutationFn: () => {
      const values = form.getFieldsValue();
      const kind = values.scheduleKind ?? 'Cron';
      const { oneShotAtUtc, timezone } = buildUtcScheduleFields(values);
      return schedulesApi.preview({
        scheduleKind: kind,
        cronExpression: kind === 'Cron' ? (values.cronExpression?.trim() || null) : null,
        oneShotAtUtc: kind === 'OneShot' ? oneShotAtUtc : null,
        timezone,
        count: 5,
      });
    },
    onSuccess: (data) => {
      setPreviewError(null);
      setPreviewResult(data);
    },
    onError: (err) => {
      setPreviewResult(null);
      const applied = applyApiFormError(form, err, {
        validFields: new Set(['cronExpression', 'timezone', 'oneShotLocal']),
        fieldAlias: { oneShotAtUtc: 'oneShotLocal' },
        fallbackMessage: t('schedules.previewNeedRule'),
      });
      setPreviewError(applied.bannerMessage);
    },
  });

  const saveMutation = useMutation({
    mutationFn: (values: ScheduleFormValues) => {
      const { oneShotAtUtc, expiresAtUtc, timezone } = buildUtcScheduleFields(values);
      const payloadJson = values.payloadJson?.trim() || '{}';
      if (editingId && detailQuery.data) {
        return schedulesApi.update(editingId, {
          rowVersion: detailQuery.data.rowVersion,
          name: values.name.trim(),
          payloadVersion: selectedCatalogItem?.currentPayloadVersion ?? detailQuery.data.payloadVersion,
          payloadJson,
          scheduleKind: values.scheduleKind,
          cronExpression: values.scheduleKind === 'Cron' ? (values.cronExpression?.trim() || null) : null,
          oneShotAtUtc: values.scheduleKind === 'OneShot' ? oneShotAtUtc : null,
          timezone,
          overlapPolicy: values.overlapPolicy,
          misfirePolicy: values.misfirePolicy,
          expiresAtUtc,
        });
      }
      return schedulesApi.create({
        name: values.name.trim(),
        jobType: values.jobType,
        payloadVersion: selectedCatalogItem?.currentPayloadVersion ?? 1,
        payloadJson,
        scheduleKind: values.scheduleKind,
        cronExpression: values.scheduleKind === 'Cron' ? (values.cronExpression?.trim() || null) : null,
        oneShotAtUtc: values.scheduleKind === 'OneShot' ? oneShotAtUtc : null,
        timezone,
        ownerId: values.ownerId || undefined,
        overlapPolicy: values.overlapPolicy,
        misfirePolicy: values.misfirePolicy,
        expiresAtUtc,
      });
    },
    onSuccess: async () => {
      message.success(editingId ? t('schedules.msgUpdated') : t('schedules.msgCreated'));
      setIsDirty(false);
      setErrorMessage(null);
      setConflictMessage(null);
      await qc.invalidateQueries({ queryKey: schedulesKeys.all });
      onClose();
    },
    onError: (err) => {
      if (err instanceof ApiError && err.status === 409) {
        setConflictMessage(err.localizedMessage || t('schedules.conflictDesc'));
        return;
      }
      const applied = applyApiFormError(form, err, {
        validFields: new Set([
          'name',
          'jobType',
          'scheduleKind',
          'cronExpression',
          'oneShotLocal',
          'timezone',
          'ownerId',
          'overlapPolicy',
          'misfirePolicy',
          'payloadJson',
        ]),
        fieldAlias: { oneShotAtUtc: 'oneShotLocal' },
        fallbackMessage: t('schedules.saveFailed'),
      });
      setErrorMessage(applied.bannerMessage);
    },
  });

  const handleReloadConflict = async () => {
    setConflictMessage(null);
    setErrorMessage(null);
    setIsDirty(false);
    setPreviewResult(null);
    setPreviewError(null);
    const result = await detailQuery.refetch();
    if (result.data) {
      populateFormFields(result.data);
    }
  };

  return (
    <EditDrawer
      open={open}
      title={editingId ? t('schedules.editTitle') : t('schedules.createTitle')}
      width={660}
      loading={Boolean(editingId) && detailQuery.isLoading}
      loadError={editingId ? detailQuery.error : undefined}
      onRetryLoad={() => void detailQuery.refetch()}
      submitting={saveMutation.isPending}
      isDirty={isDirty}
      errorMessage={errorMessage}
      conflictMessage={conflictMessage}
      onReloadConflict={() => void handleReloadConflict()}
      onClose={onClose}
      onSubmit={() => form.submit()}
    >
      <Form<ScheduleFormValues>
        form={form}
        layout="vertical"
        onValuesChange={() => {
          setIsDirty(true);
          setPreviewResult(null);
        }}
        onFinish={(values) => {
          setErrorMessage(null);
          setConflictMessage(null);
          saveMutation.mutate(values);
        }}
      >
        <Form.Item
          name="name"
          label={t('schedules.fieldName')}
          rules={[{ required: true, message: t('schedules.fieldNameRequired') }]}
        >
          <Input maxLength={120} data-testid="schedule-name-input" />
        </Form.Item>

        <Form.Item
          name="jobType"
          label={t('schedules.fieldJobType')}
          extra={t('schedules.fieldJobTypeExtra')}
          rules={[{ required: true, message: t('schedules.fieldJobTypeRequired') }]}
        >
          <Select
            disabled={Boolean(editingId)}
            data-testid="schedule-jobtype-select"
            options={(editingId ? catalog : creatableCatalog).map((item) => ({
              value: item.jobType,
              label: `${item.displayName} (${item.jobType})`,
            }))}
            onChange={(val: string) => {
              const found = catalog.find((c) => c.jobType === val);
              if (found) {
                form.setFieldValue('misfirePolicy', found.defaultMisfirePolicy);
                if (!found.supportsOverlap) {
                  form.setFieldValue('overlapPolicy', 'Skip');
                }
              }
            }}
          />
        </Form.Item>

        {selectedCatalogItem && (
          <Space wrap size={6} style={{ marginBottom: 16 }}>
            <Tag color="blue">
              {t('schedules.metaModule')}: {selectedCatalogItem.moduleKey}
            </Tag>
            <Tag>
              {t('schedules.metaIdentity')}: {t(`schedules.identity.${selectedCatalogItem.executionIdentity}`)}
            </Tag>
            <Tag>
              {t('schedules.metaPayloadVersion')}: v{selectedCatalogItem.currentPayloadVersion}
            </Tag>
          </Space>
        )}

        <Form.Item name="scheduleKind" label={t('schedules.fieldScheduleKind')}>
          <Radio.Group
            optionType="button"
            buttonStyle="solid"
            data-testid="schedule-kind-radio"
            options={[
              { value: 'Cron', label: t('schedules.kind.Cron') },
              { value: 'OneShot', label: t('schedules.kind.OneShot') },
            ]}
          />
        </Form.Item>

        {scheduleKind === 'Cron' ? (
          <Form.Item
            name="cronExpression"
            label={t('schedules.fieldCron')}
            rules={[{ required: true, message: t('schedules.fieldCronRequired') }]}
            extra={
              <Space wrap size={4} style={{ marginTop: 6 }}>
                {CRON_PRESETS.map((preset) => (
                  <Button
                    key={preset.cron}
                    size="small"
                    type="dashed"
                    onClick={() => {
                      form.setFieldValue('cronExpression', preset.cron);
                      setIsDirty(true);
                    }}
                  >
                    {t(preset.labelKey)} ({preset.cron})
                  </Button>
                ))}
              </Space>
            }
          >
            <Input
              placeholder={t('schedules.fieldCronPlaceholder')}
              data-testid="schedule-cron-input"
            />
          </Form.Item>
        ) : (
          <Form.Item
            name="oneShotLocal"
            label={t('schedules.fieldOneShot')}
            rules={[{ required: true, message: t('schedules.fieldOneShotRequired') }]}
          >
            <DatePicker
              showTime
              format="YYYY-MM-DD HH:mm:ss"
              style={{ width: '100%' }}
              data-testid="schedule-oneshot-picker"
            />
          </Form.Item>
        )}

        <Form.Item
          name="timezone"
          label={t('schedules.fieldTimezone')}
          rules={[{ required: true, message: t('schedules.fieldTimezoneRequired') }]}
        >
          <Select
            showSearch
            options={timezoneOptions}
            data-testid="schedule-timezone-select"
          />
        </Form.Item>

        <div style={{ marginBottom: 16 }}>
          <Button
            icon={<EyeOutlined />}
            loading={previewMutation.isPending}
            onClick={() => previewMutation.mutate()}
            data-testid="schedule-preview-btn"
          >
            {t('schedules.previewBtn')}
          </Button>
        </div>

        {previewError && (
          <Alert type="error" showIcon title={previewError} style={{ marginBottom: 16 }} />
        )}

        {previewResult && (
          <div
            data-testid="schedule-preview-result"
            style={{
              marginBottom: 16,
              padding: 12,
              borderRadius: 6,
              border: '1px solid rgba(128, 128, 128, 0.25)',
            }}
          >
            <Typography.Text strong>{t('schedules.previewTitle')}</Typography.Text>
            {(locale === 'en-US'
              ? previewResult.descriptionEn || previewResult.description
              : previewResult.description) && (
              <Typography.Paragraph type="secondary" style={{ margin: '4px 0 8px' }}>
                {locale === 'en-US'
                  ? previewResult.descriptionEn || previewResult.description
                  : previewResult.description}
              </Typography.Paragraph>
            )}
            {(previewResult.dstNotes?.length || previewResult.skippedSlots?.length) ? (
              <Alert
                type="warning"
                showIcon
                style={{ marginBottom: 8 }}
                title={t('schedules.previewSkippedTitle')}
                description={
                  <Space orientation="vertical" size={2}>
                    {(previewResult.dstNotes ?? []).map((note, idx) => (
                      <span key={`note-${idx}`}>{note}</span>
                    ))}
                    {(previewResult.skippedSlots ?? []).map((slot, idx) => (
                      <span key={`skip-${idx}`}>
                        {slot.localTime} ({slot.note || slot.kind || 'DST'})
                      </span>
                    ))}
                  </Space>
                }
              />
            ) : null}
            <Table
              size="small"
              pagination={false}
              rowKey={(r) => `${r.scheduledAtUtc}-${r.localTime}`}
              dataSource={previewResult.occurrences}
              locale={{ emptyText: t('schedules.previewEmpty') }}
              columns={[
                {
                  title: t('schedules.previewColIndex'),
                  width: 50,
                  render: (_: unknown, __: unknown, idx: number) => idx + 1,
                },
                {
                  title: `${t('schedules.previewColLocal')} (${previewResult.timezone})`,
                  dataIndex: 'localTime',
                },
                {
                  title: t('schedules.previewColDisplay'),
                  dataIndex: 'scheduledAtUtc',
                  render: (utc: string) => formatDateTime(utc),
                },
                {
                  title: t('schedules.previewColNote'),
                  dataIndex: 'note',
                  render: (note: string | null | undefined) => note || '-',
                },
              ]}
            />
          </div>
        )}

        <Divider style={{ margin: '12px 0' }} />

        {selectedCatalogItem?.executionIdentity === 'Owner' && !editingId && (
          <Form.Item
            name="ownerId"
            label={t('schedules.fieldOwner')}
            extra={t('schedules.fieldOwnerExtra')}
          >
            <UserSelect placeholder={t('common.selectUser')} />
          </Form.Item>
        )}

        <Space size={16} style={{ display: 'flex', flexWrap: 'wrap' }}>
          <Form.Item name="overlapPolicy" label={t('schedules.fieldOverlap')} style={{ minWidth: 200 }}>
            <Select
              disabled={selectedCatalogItem?.supportsOverlap === false}
              options={[
                { value: 'Skip', label: t('schedules.overlap.Skip') },
                { value: 'Allow', label: t('schedules.overlap.Allow') },
              ]}
            />
          </Form.Item>

          <Form.Item name="misfirePolicy" label={t('schedules.fieldMisfire')} style={{ minWidth: 200 }}>
            <Select
              options={[
                { value: 'Skip', label: t('schedules.misfire.Skip') },
                { value: 'CoalesceOnce', label: t('schedules.misfire.CoalesceOnce') },
                { value: 'Expire', label: t('schedules.misfire.Expire') },
              ]}
            />
          </Form.Item>
        </Space>

        {scheduleKind === 'OneShot' && (
          <Form.Item name="expiresLocal" label={t('schedules.fieldExpiresAt')}>
            <DatePicker showTime format="YYYY-MM-DD HH:mm:ss" style={{ width: '100%' }} />
          </Form.Item>
        )}

        <Form.Item
          name="payloadJson"
          label={t('schedules.fieldPayload')}
          rules={[
            {
              validator: async (_, raw: string | undefined) => {
                if (!raw || !raw.trim()) return;
                const parsed: unknown = JSON.parse(raw);
                if (!parsed || typeof parsed !== 'object' || Array.isArray(parsed)) {
                  throw new Error(t('schedules.fieldPayloadInvalid'));
                }
              },
              message: t('schedules.fieldPayloadInvalid'),
            },
          ]}
        >
          <Input.TextArea rows={3} placeholder="{}" />
        </Form.Item>
      </Form>
    </EditDrawer>
  );
};
