import { useCallback, useMemo, useState } from 'react';
import { PageContainer } from '@ant-design/pro-components/layout';
import {
  App,
  Button,
  Empty,
  Space,
  Table,
  Tag,
  Tooltip,
  Typography,
  type TableColumnsType,
} from 'antd';
import {
  PlusOutlined,
  ReloadOutlined,
  SendOutlined,
  StopOutlined,
} from '@ant-design/icons';
import { keepPreviousData, useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useSearchParams } from 'react-router-dom';
import { ApiError } from '@/api/client';
import { useAuthAccess } from '@/app/providers/AuthContext';
import { useDisplayFormat } from '@/app/providers/UserPreferencesContext';
import { formatDateTime as formatDateTimeWithOptions } from '@/shared/utils/format';
import { useResizableColumns } from '@/shared/hooks/useResizableColumns';
import { TableRowActions } from '@/shared/components/TableRowActions';
import { useI18n } from '@/shared/i18n';
import { announcementsApi } from '../api';
import { AnnouncementDraftModal } from '../components/AnnouncementDraftModal';
import { AnnouncementPublishModal } from '../components/AnnouncementPublishModal';
import { AnnouncementReceiptsModal } from '../components/AnnouncementReceiptsModal';
import { ANNOUNCEMENT_ACTIONS } from '../constants/buttonCodes';
import { announcementsKeys, notificationsKeys } from '../api/queryKeys';
import type {
  AnnouncementLifecycleStatus,
  AnnouncementSummaryView,
  AnnouncementView,
} from '../types';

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
  const { hasPermission, hasButton, isModuleEnabled } = useAuthAccess();
  const can = useCallback(
    (action: keyof typeof ANNOUNCEMENT_ACTIONS) => {
      const { permission, button } = ANNOUNCEMENT_ACTIONS[action];
      return hasPermission(permission) && hasButton(button);
    },
    [hasButton, hasPermission],
  );
  const filesEnabled = isModuleEnabled('files');

  const { formatDateTime, displayConfig } = useDisplayFormat();
  const qc = useQueryClient();
  const [params, setParams] = useSearchParams();
  const page = Math.min(100000, Math.max(1, Math.trunc(Number(params.get('page'))) || 1));
  const pageSize = Math.min(100, Math.max(1, Math.trunc(Number(params.get('pageSize'))) || 20));

  const [editing, setEditing] = useState<AnnouncementView | null>();
  const [reportId, setReportId] = useState<string>();

  const list = useQuery({
    queryKey: announcementsKeys.list(page, pageSize),
    queryFn: ({ signal }) => announcementsApi.list(page, pageSize, signal),
    placeholderData: keepPreviousData,
  });

  const loadDraft = useMutation({
    mutationFn: (id: string) =>
      qc.fetchQuery({
        queryKey: announcementsKeys.detail(id),
        staleTime: 0,
        queryFn: ({ signal }) => announcementsApi.get(id, signal),
      }),
    onSuccess: (row) => setEditing(row),
  });

  const preview = useMutation({
    mutationFn: announcementsApi.preview,
  });

  const change = useMutation({
    mutationFn: async (
      input:
        | { kind: 'withdraw'; id: string; version: string }
        | { kind: 'cancelSchedule'; id: string; version: string },
    ) => {
      if (input.kind === 'withdraw') {
        await announcementsApi.withdraw(input.id, input.version);
      } else {
        await announcementsApi.cancelSchedule(input.id, input.version);
      }
    },
    onSuccess: (_, input) => {
      if (input.kind === 'withdraw') {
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
  });

  const loadDraftMutate = loadDraft.mutate;
  const loadDraftPending = loadDraft.isPending;
  const previewMutate = preview.mutate;
  const previewPending = preview.isPending;
  const changeMutate = change.mutate;

  const tableColumns = useMemo<TableColumnsType<AnnouncementSummaryView>>(
    () => [
      {
        title: t('notifications.colTitle'),
        dataIndex: 'title',
        width: 260,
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
        key: 'actions',
        fixed: 'right',
        render: (_, item) => {
          const status = resolveAnnouncementStatus(item);
          const canPublishOrSchedule =
            (status === 'Draft' || status === 'PublishFailed' || status === 'Expired') &&
            !item.publishedAtUtc &&
            can('publish');

          return (
            <TableRowActions
              items={[
                (item.canEdit || status === 'PublishFailed' || status === 'Expired') &&
                  status !== 'Scheduled' &&
                  !item.publishedAtUtc &&
                  can('manage') && {
                    key: 'edit',
                    label:
                      status === 'PublishFailed' || status === 'Expired'
                        ? t('notifications.actionReviseRetry')
                        : t('common.edit'),
                    disabled: loadDraftPending,
                    onClick: () => loadDraftMutate(item.id),
                  },
                canPublishOrSchedule && {
                  key: 'preview',
                  label: t('notifications.actionPreview'),
                  icon: <SendOutlined />,
                  disabled: previewPending,
                  testId: `announcement-preview-btn-${item.id}`,
                  onClick: () => previewMutate(item.id),
                },
                status === 'Scheduled' &&
                  (can('publish') || can('withdraw')) && {
                    key: 'cancelSchedule',
                    label: t('notifications.actionCancelSchedule'),
                    icon: <StopOutlined />,
                    danger: true,
                    testId: `announcement-cancel-schedule-btn-${item.id}`,
                    confirm: {
                      title: t('notifications.cancelScheduleConfirm'),
                      onConfirm: () =>
                        changeMutate({
                          kind: 'cancelSchedule',
                          id: item.id,
                          version: item.version,
                        }),
                    },
                  },
                Boolean(item.publishedAtUtc) &&
                  can('receipts') && {
                    key: 'receipts',
                    label: t('notifications.actionReceipts'),
                    onClick: () => setReportId(item.id),
                  },
                Boolean(item.publishedAtUtc) &&
                  !item.withdrawnAtUtc &&
                  can('withdraw') && {
                    key: 'withdraw',
                    label: t('notifications.actionWithdraw'),
                    danger: true,
                    confirm: {
                      title: t('notifications.withdrawConfirm'),
                      onConfirm: () =>
                        changeMutate({ kind: 'withdraw', id: item.id, version: item.version }),
                    },
                  },
              ]}
            />
          );
        },
      },
    ],
    [can, changeMutate, displayConfig.dateFormat, displayConfig.timezone, formatDateTime, loadDraftMutate, loadDraftPending, previewMutate, previewPending, t],
  );

  const { columns: resizableColumns, components: tableComponents } = useResizableColumns(
    tableColumns,
    { tableKey: 'notifications.announcements' },
  );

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
              onClick={() => setEditing(null)}
            >
              {t('notifications.newAnnouncement')}
            </Button>
          )}
        </Space>
      }
    >
      <div className="page-stack" data-testid="announcements-page">
        <Table<AnnouncementSummaryView>
            rowKey="id"
            dataSource={list.data?.items}
            loading={list.isFetching}
            scroll={{ x: 'max-content' }}
            locale={{ emptyText: <Empty description={t('notifications.emptyAnnouncements')} /> }}
            pagination={{
              current: page,
              pageSize,
              total: list.data?.total,
              showSizeChanger: true,
              onChange: (p, size) => setParams({ page: String(p), pageSize: String(size) }),
            }}
            columns={resizableColumns}
            components={tableComponents}
          />

        {/* Draft create/edit modal */}
        {editing !== undefined && (
          <AnnouncementDraftModal
            key={editing?.id ?? 'new'}
            editing={editing}
            filesEnabled={filesEnabled}
            onClose={() => setEditing(undefined)}
            onSaved={(isNew) => {
              setEditing(undefined);
              if (isNew) setParams({ pageSize: String(pageSize) });
            }}
          />
        )}

        {/* Audience preview + immediate / scheduled publish modal */}
        {preview.data && preview.variables && (
          <AnnouncementPublishModal
            key={`${preview.variables}:${preview.data.version}`}
            announcementId={preview.variables}
            previewData={preview.data}
            onClose={() => preview.reset()}
          />
        )}

        {/* Receipts modal */}
        {reportId && (
          <AnnouncementReceiptsModal
            key={reportId}
            announcementId={reportId}
            onClose={() => setReportId(undefined)}
          />
        )}
      </div>
    </PageContainer>
  );
}
