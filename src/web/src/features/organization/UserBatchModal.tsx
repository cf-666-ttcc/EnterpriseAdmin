import { useState } from 'react';
import { Alert, Button, Form, Input, Modal, Select, Table } from 'antd';
import { TeamOutlined } from '@ant-design/icons';
import { useMutation } from '@tanstack/react-query';
import { applyApiFormError } from '@/shared/formErrors';
import { organizationApi } from './api';
import type { UserBatchInput } from './types';
import { DepartmentTreeSelect, PositionSelect } from '@/shared/components/OrgSelectors';

interface Props {
  ids: string[];
  edit: boolean;
  toggle: boolean;
  refresh: () => void;
}

export function UserBatchModal({ ids, edit, toggle, refresh }: Props) {
  const [open, setOpen] = useState(false);
  const [form] = Form.useForm<Omit<UserBatchInput, 'ids'>>();
  const [formError, setFormError] = useState<string | null>(null);
  const action = Form.useWatch('action', form);
  const departmentId = Form.useWatch('departmentId', form);
  const preview = useMutation({
    mutationFn: organizationApi.previewUserBatch,
    onError: err => setFormError(applyApiFormError(form, err, {
      validFields: new Set(['departmentId', 'positionId', 'reason', 'action']),
      fallbackMessage: '预览变更失败',
    }).bannerMessage),
  });
  const rows = preview.data?.rows ?? [];
  const blocked = rows.filter(r => r.blocked).length;
  const close = () => {
    setOpen(false);
    preview.reset();
    setFormError(null);
    form.resetFields();
  };
  const confirm = useMutation({
    mutationFn: organizationApi.confirmUserBatch,
    onSuccess: () => { close(); refresh(); },
    onError: () => preview.reset(),
  });
  return <>
    <Button disabled={!ids.length || ids.length > 100} icon={<TeamOutlined />} onClick={() => setOpen(true)}>
      批量变更（{ids.length}）
    </Button>
    <Modal title="批量变更" width={720} open={open} onCancel={close}
      confirmLoading={preview.isPending || confirm.isPending} okButtonProps={{ disabled: !!blocked }}
      okText={preview.data ? '确认变更' : '预览变更'}
      onOk={() => preview.data ? confirm.mutate(preview.data.id) : form.submit()}>
      <Form form={form} layout="vertical" disabled={preview.isPending || confirm.isPending}
        onFinish={values => preview.mutate({ ...values, ids })}
        onValuesChange={changed => {
          setFormError(null);
          preview.reset();
          if ('departmentId' in changed) form.setFieldValue('positionId', undefined);
        }}>
        {formError && <Alert type="error" title={formError} />}
        <Form.Item label="操作" name="action" rules={[{ required: true }]}>
          <Select options={[
            ...(edit ? [{ label: '调岗', value: 'transfer' }] : []),
            ...(toggle ? [{ label: '启用', value: 'enable' }, { label: '停用', value: 'disable' }] : []),
          ]} />
        </Form.Item>
        {action === 'transfer' && <>
          <Form.Item label="目标部门" name="departmentId" rules={[{ required: true }]}><DepartmentTreeSelect /></Form.Item>
          <Form.Item label="目标岗位（留空将清空原岗位）" name="positionId"><PositionSelect departmentId={departmentId} /></Form.Item>
          <Form.Item label="调岗原因" name="reason"><Input maxLength={500} /></Form.Item>
          <Alert type="info" title="部门范围将重新计算，现有角色保持不变，请复核权限。" />
        </>}
      </Form>
      {preview.data && <>
        <Alert type={blocked ? 'warning' : 'success'} title={'选中 ' + rows.length + ' 人，可处理 ' + (rows.length - blocked) + ' 人'} />
        <Table rowKey="id" size="small" dataSource={rows} pagination={{ pageSize: 6 }} columns={[
          { title: '姓名', dataIndex: 'name' }, { title: '原部门', dataIndex: 'department' },
          { title: '原岗位', dataIndex: 'position' }, { title: '角色', render: (_, r) => r.roles.join('、') },
          { title: '版本', render: (_, r) => r.version.slice(0, 8) }, { title: '阻断原因', dataIndex: 'blocked' },
        ]} />
      </>}
    </Modal>
  </>;
}
