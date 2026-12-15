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
      message.success(variables.department ? '部门已更新' : '部门已创建');
      setFormError(null);
      setModalOpen(false);
      setEditing(null);
      form.resetFields();
      await qc.invalidateQueries({ queryKey: departmentsKeys.all });
    },
    onError: (err) => {
      const applied = applyApiFormError(form, err, {
        validFields: new Set(['name', 'code', 'parentId', 'sortOrder']),
        fallbackMessage: '保存部门失败',
      });
      setFormError(applied.bannerMessage);
    },
  });

  const toggleActiveMutation = useMutation({
    mutationFn: (dept: DepartmentNode) =>
      organizationApi.updateDepartment(dept.id, { isActive: !dept.isActive, rowVersion: dept.rowVersion }),
    onSuccess: async (_, dept) => {
      message.success(dept.isActive ? '部门已停用' : '部门已启用');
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
              {node.isActive ? '启用' : '已停用'}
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
                    加子部门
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
                    编辑
                  </Button>
                )}
                {canToggle && (
                  <Popconfirm
                    title={node.isActive ? '确认停用该部门？' : '确认启用该部门？'}
                    description={
                      node.isActive
                        ? '存在活跃下属部门或启用用户的部门将被拒绝停用，请先转移人员与下属。'
                        : '启用后可重新分配用户到该部门。'
                    }
                    onConfirm={() => toggleActiveMutation.mutate(node)}
                    okText="确认"
                    cancelText="取消"
                  >
                    <Button
                      type="link"
                      size="small"
                      danger={node.isActive}
                      icon={node.isActive ? <StopOutlined /> : <CheckCircleOutlined />}
                      onClick={(e) => e.stopPropagation()}
                    >
                      {node.isActive ? '停用' : '启用'}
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
  }, [canCreate, canEdit, canToggle, openCreate, openEdit, toggleActiveMutation, tree]);

  return (
    <PageContainer
      title={<h1>部门管理</h1>}
      extra={
        <Space wrap>
          <Button icon={<ReloadOutlined />} onClick={() => void refetch()} loading={isLoading}>
            刷新
          </Button>
          {canCreate && (
            <Button type="primary" icon={<PlusOutlined />} onClick={() => openCreate()}>
              新建根部门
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
            title="部门树加载失败"
            description={formatApiErrorDescription(error)}
            action={
              <Button size="small" onClick={() => void refetch()}>
                重试
              </Button>
            }
          />
        )}

        <Card loading={isLoading}>
          {tree.length === 0 ? (
            <Empty description="暂无部门数据" />
          ) : (
            <Tree showLine defaultExpandAll selectable={false} treeData={treeData} />
          )}
        </Card>

        <ModalForm<DepartmentFormValues>
          title={editing ? '编辑部门' : '新建部门'}
          open={modalOpen}
          form={form}
          width={520}
          initialValues={{ sortOrder: 0 }}
          modalProps={{
            okText: '保存',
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
            label="部门名称"
            name="name"
            rules={[{ required: true, message: '请输入部门名称' }]}
          >
            <Input placeholder="例如：研发一部" />
          </Form.Item>
          <Form.Item
            label="部门编码"
            name="code"
            rules={[{ required: true, message: '请输入部门编码' }]}
          >
            <Input placeholder="例如：DEPT-RD-1" disabled={Boolean(editing)} />
          </Form.Item>
          <Form.Item label="上级部门" name="parentId">
            <Select allowClear placeholder="留空则为顶级部门" options={parentSelectOptions} />
          </Form.Item>
          <Form.Item label="排序号" name="sortOrder">
            <InputNumber style={{ width: '100%' }} min={0} max={9999} />
          </Form.Item>
        </ModalForm>
      </div>
    </PageContainer>
  );
};
