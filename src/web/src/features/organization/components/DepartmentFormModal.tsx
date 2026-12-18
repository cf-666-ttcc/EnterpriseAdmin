import { ModalForm } from '@ant-design/pro-components/form';
import React, { useMemo } from 'react';
import { App as AntdApp, Form, Input, InputNumber, Select } from 'antd';
import { useMutation, useQueryClient } from '@tanstack/react-query';
import { useI18n } from '@/shared/i18n';
import { applyApiFormError } from '@/shared/utils/formErrors';
import { organizationApi } from '../api';
import { departmentsKeys } from '../api/queryKeys';
import type { DepartmentNode } from '../types';
import { collectSubtreeIds, flattenDepartments } from '../utils/departmentUtils';

interface DepartmentFormValues {
  name: string;
  code: string;
  parentId?: string | null;
  sortOrder: number;
}

export interface DepartmentFormModalProps {
  editing: DepartmentNode | null;
  initialParentId: string | null;
  tree: DepartmentNode[];
  onClose: () => void;
}

const VALID_DEPARTMENT_FIELDS = new Set(['name', 'code', 'parentId', 'sortOrder']);

export const DepartmentFormModal: React.FC<DepartmentFormModalProps> = ({
  editing,
  initialParentId,
  tree,
  onClose,
}) => {
  const { t } = useI18n();
  const { message } = AntdApp.useApp();
  const qc = useQueryClient();
  const [form] = Form.useForm<DepartmentFormValues>();

  const initialValues = useMemo<DepartmentFormValues>(
    () =>
      editing
        ? {
            name: editing.name,
            code: editing.code,
            parentId: editing.parentId ?? null,
            sortOrder: editing.sortOrder,
          }
        : {
            name: '',
            code: '',
            parentId: initialParentId,
            sortOrder: 0,
          },
    [editing, initialParentId],
  );

  // Exclude self AND all descendants when editing a department to prevent cycles in UI
  const parentSelectOptions = useMemo(() => {
    const flatOptions = flattenDepartments(tree, { includeCode: true });
    const blockedIds = editing ? collectSubtreeIds(tree, editing.id) : null;
    return flatOptions
      .filter((opt) => !blockedIds || !blockedIds.has(opt.value))
      .map((opt) => ({ label: opt.label, value: opt.value }));
  }, [editing, tree]);

  const saveMutation = useMutation({
    mutationFn: (values: DepartmentFormValues) => {
      if (editing) {
        return organizationApi.updateDepartment(editing.id, {
          rowVersion: editing.rowVersion,
          name: values.name.trim(),
          parentId: values.parentId ?? null,
          sortOrder: values.sortOrder,
        });
      }
      return organizationApi.createDepartment({
        name: values.name.trim(),
        code: values.code.trim(),
        parentId: values.parentId ?? null,
        sortOrder: values.sortOrder,
      });
    },
    onSuccess: async () => {
      message.success(
        editing ? t('organization.departmentUpdated') : t('organization.departmentCreated'),
      );
      onClose();
      await qc.invalidateQueries({ queryKey: departmentsKeys.all });
    },
    onError: (err) => {
      applyApiFormError(form, err, {
        validFields: VALID_DEPARTMENT_FIELDS,
        fallbackMessage: t('organization.departmentSaveFail'),
      });
    },
  });

  return (
    <ModalForm<DepartmentFormValues>
      title={editing ? t('organization.departmentEdit') : t('organization.departmentCreate')}
      open
      form={form}
      width={520}
      initialValues={initialValues}
      modalProps={{
        okText: t('common.save'),
        onCancel: onClose,
      }}
      submitter={{ submitButtonProps: { loading: saveMutation.isPending } }}
      onFinish={async (values) => {
        saveMutation.mutate(values);
      }}
    >
      <Form.Item
        label={t('organization.departmentName')}
        name="name"
        rules={[{ required: true, message: t('organization.departmentNameRequired') }]}
      >
        <Input placeholder={t('organization.departmentNamePlaceholder')} />
      </Form.Item>
      <Form.Item
        label={t('organization.departmentCode')}
        name="code"
        rules={[{ required: true, message: t('organization.departmentCodeRequired') }]}
      >
        <Input
          placeholder={t('organization.departmentCodePlaceholder')}
          disabled={Boolean(editing)}
        />
      </Form.Item>
      <Form.Item label={t('organization.departmentParent')} name="parentId">
        <Select
          allowClear
          placeholder={t('organization.departmentRootHint')}
          options={parentSelectOptions}
        />
      </Form.Item>
      <Form.Item label={t('organization.departmentOrder')} name="sortOrder">
        <InputNumber style={{ width: '100%' }} min={0} max={9999} />
      </Form.Item>
    </ModalForm>
  );
};
