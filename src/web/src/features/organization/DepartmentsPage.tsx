import { useI18n } from '@/shared/i18n';
import { PageContainer } from '@ant-design/pro-components/layout';
import { ModalForm } from '@ant-design/pro-components/form';
import React, { useCallback, useEffect, useMemo, useState } from 'react';
import {
  Alert,
  App as AntdApp,
  Button,
  Card,
  Empty,
  Form,
  Input,
  InputNumber,
  Popconfirm,
  Select,
  Space,
  Tag,
  Tree,
  Typography,
} from 'antd';
import type { DataNode } from 'antd/es/tree';
import {
  ApartmentOutlined,
  CheckCircleOutlined,
  EditOutlined,
  PlusOutlined,
  ReloadOutlined,
  StopOutlined,
} from '@ant-design/icons';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { organizationApi } from './api';
import type { DepartmentNode } from './types';
import { useAuth } from '@/app/AuthContext';
import { BUTTON_CODES } from './buttonCodes';
import { collectSubtreeIds, flattenDepartments } from './departmentUtils';
import { departmentsKeys } from './queryKeys';
import { applyApiFormError, formatApiErrorDescription } from '@/shared/formErrors';

interface DepartmentFormValues {
  name: string;
  code: string;
  parentId?: string | null;
  sortOrder: number;
}

export const DepartmentsPage: React.FC = () => {
  const { t } = useI18n();
  const { message } = AntdApp.useApp();
  const { hasPermission, hasButton } = useAuth();
  const canManage = hasPermission('departments.manage');
  const canCreate = canManage && hasButton(BUTTON_CODES.DEPARTMENTS_CREATE);
  const canEdit = canManage && hasButton(BUTTON_CODES.DEPARTMENTS_EDIT);
  const canToggle = canManage && hasButton(BUTTON_CODES.DEPARTMENTS_TOGGLE);
  const qc = useQueryClient();
  const [modalOpen, setModalOpen] = useState(false);
  const [editing, setEditing] = useState<DepartmentNode | null>(null);
  const [initialParentId, setInitialParentId] = useState<string | null>(null);
  const [formError, setFormError] = useState<string | null>(null);
  const [form] = Form.useForm<DepartmentFormValues>();

  const { data: tree = [], isLoading, isError, error, refetch } = useQuery({
    queryKey: departmentsKeys.tree,
    queryFn: ({ signal }) => organizationApi.getDepartmentTree(signal),
  });

  const flatOptions = useMemo(
    () => flattenDepartments(tree, { includeCode: true }),
    [tree],
  );

  // Exclude self AND all descendants when editing a department to prevent cycles in UI
  const parentSelectOptions = useMemo(() => {
    const blockedIds = editing ? collectSubtreeIds(tree, editing.id) : null;
    return flatOptions
      .filter((opt) => !blockedIds || !blockedIds.has(opt.value))
      .map((opt) => ({ label: opt.label, value: opt.value }));
  }, [editing, flatOptions, tree]);

  // Safely initialize form values after Modal mounts Form
  useEffect(() => {
    if (!modalOpen) return;
    if (editing) {
      form.setFieldsValue({
        name: editing.name,
        code: editing.code,
        parentId: editing.parentId ?? null,
        sortOrder: editing.sortOrder,
      });
    } else {
      form.setFieldsValue({
        name: '',
        code: '',
        parentId: initialParentId,
        sortOrder: 0,
      });
    }
  }, [modalOpen, editing, initialParentId, form]);

  const saveMutation = useMutation({
    mutationFn: async ({
      values,
      department,
    }: {
      values: DepartmentFormValues;
      department: DepartmentNode | null;
    }) => {
      if (department) {
        return organizationApi.updateDepartment(department.id, {
          rowVersion: department.rowVersion,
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
    onSuccess: async (_, variables) => {
      message.success(variables.department ? t('organization.departmentUpdated') : t('organization.departmentCreated'));
      setFormError(null);
      setModalOpen(false);
      setEditing(null);
      form.resetFields();
      await qc.invalidateQueries({ queryKey: departmentsKeys.all });
    },
    onError: (err) => {
      const applied = applyApiFormError(form, err, {
        validFields: new Set(['name', 'code', 'parentId', 'sortOrder']),
        fallbackMessage: t('organization.departmentSaveFail'),
      });
      setFormError(applied.bannerMessage);
    },
  });

  const toggleActiveMutation = useMutation({
    mutationFn: (dept: DepartmentNode) =>
      organizationApi.updateDepartment(dept.id, { isActive: !dept.isActive, rowVersion: dept.rowVersion }),
    onSuccess: async (_, dept) => {
      message.success(dept.isActive ? t('organization.departmentDisabled') : t('organization.departmentEnabled'));
      await qc.invalidateQueries({ queryKey: departmentsKeys.all });
    },
  });

  const openCreate = useCallback((parentId?: string) => {
    setFormError(null);
    setEditing(null);
    setInitialParentId(parentId ?? null);
    setModalOpen(true);
  }, []);

  const openEdit = useCallback((dept: DepartmentNode) => {
    setFormError(null);
    setEditing(dept);
    setInitialParentId(null);
    setModalOpen(true);
  }, []);

  const treeData = useMemo<DataNode[]>(() => {
    const toTreeData = (nodes: DepartmentNode[]): DataNode[] =>
      nodes.map((node) => ({
        key: node.id,
        title: (
          <Space size="middle" wrap>
            <ApartmentOutlined />
            <Typography.Text strong>{node.name}</Typography.Text>
            <Typography.Text type="secondary">({node.code})</Typography.Text>
            <Tag color={node.isActive ? 'success' : 'default'}>
              {node.isActive ? t('common.enabled') : t('organization.departmentInactive')}
            </Tag>
            {(canCreate || canEdit || canToggle) && (
              <Space size="small">
                {canCreate && (
                  <Button
                    type="link"
                    size="small"
                    icon={<PlusOutlined />}
                    disabled={!node.isActive}
                    onClick={(e) => {
                      e.stopPropagation();
                      openCreate(node.id);
                    }}
                  >
                    {t('organization.departmentAddChild')}
                  </Button>
                )}
                {canEdit && (
                  <Button
                    type="link"
                    size="small"
                    icon={<EditOutlined />}
                    onClick={(e) => {
                      e.stopPropagation();
                      openEdit(node);
                    }}
                  >
                    {t('common.edit')}
                  </Button>
                )}
                {canToggle && (
                  <Popconfirm
                    title={node.isActive ? t('organization.departmentDisableConfirm') : t('organization.departmentEnableConfirm')}
                    description={
                      node.isActive
                        ? t('organization.departmentDisableDesc')
                        : t('organization.departmentEnableDesc')
                    }
                    onConfirm={() => toggleActiveMutation.mutate(node)}
                    okText={t('common.confirm')}
                    cancelText={t('common.cancel')}
                  >
                    <Button
                      type="link"
                      size="small"
                      danger={node.isActive}
                      icon={node.isActive ? <StopOutlined /> : <CheckCircleOutlined />}
                      onClick={(e) => e.stopPropagation()}
                    >
                      {node.isActive ? t('common.disable') : t('common.enable')}
                    </Button>
                  </Popconfirm>
                )}
              </Space>
            )}
          </Space>
        ),
        children: node.children?.length ? toTreeData(node.children) : [],
      }));

    return toTreeData(tree);
  }, [canCreate, canEdit, canToggle, openCreate, openEdit, toggleActiveMutation, tree, t]);

  return (
    <PageContainer
      title={<h1>{t('organization.departmentsTitle')}</h1>}
      extra={
        <Space wrap>
          <Button icon={<ReloadOutlined />} onClick={() => void refetch()} loading={isLoading}>
            {t('common.refresh')}
          </Button>
          {canCreate && (
            <Button type="primary" icon={<PlusOutlined />} onClick={() => openCreate()}>
              {t('organization.departmentCreateRoot')}
            </Button>
          )}
        </Space>
      }
    >
      <div className="page-stack">
        {isError && (
          <Alert
            type="error"
            showIcon
            title={t('organization.departmentLoadFailed')}
            description={formatApiErrorDescription(error)}
            action={
              <Button size="small" onClick={() => void refetch()}>
                {t('common.retry')}
              </Button>
            }
          />
        )}

        <Card loading={isLoading}>
          {tree.length === 0 ? (
            <Empty description={t('organization.departmentEmpty')} />
          ) : (
            <Tree showLine defaultExpandAll selectable={false} treeData={treeData} />
          )}
        </Card>

        <ModalForm<DepartmentFormValues>
          title={editing ? t('organization.departmentEdit') : t('organization.departmentCreate')}
          open={modalOpen}
          form={form}
          width={520}
          initialValues={{ sortOrder: 0 }}
          modalProps={{
            okText: t('common.save'),
            destroyOnHidden: true,
            onCancel: () => {
              setModalOpen(false);
              setEditing(null);
            },
          }}
          submitter={{ submitButtonProps: { loading: saveMutation.isPending } }}
          onFinish={async (values) => {
            setFormError(null);
            saveMutation.mutate({ values, department: editing });
          }}
        >
          {formError && (
            <Alert type="error" showIcon title={formError} style={{ marginBottom: 16 }} />
          )}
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
            <Input placeholder={t('organization.departmentCodePlaceholder')} disabled={Boolean(editing)} />
          </Form.Item>
          <Form.Item label={t('organization.departmentParent')} name="parentId">
            <Select allowClear placeholder={t('organization.departmentRootHint')} options={parentSelectOptions} />
          </Form.Item>
          <Form.Item label={t('organization.departmentOrder')} name="sortOrder">
            <InputNumber style={{ width: '100%' }} min={0} max={9999} />
          </Form.Item>
        </ModalForm>
      </div>
    </PageContainer>
  );
};
