import { PageContainer } from '@ant-design/pro-components/layout';
import { ProTable, type ProColumns } from '@ant-design/pro-components/table';
import React, { useMemo, useState } from 'react';
import {
  App as AntdApp,
  Button,
  Empty,
  Form,
  Input,
  Popconfirm,
  Select,
  Space,
  Switch,
  Tag,
  Tooltip,
  Typography,
} from 'antd';
import {
  DashboardOutlined,
  DeleteOutlined,
  EditOutlined,
  PlayCircleOutlined,
  PlusOutlined,
  ReloadOutlined,
} from '@ant-design/icons';
import { keepPreviousData, useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useSearchParams } from 'react-router-dom';
import { useDisplayFormat } from '@/app/providers/UserPreferencesContext';
import { SearchForm } from '@/shared/components/SearchForm';
import { useResizableColumns } from '@/shared/hooks/useResizableColumns';
import { useI18n } from '@/shared/i18n';
import { recurringTasksApi } from '../api';
import { recurringTasksKeys } from '../api/queryKeys';
import { RecurringTaskModal } from '../components/RecurringTaskModal';
import type { RecurringTaskDto, RecurringTasksListQuery } from '../types';

interface SearchValues {
  keyword?: string;
  templateKey?: string;
  isEnabled?: 'true' | 'false' | '';
}

export const RecurringJobsPage: React.FC = () => {
  const { message } = AntdApp.useApp();
  const { t } = useI18n();
  const qc = useQueryClient();
  const { formatDateTime } = useDisplayFormat();
  const [searchParams, setSearchParams] = useSearchParams();
  const [searchForm] = Form.useForm<SearchValues>();
  const [modalOpen, setModalOpen] = useState(false);
  const [editingTask, setEditingTask] = useState<RecurringTaskDto | null>(null);

  const page = Math.min(100000, Math.max(1, Math.trunc(Number(searchParams.get('page'))) || 1));
  const pageSize = Math.min(100, Math.max(1, Math.trunc(Number(searchParams.get('pageSize'))) || 20));
  const keywordParam = searchParams.get('keyword') ?? '';
  const templateParam = searchParams.get('templateKey') ?? '';
  const enabledParam = searchParams.get('isEnabled') ?? '';

  const queryParams: RecurringTasksListQuery = useMemo(
    () => ({
      page,
      pageSize,
      keyword: keywordParam || undefined,
      templateKey: templateParam || undefined,
      isEnabled: enabledParam === 'true' ? true : enabledParam === 'false' ? false : undefined,
    }),
    [enabledParam, keywordParam, page, pageSize, templateParam],
  );

  const templatesQuery = useQuery({
    queryKey: recurringTasksKeys.templates,
    queryFn: ({ signal }) => recurringTasksApi.listTemplates(signal),
  });

  const listQuery = useQuery({
    queryKey: recurringTasksKeys.list(queryParams),
    queryFn: ({ signal }) => recurringTasksApi.list(page, pageSize, signal, queryParams),
    placeholderData: keepPreviousData,
  });

  const toggleMutation = useMutation({
    mutationFn: ({ id, isEnabled }: { id: string; isEnabled: boolean }) =>
      recurringTasksApi.toggle(id, isEnabled),
    onSuccess: async () => {
      message.success(t('jobs.recurringToggleSuccess'));
      await qc.invalidateQueries({ queryKey: recurringTasksKeys.all });
    },
  });

  const triggerMutation = useMutation({
    mutationFn: (id: string) => recurringTasksApi.trigger(id),
    onSuccess: async () => {
      message.success(t('jobs.recurringTriggerSuccess'));
      await qc.invalidateQueries({ queryKey: recurringTasksKeys.all });
    },
  });

  const deleteMutation = useMutation({
    mutationFn: (id: string) => recurringTasksApi.remove(id),
    onSuccess: async () => {
      message.success(t('jobs.recurringDeleteSuccess'));
      await qc.invalidateQueries({ queryKey: recurringTasksKeys.all });
    },
  });

  const handleSearch = (values: SearchValues) => {
    const next = new URLSearchParams();
    next.set('page', '1');
    next.set('pageSize', String(pageSize));
    if (values.keyword?.trim()) next.set('keyword', values.keyword.trim());
    if (values.templateKey) next.set('templateKey', values.templateKey);
    if (values.isEnabled === 'true' || values.isEnabled === 'false') {
      next.set('isEnabled', values.isEnabled);
    }
    setSearchParams(next);
  };

  const handleReset = () => {
    searchForm.resetFields();
    setSearchParams(new URLSearchParams({ page: '1', pageSize: String(pageSize) }));
  };

  const columns = useMemo<ProColumns<RecurringTaskDto>[]>(
    () => [
      {
        title: t('jobs.recurringColKey'),
        dataIndex: 'taskKey',
        key: 'taskKey',
        width: 220,
        render: (_, record) => (
          <Space size={6}>
            <Typography.Text code>{record.taskKey}</Typography.Text>
            {record.isBuiltIn && <Tag color="blue">{t('jobs.recurringBuiltInTag')}</Tag>}
          </Space>
        ),
      },
      {
        title: t('jobs.recurringColName'),
        dataIndex: 'name',
        key: 'name',
        width: 180,
      },
      {
        title: t('jobs.recurringColTemplate'),
        dataIndex: 'templateDisplayName',
        key: 'templateDisplayName',
        width: 180,
        render: (_, record) => (
          <Space size={4}>
            <span>{record.templateDisplayName}</span>
            {!record.templateAvailable && (
              <Tag color="warning">{t('jobs.recurringTemplateDisabledTag')}</Tag>
            )}
          </Space>
        ),
      },
      {
        title: t('jobs.recurringColCron'),
        dataIndex: 'cronExpression',
        key: 'cronExpression',
        width: 200,
        render: (_, record) => (
          <Space size={6}>
            <Typography.Text code>{record.cronExpression}</Typography.Text>
            <Tag>{record.timezone}</Tag>
          </Space>
        ),
      },
      {
        title: t('jobs.recurringColNext'),
        dataIndex: 'nextExecutionUtc',
        key: 'nextExecutionUtc',
        width: 170,
        render: (_, record) =>
          record.nextExecutionUtc ? formatDateTime(record.nextExecutionUtc) : '—',
      },
      {
        title: t('jobs.recurringColLastTriggered'),
        dataIndex: 'lastTriggeredAtUtc',
        key: 'lastTriggeredAtUtc',
        width: 170,
        render: (_, record) =>
          record.lastTriggeredAtUtc ? formatDateTime(record.lastTriggeredAtUtc) : '—',
      },
      {
        title: t('jobs.recurringColStatus'),
        dataIndex: 'isEnabled',
        key: 'isEnabled',
        width: 100,
        render: (_, record) => (
          <Switch
            size="small"
            checked={record.isEnabled}
            checkedChildren={t('jobs.recurringEnabled')}
            unCheckedChildren={t('jobs.recurringDisabled')}
            loading={toggleMutation.isPending}
            data-testid={`recurring-toggle-${record.taskKey}`}
            onChange={(checked) => toggleMutation.mutate({ id: record.id, isEnabled: checked })}
          />
        ),
      },
      {
        title: t('common.actions'),
        key: 'actions',
        fixed: 'right',
        render: (_, record) => (
          <Space className="table-row-actions" size={2}>
            <Button
              type="link"
              size="small"
              icon={<PlayCircleOutlined />}
              disabled={!record.isEnabled || !record.templateAvailable}
              loading={triggerMutation.isPending}
              data-testid={`recurring-trigger-${record.taskKey}`}
              onClick={() => triggerMutation.mutate(record.id)}
            >
              {t('jobs.recurringTriggerNow')}
            </Button>
            <Button
              type="link"
              size="small"
              icon={<EditOutlined />}
              data-testid={`recurring-edit-${record.taskKey}`}
              onClick={() => {
                setEditingTask(record);
                setModalOpen(true);
              }}
            >
              {t('common.edit')}
            </Button>
            {record.isBuiltIn ? (
              <Tooltip title={t('jobs.recurringBuiltInDeleteTip')}>
                <Button type="link" size="small" danger icon={<DeleteOutlined />} disabled>
                  {t('common.delete')}
                </Button>
              </Tooltip>
            ) : (
              <Popconfirm
                title={t('jobs.recurringDeleteConfirm', { name: record.name })}
                onConfirm={() => deleteMutation.mutate(record.id)}
              >
                <Button
                  type="link"
                  size="small"
                  danger
                  icon={<DeleteOutlined />}
                  data-testid={`recurring-delete-${record.taskKey}`}
                >
                  {t('common.delete')}
                </Button>
              </Popconfirm>
            )}
          </Space>
        ),
      },
    ],
    [deleteMutation, formatDateTime, t, toggleMutation, triggerMutation],
  );

  const { columns: resizableColumns, components: tableComponents } = useResizableColumns(columns, {
    tableKey: 'jobs.recurring.list',
  });

  return (
    <PageContainer
      title={<h1>{t('jobs.recurringTitle')}</h1>}
      content={t('jobs.recurringSubtitle')}
      extra={
        <Space>
          <Button
            type="primary"
            icon={<PlusOutlined />}
            data-testid="recurring-create-btn"
            onClick={() => {
              setEditingTask(null);
              setModalOpen(true);
            }}
          >
            {t('jobs.recurringCreate')}
          </Button>
          <Button
            icon={<DashboardOutlined />}
            href="/hangfire/recurring"
            target="_blank"
            rel="noopener noreferrer"
          >
            {t('jobs.recurringOpenMonitor')}
          </Button>
          <Button
            icon={<ReloadOutlined />}
            onClick={() => void listQuery.refetch()}
            loading={listQuery.isFetching}
          >
            {t('common.refresh')}
          </Button>
        </Space>
      }
    >
      <div className="page-stack" data-testid="recurring-jobs-page">
        <SearchForm<SearchValues>
          form={searchForm}
          onSearch={handleSearch}
          onReset={handleReset}
          loading={listQuery.isFetching}
          primaryFields={
            <>
              <Form.Item name="keyword" label={t('jobs.recurringFilterKeyword')}>
                <Input allowClear style={{ width: 200 }} />
              </Form.Item>
              <Form.Item name="templateKey" label={t('jobs.recurringFilterTemplate')}>
                <Select
                  allowClear
                  style={{ width: 200 }}
                  placeholder={t('common.all')}
                  options={(templatesQuery.data ?? []).map((tpl) => ({
                    value: tpl.templateKey,
                    label: tpl.displayName,
                  }))}
                />
              </Form.Item>
              <Form.Item name="isEnabled" label={t('jobs.recurringFilterEnabled')}>
                <Select
                  allowClear
                  style={{ width: 130 }}
                  placeholder={t('common.all')}
                  options={[
                    { value: 'true', label: t('jobs.recurringEnabled') },
                    { value: 'false', label: t('jobs.recurringDisabled') },
                  ]}
                />
              </Form.Item>
            </>
          }
        />

        <ProTable<RecurringTaskDto>
          rowKey="id"
          headerTitle={t('jobs.recurringTableTitle')}
          search={false}
          options={false}
          columns={resizableColumns}
          components={tableComponents}
          dataSource={listQuery.data?.items ?? []}
          loading={listQuery.isLoading}
          scroll={{ x: 'max-content' }}
          locale={{
            emptyText: (
              <Empty image={Empty.PRESENTED_IMAGE_SIMPLE} description={t('jobs.recurringEmpty')} />
            ),
          }}
          pagination={{
            current: listQuery.data?.page ?? page,
            pageSize: listQuery.data?.pageSize ?? pageSize,
            total: listQuery.data?.total ?? 0,
            showSizeChanger: true,
            showTotal: (total) => t('jobs.recurringTotal', { total }),
            onChange: (nextPage, nextPageSize) => {
              const next = new URLSearchParams(searchParams);
              next.set('page', String(nextPage));
              next.set('pageSize', String(nextPageSize));
              setSearchParams(next);
            },
          }}
        />
      </div>

      {modalOpen && (
        <RecurringTaskModal
          task={editingTask}
          templates={templatesQuery.data ?? []}
          onClose={() => {
            setModalOpen(false);
            setEditingTask(null);
          }}
        />
      )}
    </PageContainer>
  );
};
