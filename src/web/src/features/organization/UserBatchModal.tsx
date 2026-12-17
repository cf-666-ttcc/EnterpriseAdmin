import { hasTranslation, useI18n } from '@/shared/i18n';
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
  const { t } = useI18n();
  const [open, setOpen] = useState(false);
  const [form] = Form.useForm<Omit<UserBatchInput, 'ids'>>();
  const [formError, setFormError] = useState<string | null>(null);
  const action = Form.useWatch('action', form);
  const departmentId = Form.useWatch('departmentId', form);
  const preview = useMutation({
    mutationFn: organizationApi.previewUserBatch,
    onError: err => setFormError(applyApiFormError(form, err, {
      validFields: new Set(['departmentId', 'positionId', 'reason', 'action']),
      fallbackMessage: t('organization.userBatchFailed'),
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
      {t('organization.userBatchButton', { count: ids.length })}
    </Button>
    <Modal title={t('organization.userBatchTitle')} width={720} open={open} onCancel={close}
      confirmLoading={preview.isPending || confirm.isPending} okButtonProps={{ disabled: !!blocked }}
      okText={preview.data ? t('organization.userBatchConfirm') : t('organization.userBatchPreview')}
      onOk={() => preview.data ? confirm.mutate(preview.data.id) : form.submit()}>
      <Form form={form} layout="vertical" disabled={preview.isPending || confirm.isPending}
        onFinish={values => preview.mutate({ ...values, ids })}
        onValuesChange={changed => {
          setFormError(null);
          preview.reset();
          if ('departmentId' in changed) form.setFieldValue('positionId', undefined);
        }}>
        {formError && <Alert type="error" title={formError} />}
        <Form.Item label={t('common.actions')} name="action" rules={[{ required: true }]}>
          <Select options={[
            ...(edit ? [{ label: t('organization.userBatchTransfer'), value: 'transfer' }] : []),
            ...(toggle ? [{ label: t('common.enable'), value: 'enable' }, { label: t('common.disable'), value: 'disable' }] : []),
          ]} />
        </Form.Item>
        {action === 'transfer' && <>
          <Form.Item label={t('organization.userBatchTargetDept')} name="departmentId" rules={[{ required: true }]}><DepartmentTreeSelect /></Form.Item>
          <Form.Item label={t('organization.userBatchTargetPos')} name="positionId"><PositionSelect departmentId={departmentId} /></Form.Item>
          <Form.Item label={t('organization.userBatchReason')} name="reason"><Input maxLength={500} /></Form.Item>
          <Alert type="info" title={t('organization.userBatchNotice')} />
        </>}
      </Form>
      {preview.data && <>
        <Alert type={blocked ? 'warning' : 'success'} title={t('organization.userBatchSummary', { total: rows.length, ready: rows.length - blocked })} />
        <Table rowKey="id" size="small" dataSource={rows} pagination={{ pageSize: 6 }} columns={[
          { title: t('organization.userDisplayName'), dataIndex: 'name' }, { title: t('organization.userFromDepartment'), dataIndex: 'department' },
          { title: t('organization.userFromPosition'), dataIndex: 'position' }, { title: t('organization.userRoles'), render: (_, r) => r.roles.join(t('common.listSeparator')) },
          { title: t('organization.userVersion'), render: (_, r) => r.version.slice(0, 8) }, { title: t('organization.userBlocked'), dataIndex: 'blocked',
            render: (code: string | null) => code && hasTranslation(`errors.${code}`) ? t(`errors.${code}`) : code,
          },
        ]} />
      </>}
    </Modal>
  </>;
}
