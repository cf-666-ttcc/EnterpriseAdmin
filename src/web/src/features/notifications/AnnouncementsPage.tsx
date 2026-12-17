import { useEffect, useMemo, useState } from 'react';
import { PageContainer } from '@ant-design/pro-components/layout';
import {
  Alert,
  App,
  Button,
  Checkbox,
  DatePicker,
  Empty,
  Form,
  Input,
  Modal,
  Popconfirm,
  Radio,
  Select,
  Space,
  Table,
  Tag,
  Tooltip,
  Typography,
  Upload,
} from 'antd';
import {
  ClockCircleOutlined,
  PaperClipOutlined,
  PlusOutlined,
  ReloadOutlined,
  SendOutlined,
  StopOutlined,
} from '@ant-design/icons';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useNavigate, useSearchParams } from 'react-router-dom';
import type { Dayjs } from 'dayjs';
import { ApiError } from '@/api/client';
import { useAuth } from '@/app/AuthContext';
import { useDisplayFormat } from '@/app/UserPreferencesContext';
import { filesApi } from '@/features/files/api';
import { filesKeys } from '@/features/files/queryKeys';
import { zonedWallTimeToUtcIso } from '@/features/schedules/timezoneUtils';
import { DepartmentTreeSelect, RoleSelect, UserSelect } from '@/shared/components/OrgSelectors';
import { formatDateTime as formatDateTimeWithOptions, getTimezoneOptions } from '@/shared/format';
import { applyApiFormError, formatApiErrorDescription } from '@/shared/formErrors';
import { useDirtyGuard } from '@/shared/hooks/useDirtyGuard';
import { useI18n } from '@/shared/i18n';
import { announcementsApi } from './api';
import { ANNOUNCEMENT_ACTIONS } from './buttonCodes';
import { announcementsKeys, notificationsKeys } from './queryKeys';
import type {
  AnnouncementForm,
  AnnouncementLifecycleStatus,
  AnnouncementSummaryView,
  AnnouncementView,
  AudiencePreviewView,
  ReceiptReport,
} from './types';

interface ScheduleFormValues {
  scheduledLocal: Dayjs | null;
  timezone: string;
  expiresLocal?: Dayjs | null;
}

function resolveAnnouncementStatus(item: AnnouncementSummaryView): AnnouncementLifecycleStatus {
  if (item.status) return item.status;
  if (item.withdrawnAtUtc) return 'Withdrawn';
  if (item.publishedAtUtc) return 'Published';
  if (item.publishFailedAtUtc || item.publishFailedReason) return 'PublishFailed';
  if (item.scheduledAtUtc && !item.scheduledCancelledAtUtc) return 'Scheduled';
  return 'Draft';
}

const STATUS_TAG_COLOR: Record<AnnouncementLifecycleStatus, string | undefined> = {
  Draft: 'blue',
  Scheduled: 'processing',
  Published: 'success',
  Withdrawn: undefined,
  PublishFailed: 'error',
  Expired: 'warning',
};

export function AnnouncementsPage() {
  const { message } = App.useApp();
  const { t } = useI18n();
  const { hasPermission, hasButton, isModuleEnabled } = useAuth();
  const navigate = useNavigate();
  const can = (action: keyof typeof ANNOUNCEMENT_ACTIONS) => {
    const { permission, button } = ANNOUNCEMENT_ACTIONS[action];
    return hasPermission(permission) && hasButton(button);
  };
  const schedulesEnabled = isModuleEnabled('schedules');
  const filesEnabled = isModuleEnabled('files');

  const { formatDateTime, displayConfig } = useDisplayFormat();
  const qc = useQueryClient();
  const [params, setParams] = useSearchParams();
  const page = Math.min(100000, Math.max(1, Math.trunc(Number(params.get('page'))) || 1));
  const pageSize = Math.min(100, Math.max(1, Math.trunc(Number(params.get('pageSize'))) || 20));

  const [form] = Form.useForm<AnnouncementForm>();
  const [scheduleForm] = Form.useForm<ScheduleFormValues>();
  const all = Form.useWatch('all', form);

  const [formError, setFormError] = useState<string | null>(null);
  const [editing, setEditing] = useState<AnnouncementView | null>();
  const [isDraftDirty, setIsDraftDirty] = useState(false);
  const [files, setFiles] = useState<{ id: string; name: string }[]>([]);
  const [reportId, setReportId] = useState<string>();
  const [reportPage, setReportPage] = useState(1);
  const [reportSize, setReportSize] = useState(20);
  const [publishMode, setPublishMode] = useState<'immediate' | 'scheduled'>('immediate');
  const [scheduleError, setScheduleError] = useState<string | null>(null);

  useDirtyGuard(editing !== undefined && isDraftDirty);

  const list = useQuery({
    queryKey: announcementsKeys.list(page, pageSize),
    queryFn: ({ signal }) => announcementsApi.list(page, pageSize, signal),
  });
  const storage = useQuery({
    queryKey: filesKeys.purposes,
    queryFn: ({ signal }) => filesApi.getPurposes(signal),
    enabled: editing !== undefined && filesEnabled,
    retry: false,
  });
  const receipts = useQuery({
    queryKey: announcementsKeys.receipts(reportId, reportPage, reportSize),
    enabled: !!reportId,
    queryFn: ({ signal }) => announcementsApi.receipts(reportId!, reportPage, reportSize, signal),
  });
  const upload = useMutation({
    mutationFn: (file: File) => filesApi.upload(file, 'announcement'),
    onSuccess: (result, file) => {
      setIsDraftDirty(true);
      setFiles((current) => [...current, { id: result.id, name: file.name }]);
    },
  });

  const edit = (row: AnnouncementView | null) => {
    setFormError(null);
    setIsDraftDirty(false);
    upload.reset();
    setEditing(row);
    setFiles(
      row?.files.map((id, i) => ({
        id,
        name: t('notifications.attachmentDefaultName', { index: i + 1 }),
      })) ?? [],
    );
  };

  useEffect(() => {
    if (editing !== undefined) {
      form.resetFields();
      if (editing) {
        form.setFieldsValue({
          title: editing.title,
          body: editing.body,
          summary: editing.summary,
          requireAcknowledgement: editing.requireAcknowledgement,
          ...editing.audience,
        });
      }
    }
  }, [editing, form]);

  const loadDraft = useMutation({
    mutationFn: (id: string) =>
      qc.fetchQuery({
        queryKey: announcementsKeys.detail(id),
        staleTime: 0,
        queryFn: ({ signal }) => announcementsApi.get(id, signal),
      }),
    onSuccess: edit,
  });

  const save = useMutation({
    mutationFn: ({ all: allFlag, departments, roles, users, ...fields }: AnnouncementForm) =>
      announcementsApi.save(editing?.id, {
        ...fields,
        requireAcknowledgement: !!fields.requireAcknowledgement,
        version: editing?.version,
        files: files.map((f) => f.id),
        audience: {
          all: !!allFlag,
          departments: allFlag ? [] : (departments ?? []),
          roles: allFlag ? [] : (roles ?? []),
          users: allFlag ? [] : (users ?? []),
        },
      }),
    onSuccess: () => {
      setIsDraftDirty(false);
      setEditing(undefined);
      if (!editing) setParams({ pageSize: String(pageSize) });
      return qc.invalidateQueries({ queryKey: announcementsKeys.all });
    },
    onError: (err) =>
      setFormError(
        applyApiFormError(form, err, {
          validFields: new Set(['title', 'summary', 'body', 'departments', 'users', 'roles']),
          fallbackMessage: t('notifications.saveDraftFailed'),
        }).bannerMessage,
      ),
  });

  const preview = useMutation({
    mutationFn: announcementsApi.preview,
    onSuccess: () => {
      setPublishMode('immediate');
      setScheduleError(null);
      scheduleForm.resetFields();
      scheduleForm.setFieldsValue({
        scheduledLocal: null,
        timezone: displayConfig.timezone,
        expiresLocal: null,
      });
    },
  });

  const change = useMutation({
    mutationFn: async (
      input:
        | { kind: 'publish'; id: string; audience: AudiencePreviewView }
        | { kind: 'withdraw'; id: string; version: string }
        | { kind: 'cancelSchedule'; id: string; version: string },
    ) => {
      if (input.kind === 'publish') {
        await announcementsApi.publish(input.id, input.audience);
      } else if (input.kind === 'withdraw') {
        await announcementsApi.withdraw(input.id, input.version);
      } else {
        await announcementsApi.cancelSchedule(input.id, input.version);
      }
    },
    onSuccess: (_, input) => {
      if (input.kind === 'publish') {
        void message.success(t('notifications.publishSuccess'));
      } else if (input.kind === 'withdraw') {
        void message.success(t('notifications.withdrawSuccess'));
      } else {
        void message.success(t('notifications.cancelScheduleSuccess'));
      }
      return Promise.all([
        qc.invalidateQueries({ queryKey: announcementsKeys.all }),
        qc.invalidateQueries({ queryKey: notificationsKeys.all }),
      ]);
    },
    onError: (err, input) => {
      if (input.kind === 'cancelSchedule' && err instanceof ApiError && err.status === 409) {
        void message.warning(
          err.localizedMessage || t('notifications.cancelScheduleRaceConflict'),
        );
        void qc.invalidateQueries({ queryKey: announcementsKeys.all });
      }
    },
    onSettled: () => preview.reset(),
  });

  const scheduleMutation = useMutation({
    mutationFn: async ({
      id,
      version,
      values,
    }: {
      id: string;
      version: string;
      values: ScheduleFormValues;
    }) => {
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
      return announcementsApi.schedule(id, {
        version,
        scheduledAtUtc,
        timezone: values.timezone,
        expiresAtUtc,
      });
    },
    onSuccess: async () => {
      void message.success(t('notifications.scheduleSuccess'));
      setScheduleError(null);
      preview.reset();
      await Promise.all([
        qc.invalidateQueries({ queryKey: announcementsKeys.all }),
        qc.invalidateQueries({ queryKey: notificationsKeys.all }),
      ]);
    },
    onError: (err) => {
      if (err instanceof ApiError && err.code === 'SCHEDULER_DISABLED') {
        setPublishMode('immediate');
      }
      const applied = applyApiFormError(scheduleForm, err, {
        validFields: new Set(['scheduledLocal', 'timezone', 'expiresLocal']),
        fieldAlias: {
          scheduledAtUtc: 'scheduledLocal',
          expiresAtUtc: 'expiresLocal',
        },
        fallbackMessage: t('notifications.scheduleFailed'),
      });
      setScheduleError(applied.bannerMessage);
    },
  });

  const timezoneOptions = useMemo(() => {
    const base = getTimezoneOptions(t);
    if (displayConfig.timezone && !base.some((o) => o.value === displayConfig.timezone)) {
      base.unshift({ value: displayConfig.timezone, label: displayConfig.timezone });
    }
    return base;
  }, [displayConfig.timezone, t]);

  const report = receipts.data;

  const handleConfirmPublishModal = () => {
    if (!preview.data || !preview.variables) return;
    if (publishMode === 'scheduled' && schedulesEnabled) {
      scheduleForm.submit();
    } else {
      change.mutate({ kind: 'publish', id: preview.variables, audience: preview.data });
    }
  };

  return (
    <PageContainer
      title={<h1>{t('notifications.announcementsTitle')}</h1>}
      extra={
        <Space>
          <Button
            icon={<ReloadOutlined />}
            loading={list.isFetching}
            onClick={() => void list.refetch()}
          >
            {t('common.refresh')}
          </Button>
          {can('manage') && (
            <Button
              type="primary"
              icon={<PlusOutlined />}
              data-testid="announcement-create-btn"
              onClick={() => edit(null)}
            >
              {t('notifications.newAnnouncement')}
            </Button>
          )}
        </Space>
      }
    >
      <div className="page-stack" data-testid="announcements-page">
        {list.isError && (
          <Alert
            type="error"
            showIcon
            title={formatApiErrorDescription(list.error)}
            action={
              <Button size="small" onClick={() => void list.refetch()}>
                {t('common.retry')}
              </Button>
            }
          />
        )}
        {loadDraft.error && <Alert type="error" showIcon title={formatApiErrorDescription(loadDraft.error)} />}
        {preview.error && <Alert type="error" showIcon title={formatApiErrorDescription(preview.error)} />}

        {!list.isError && (
          <Table<AnnouncementSummaryView>
            rowKey="id"
            dataSource={list.data?.items}
            loading={list.isFetching}
            scroll={{ x: 860 }}
            locale={{ emptyText: <Empty description={t('notifications.emptyAnnouncements')} /> }}
            pagination={{
              current: page,
              pageSize,
              total: list.data?.total,
              showSizeChanger: true,
              onChange: (p, size) => setParams({ page: String(p), pageSize: String(size) }),
            }}
            columns={[
              {
                title: t('notifications.colTitle'),
                dataIndex: 'title',
                ellipsis: true,
                render: (title: string, r) => (
                  <Space orientation="vertical" size={2}>
                    <span>{title}</span>
                    {r.publishFailedReason && (
                      <Tooltip title={r.publishFailedReason}>
                        <Typography.Text type="danger" style={{ fontSize: 12 }}>
                          {t('notifications.failedReasonPrefix', {
                            reason: r.publishFailedReason,
                          })}
                        </Typography.Text>
                      </Tooltip>
                    )}
                  </Space>
                ),
              },
              {
                title: t('common.status'),
                width: 120,
                render: (_, r) => {
                  const status = resolveAnnouncementStatus(r);
                  return (
                    <Tag
                      color={STATUS_TAG_COLOR[status]}
                      data-testid={`announcement-status-${status}`}
                    >
                      {t(`notifications.status.${status}`)}
                    </Tag>
                  );
                },
              },
              {
                title: t('notifications.colPublishTime'),
                width: 240,
                render: (_, r) => {
                  const status = resolveAnnouncementStatus(r);
                  if (r.publishedAtUtc) {
                    return formatDateTime(r.publishedAtUtc);
                  }
                  if (status === 'Scheduled' && r.scheduledAtUtc) {
                    const tz = r.scheduleTimezone || displayConfig.timezone;
                    const inScheduleTz = formatDateTimeWithOptions(r.scheduledAtUtc, undefined, {
                      timezone: tz,
                      dateFormat: displayConfig.dateFormat,
                    });
                    return (
                      <Space orientation="vertical" size={0}>
                        <span>{formatDateTime(r.scheduledAtUtc)}</span>
                        <Typography.Text type="secondary" style={{ fontSize: 12 }}>
                          {t('notifications.scheduledInfo', { time: inScheduleTz, tz })}
                        </Typography.Text>
                      </Space>
                    );
                  }
                  return t('notifications.notPublished');
                },
              },
              {
                title: t('common.actions'),
                width: 310,
                render: (_, item) => {
                  const status = resolveAnnouncementStatus(item);
                  const canPublishOrSchedule =
                    (status === 'Draft' || status === 'PublishFailed' || status === 'Expired') &&
                    !item.publishedAtUtc &&
                    can('publish');

                  return (
                    <Space wrap size={4}>
                      {(item.canEdit || status === 'PublishFailed' || status === 'Expired') &&
                        status !== 'Scheduled' &&
                        !item.publishedAtUtc &&
                        can('manage') && (
                          <Button
                            type="link"
                            size="small"
                            disabled={loadDraft.isPending}
                            onClick={() => loadDraft.mutate(item.id)}
                          >
                            {status === 'PublishFailed' || status === 'Expired'
                              ? t('notifications.actionReviseRetry')
                              : t('common.edit')}
                          </Button>
                        )}

                      {canPublishOrSchedule && (
                        <Button
                          type="link"
                          size="small"
                          icon={<SendOutlined />}
                          disabled={preview.isPending}
                          data-testid={`announcement-preview-btn-${item.id}`}
                          onClick={() => preview.mutate(item.id)}
                        >
                          {t('notifications.actionPreview')}
                        </Button>
                      )}

                      {status === 'Scheduled' && (can('publish') || can('withdraw')) && (
                        <Popconfirm
                          title={t('notifications.cancelScheduleConfirm')}
                          okText={t('common.confirm')}
                          cancelText={t('common.cancel')}
                          onConfirm={() =>
                            change.mutate({
                              kind: 'cancelSchedule',
                              id: item.id,
                              version: item.version,
                            })
                          }
                        >
                          <Button
                            type="link"
                            size="small"
                            danger
                            icon={<StopOutlined />}
                            data-testid={`announcement-cancel-schedule-btn-${item.id}`}
                          >
                            {t('notifications.actionCancelSchedule')}
                          </Button>
                        </Popconfirm>
                      )}

                      {item.scheduleId && schedulesEnabled && hasPermission('schedules.read') && (
                        <Button
                          type="link"
                          size="small"
                          icon={<ClockCircleOutlined />}
                          onClick={() => navigate('/operations/schedules')}
                        >
                          {t('notifications.traceLinkSchedules')}
                        </Button>
                      )}

                      {item.publishedAtUtc && can('receipts') && (
                        <Button
                          type="link"
                          size="small"
                          onClick={() => {
                            setReportPage(1);
                            setReportId(item.id);
                          }}
                        >
                          {t('notifications.actionReceipts')}
                        </Button>
                      )}

                      {item.publishedAtUtc && !item.withdrawnAtUtc && can('withdraw') && (
                        <Popconfirm
                          title={t('notifications.withdrawConfirm')}
                          okText={t('common.confirm')}
                          cancelText={t('common.cancel')}
                          onConfirm={() =>
                            change.mutate({ kind: 'withdraw', id: item.id, version: item.version })
                          }
                        >
                          <Button type="link" size="small" danger>
                            {t('notifications.actionWithdraw')}
                          </Button>
                        </Popconfirm>
                      )}
                    </Space>
                  );
                },
              },
            ]}
          />
        )}

        {/* Draft create/edit modal */}
        <Modal
          title={editing ? t('notifications.editDraft') : t('notifications.newAnnouncement')}
          open={editing !== undefined}
          width={650}
          destroyOnHidden
          closable={!upload.isPending && !save.isPending}
          cancelButtonProps={{ disabled: upload.isPending || save.isPending }}
          onCancel={() => {
            if (!upload.isPending && !save.isPending) {
              setIsDraftDirty(false);
              setEditing(undefined);
            }
          }}
          onOk={() => form.submit()}
          okText={t('notifications.saveDraft')}
          cancelText={t('common.cancel')}
          confirmLoading={save.isPending}
          okButtonProps={{ disabled: upload.isPending }}
        >
          <Form
            layout="vertical"
            form={form}
            preserve={false}
            clearOnDestroy
            onValuesChange={() => setIsDraftDirty(true)}
            onFinish={(values) => save.mutate(values)}
          >
            {formError && <Alert type="error" showIcon title={formError} style={{ marginBottom: 12 }} />}
            <Form.Item name="title" label={t('notifications.fieldTitle')} rules={[{ required: true }]}>
              <Input maxLength={180} />
            </Form.Item>
            <Form.Item name="summary" label={t('notifications.fieldSummary')}>
              <Input maxLength={500} />
            </Form.Item>
            <Form.Item name="body" label={t('notifications.fieldBody')} rules={[{ required: true }]}>
              <Input.TextArea rows={4} maxLength={20000} />
            </Form.Item>
            <Space>
              <Form.Item name="requireAcknowledgement" valuePropName="checked">
                <Checkbox>{t('notifications.fieldRequireAck')}</Checkbox>
              </Form.Item>
              <Form.Item name="all" valuePropName="checked">
                <Checkbox>{t('notifications.fieldAllUsers')}</Checkbox>
              </Form.Item>
            </Space>
            {!all && (
              <>
                <Form.Item name="departments" label={t('notifications.fieldDepartments')}>
                  <DepartmentTreeSelect multiple disableInactive />
                </Form.Item>
                <Form.Item name="roles" label={t('notifications.fieldRoles')}>
                  <RoleSelect />
                </Form.Item>
                <Form.Item name="users" label={t('notifications.fieldUsers')}>
                  <UserSelect mode="multiple" />
                </Form.Item>
              </>
            )}
            {!filesEnabled ? (
              <Typography.Text type="secondary">
                {t('notifications.storageUnavailable')}
              </Typography.Text>
            ) : storage.error ? (
              <Alert type="warning" showIcon title={t('notifications.storageUnavailable')} />
            ) : storage.isLoading ? (
              <span>{t('notifications.loadingStorage')}</span>
            ) : storage.data?.fileStorageEnabled ? (
              <Upload
                showUploadList={false}
                disabled={upload.isPending || files.length >= 10}
                beforeUpload={(file) => {
                  upload.mutate(file);
                  return false;
                }}
              >
                <Button icon={<PaperClipOutlined />} loading={upload.isPending}>
                  {t('notifications.addAttachment')}
                </Button>
              </Upload>
            ) : (
              <span>{t('notifications.storageUnavailable')}</span>
            )}
            {upload.error && <Alert type="error" title={formatApiErrorDescription(upload.error)} style={{ marginTop: 8 }} />}
            <div style={{ marginTop: 8 }}>
              {files.map((file) => (
                <Tag
                  key={file.id}
                  closable
                  onClose={() => {
                    setIsDraftDirty(true);
                    setFiles(files.filter((f) => f.id !== file.id));
                  }}
                >
                  {file.name}
                </Tag>
              ))}
            </div>
          </Form>
        </Modal>

        {/* Audience preview + immediate / scheduled publish modal */}
        <Modal
          open={!!preview.data}
          title={t('notifications.previewModalTitle')}
          width={640}
          destroyOnHidden
          okText={
            publishMode === 'scheduled' && schedulesEnabled
              ? t('notifications.scheduleSubmit')
              : t('notifications.modeImmediate')
          }
          cancelText={t('common.cancel')}
          confirmLoading={change.isPending || scheduleMutation.isPending}
          onCancel={() => {
            setScheduleError(null);
            preview.reset();
          }}
          onOk={handleConfirmPublishModal}
        >
          <Space orientation="vertical" size={12} style={{ width: '100%' }} data-testid="announcement-publish-modal">
            <h3 style={{ margin: 0 }}>{preview.data?.title}</h3>
            <p style={{ whiteSpace: 'pre-wrap', margin: 0 }}>{preview.data?.body}</p>
            <Alert
              type="info"
              showIcon
              title={t('notifications.previewCount', { count: preview.data?.count ?? 0 })}
              description={
                <Space orientation="vertical" size={4}>
                  {preview.data?.sample?.length ? (
                    <span>{preview.data.sample.join('、')}</span>
                  ) : null}
                  {preview.data?.ruleSummary && <span>{preview.data.ruleSummary}</span>}
                </Space>
              }
            />

            <Radio.Group
              value={schedulesEnabled ? publishMode : 'immediate'}
              optionType="button"
              buttonStyle="solid"
              data-testid="announcement-publish-mode"
              onChange={(e) => {
                setScheduleError(null);
                setPublishMode(e.target.value);
              }}
              options={[
                { value: 'immediate', label: t('notifications.modeImmediate') },
                {
                  value: 'scheduled',
                  label: t('notifications.modeScheduled'),
                  disabled: !schedulesEnabled,
                },
              ]}
            />

            {!schedulesEnabled && (
              <Alert
                type="warning"
                showIcon
                data-testid="announcement-scheduler-disabled-alert"
                title={t('notifications.schedulerDisabledNotice')}
              />
            )}

            {publishMode === 'scheduled' && schedulesEnabled ? (
              <>
                <Alert
                  type="info"
                  showIcon
                  data-testid="announcement-dynamic-audience-notice"
                  title={t('notifications.previewDynamicNotice')}
                />
                {scheduleError && <Alert type="error" showIcon title={scheduleError} />}
                <Form<ScheduleFormValues>
                  form={scheduleForm}
                  layout="vertical"
                  onFinish={(values) => {
                    if (!preview.data || !preview.variables) return;
                    setScheduleError(null);
                    scheduleMutation.mutate({
                      id: preview.variables,
                      version: preview.data.version,
                      values,
                    });
                  }}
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

        {/* Receipts modal */}
        <Modal
          open={!!reportId}
          title={t('notifications.receiptsTitle')}
          width={820}
          destroyOnHidden
          onCancel={() => setReportId(undefined)}
          footer={null}
        >
          <Space orientation="vertical" size={12} style={{ width: '100%' }}>
            <Button icon={<ReloadOutlined />} onClick={() => void receipts.refetch()}>
              {t('notifications.refreshReceipts')}
            </Button>
            {receipts.error && <Alert type="error" title={formatApiErrorDescription(receipts.error)} />}
            {!receipts.isError && report && (
              <p style={{ margin: 0 }} data-testid="announcement-receipts-summary">
                {t('notifications.receiptsSummary', {
                  total: report.total,
                  delivered: report.delivered,
                  read: report.read,
                  acknowledged: report.acknowledged,
                })}
              </p>
            )}
            {!receipts.isError && (
              <Table<ReceiptReport['items'][number]>
                rowKey="userId"
                loading={receipts.isFetching}
                size="small"
                dataSource={report?.items}
                scroll={{ x: 650 }}
                locale={{ emptyText: <Empty description={t('notifications.receiptsEmpty')} /> }}
                pagination={{
                  current: reportPage,
                  pageSize: reportSize,
                  total: report?.total,
                  showSizeChanger: true,
                  onChange: (p, size) => {
                    setReportPage(p);
                    setReportSize(size);
                  },
                }}
                columns={[
                  { title: t('notifications.receiptsColUser'), dataIndex: 'name' },
                  {
                    title: t('notifications.receiptsColDelivered'),
                    dataIndex: 'deliveredAtUtc',
                    render: (date?: string) =>
                      date ? formatDateTime(date) : t('notifications.receiptsIncomplete'),
                  },
                  {
                    title: t('notifications.receiptsColRead'),
                    dataIndex: 'readAtUtc',
                    render: (date?: string) =>
                      date ? formatDateTime(date) : t('notifications.receiptsIncomplete'),
                  },
                  {
                    title: t('notifications.receiptsColAck'),
                    dataIndex: 'acknowledgedAtUtc',
                    render: (date?: string) =>
                      date ? formatDateTime(date) : t('notifications.receiptsIncomplete'),
                  },
                ]}
              />
            )}
          </Space>
        </Modal>
      </div>
    </PageContainer>
  );
}
