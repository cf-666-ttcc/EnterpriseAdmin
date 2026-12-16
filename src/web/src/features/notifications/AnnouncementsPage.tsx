import { useEffect, useState } from 'react';
import { PageContainer } from '@ant-design/pro-components/layout';
import { App, Alert, Button, Checkbox, Empty, Form, Input, Modal, Popconfirm, Space, Table, Tag, Upload } from 'antd';
import { PaperClipOutlined, PlusOutlined, ReloadOutlined, SendOutlined } from '@ant-design/icons';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useSearchParams } from 'react-router-dom';
import { applyApiFormError } from '@/shared/formErrors';
import { useAuth } from '@/app/AuthContext';
import { useDisplayFormat } from '@/app/UserPreferencesContext';
import { DepartmentTreeSelect, RoleSelect, UserSelect } from '@/shared/components/OrgSelectors';
import { filesApi } from '@/features/files/api';
import { filesKeys } from '@/features/files/queryKeys';
import { announcementsApi } from './api';
import { ANNOUNCEMENT_ACTIONS } from './buttonCodes';
import { announcementsKeys, notificationsKeys } from './queryKeys';
import type { Announcement, AnnouncementForm, AnnouncementSummary, AudiencePreview, ReceiptReport } from './types';

export function AnnouncementsPage() {
  const { message } = App.useApp();
  const { hasPermission, hasButton } = useAuth();
  const can = (action: keyof typeof ANNOUNCEMENT_ACTIONS) => {
    const { permission, button } = ANNOUNCEMENT_ACTIONS[action];
    return hasPermission(permission) && hasButton(button);
  };
  const { formatDateTime } = useDisplayFormat();
  const qc = useQueryClient();
  const [params, setParams] = useSearchParams();
  const page = Math.min(100000, Math.max(1, Math.trunc(Number(params.get('page'))) || 1));
  const pageSize = Math.min(100, Math.max(1, Math.trunc(Number(params.get('pageSize'))) || 20));
  const [form] = Form.useForm<AnnouncementForm>();
  const all = Form.useWatch('all', form);
  const [formError, setFormError] = useState<string | null>(null);
  const [editing, setEditing] = useState<Announcement | null>();
  const [files, setFiles] = useState<{ id: string; name: string }[]>([]);
  const [reportId, setReportId] = useState<string>();
  const [reportPage, setReportPage] = useState(1);
  const [reportSize, setReportSize] = useState(20);
  const list = useQuery({
    queryKey: announcementsKeys.list(page, pageSize),
    queryFn: ({ signal }) => announcementsApi.list(page, pageSize, signal),
  });
  const storage = useQuery({
    queryKey: filesKeys.purposes, queryFn: ({ signal }) => filesApi.getPurposes(signal), enabled: editing !== undefined,
  });
  const receipts = useQuery({
    queryKey: announcementsKeys.receipts(reportId, reportPage, reportSize), enabled: !!reportId,
    queryFn: ({ signal }) => announcementsApi.receipts(reportId!, reportPage, reportSize, signal),
  });
  const upload = useMutation({
    mutationFn: (file: File) => filesApi.upload(file, 'announcement'),
    onSuccess: (result, file) => setFiles(current => [...current, { id: result.id, name: file.name }]),
  });
  const edit = (row: Announcement | null) => {
    setFormError(null);
    upload.reset();
    setEditing(row);
    setFiles(row?.files.map((id, i) => ({ id, name: '附件 ' + (i + 1) })) ?? []);
  };
  useEffect(() => {
    if (editing !== undefined) {
      form.resetFields();
      if (editing) form.setFieldsValue({
        title: editing.title, body: editing.body, summary: editing.summary,
        requireAcknowledgement: editing.requireAcknowledgement, ...editing.audience,
      });
    }
  }, [editing, form]);
  const loadDraft = useMutation({
    mutationFn: (id: string) => qc.fetchQuery({
      queryKey: announcementsKeys.detail(id), staleTime: 0,
      queryFn: ({ signal }) => announcementsApi.get(id, signal),
    }),
    onSuccess: edit,
  });
  const save = useMutation({
    mutationFn: ({ all, departments, roles, users, ...fields }: AnnouncementForm) =>
      announcementsApi.save(editing?.id, {
        ...fields, requireAcknowledgement: !!fields.requireAcknowledgement,
        version: editing?.version, files: files.map(f => f.id),
        audience: { all: !!all, departments: all ? [] : departments ?? [],
          roles: all ? [] : roles ?? [], users: all ? [] : users ?? [] },
      }),
    onSuccess: () => {
      setEditing(undefined);
      if (!editing) setParams({ pageSize: String(pageSize) });
      return qc.invalidateQueries({ queryKey: announcementsKeys.all });
    },
    onError: err => setFormError(applyApiFormError(form, err, {
      validFields: new Set(['title', 'summary', 'body', 'departments', 'users', 'roles']),
      fallbackMessage: '保存草稿失败',
    }).bannerMessage),
  });
  const preview = useMutation({ mutationFn: announcementsApi.preview });
  const change = useMutation({
    mutationFn: async (input: { id: string; audience: AudiencePreview } | { id: string; version: string }) => {
      if ('audience' in input) await announcementsApi.publish(input.id, input.audience);
      else await announcementsApi.withdraw(input.id, input.version);
    },
    onSuccess: (_, input) => {
      void message.success('audience' in input ? '已发布，投递进度可在任务中心查看' : '已撤回');
      return Promise.all([
        qc.invalidateQueries({ queryKey: announcementsKeys.all }),
        qc.invalidateQueries({ queryKey: notificationsKeys.all }),
      ]);
    },
    onSettled: () => preview.reset(),
  });
  const report = receipts.data;
  return <PageContainer title={<h1>公告管理</h1>} extra={<Space>
    <Button icon={<ReloadOutlined />} onClick={() => void list.refetch()}>刷新</Button>
    {can('manage') && <Button type="primary" icon={<PlusOutlined />} onClick={() => edit(null)}>新建公告</Button>}
  </Space>}>
    {list.error && <Alert type="error" title={list.error.message} />}
    {loadDraft.error && <Alert type="error" title={loadDraft.error.message} />}
    {preview.error && <Alert type="error" title={preview.error.message} />}
    {!list.isError && <Table<AnnouncementSummary> rowKey="id" dataSource={list.data?.items} loading={list.isFetching} scroll={{ x: 720 }}
      locale={{ emptyText: <Empty description="暂无公告" /> }}
      pagination={{ current: page, pageSize, total: list.data?.total, showSizeChanger: true,
        onChange: (p, size) => setParams({ page: String(p), pageSize: String(size) }) }}
      columns={[
        { title: '标题', dataIndex: 'title', ellipsis: true },
        { title: '状态', width: 100, render: (_, r) => r.withdrawnAtUtc ? <Tag>已撤回</Tag>
          : r.publishedAtUtc ? <Tag color="success">已发布</Tag> : <Tag color="blue">草稿</Tag> },
        { title: '发布时间', width: 200, render: (_, r) => r.publishedAtUtc ? formatDateTime(r.publishedAtUtc) : '未发布' },
        { title: '操作', width: 250, render: (_, item) => <Space>
          {item.canEdit && can('manage') && <Button type="link" disabled={loadDraft.isPending} onClick={() => loadDraft.mutate(item.id)}>编辑</Button>}
          {!item.publishedAtUtc && can('publish') && <Button type="link" icon={<SendOutlined />}
            disabled={preview.isPending} onClick={() => preview.mutate(item.id)}>预览受众</Button>}
          {item.publishedAtUtc && can('receipts') && <Button type="link" onClick={() => { setReportPage(1); setReportId(item.id); }}>查看回执</Button>}
          {item.publishedAtUtc && !item.withdrawnAtUtc && can('withdraw') &&
            <Popconfirm title="撤回公告并停止附件访问？" onConfirm={() => change.mutate({ id: item.id, version: item.version })}>
              <Button type="link" danger>撤回</Button>
            </Popconfirm>}
        </Space> },
      ]} />}
    <Modal title={editing ? '编辑草稿' : '新建公告'} open={editing !== undefined} width={650} destroyOnHidden
      closable={!upload.isPending && !save.isPending} cancelButtonProps={{ disabled: upload.isPending || save.isPending }}
      onCancel={() => { if (!upload.isPending && !save.isPending) setEditing(undefined); }} onOk={() => form.submit()} okText="保存草稿"
      confirmLoading={save.isPending} okButtonProps={{ disabled: upload.isPending }}>
      <Form layout="vertical" form={form} preserve={false} clearOnDestroy onFinish={values => save.mutate(values)}>
        {formError && <Alert type="error" title={formError} />}
        <Form.Item name="title" label="标题" rules={[{ required: true }]}><Input maxLength={180} /></Form.Item>
        <Form.Item name="summary" label="摘要"><Input maxLength={500} /></Form.Item>
        <Form.Item name="body" label="正文" rules={[{ required: true }]}><Input.TextArea rows={4} maxLength={20000} /></Form.Item>
        <Space>
          <Form.Item name="requireAcknowledgement" valuePropName="checked"><Checkbox>需要确认</Checkbox></Form.Item>
          <Form.Item name="all" valuePropName="checked"><Checkbox>全体在职用户</Checkbox></Form.Item>
        </Space>
        {!all && <>
          <Form.Item name="departments" label="部门（部门、角色、指定用户取并集，同一用户只收一次）"><DepartmentTreeSelect multiple disableInactive /></Form.Item>
          <Form.Item name="roles" label="角色"><RoleSelect /></Form.Item>
          <Form.Item name="users" label="指定用户"><UserSelect mode="multiple" /></Form.Item>
        </>}
        {storage.error ? <Alert type="error" title={storage.error.message} />
          : storage.isLoading ? '正在读取附件设置…' : storage.data?.fileStorageEnabled ? <Upload showUploadList={false} disabled={upload.isPending || files.length >= 10}
          beforeUpload={file => { upload.mutate(file); return false; }}>
          <Button icon={<PaperClipOutlined />} loading={upload.isPending}>添加附件</Button>
        </Upload> : <span>文件服务不可用，可保存纯文本公告</span>}
        {upload.error && <Alert type="error" title={upload.error.message} />}
        {files.map(file => <Tag key={file.id} closable onClose={() => setFiles(files.filter(f => f.id !== file.id))}>{file.name}</Tag>)}
      </Form>
    </Modal>
    <Modal open={!!preview.data} title="确认受众" okText="立即发布" confirmLoading={change.isPending}
      onCancel={() => preview.reset()} onOk={() => change.mutate({ id: preview.variables!, audience: preview.data! })}>
      <h3>{preview.data?.title}</h3>
      <p style={{ whiteSpace: 'pre-wrap' }}>{preview.data?.body}</p>
      <Alert type="info" title={'共 ' + preview.data?.count + ' 位收件人'} description={preview.data?.sample.join('、')} />
    </Modal>
    <Modal open={!!reportId} title="回执统计" width={820} onCancel={() => setReportId(undefined)} footer={null}>
      <Button icon={<ReloadOutlined />} onClick={() => void receipts.refetch()}>刷新回执</Button>
      {receipts.error && <Alert type="error" title={receipts.error.message} />}
      {!receipts.isError && report && <p>收件人 {report.total} · 已送达 {report.delivered} · 已读 {report.read} · 已确认 {report.acknowledged}</p>}
      {!receipts.isError && <Table<ReceiptReport['items'][number]> rowKey="userId" loading={receipts.isFetching} size="small"
        dataSource={report?.items} scroll={{ x: 650 }} locale={{ emptyText: <Empty description="暂无回执" /> }}
        pagination={{ current: reportPage, pageSize: reportSize, total: report?.total, showSizeChanger: true,
          onChange: (p, size) => { setReportPage(p); setReportSize(size); } }}
        columns={[{ title: '收件人', dataIndex: 'name' }, ...['deliveredAtUtc', 'readAtUtc', 'acknowledgedAtUtc'].map((key, i) => ({
          title: ['送达', '阅读', '确认'][i], dataIndex: key, render: (date?: string) => date ? formatDateTime(date) : '未完成',
        }))]} />}
    </Modal>
  </PageContainer>;
}
