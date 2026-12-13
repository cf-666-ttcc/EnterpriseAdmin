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
  Modal,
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
import { organizationApi } from '@/api/endpoints';
import type { DepartmentNode } from '@/api/types';
import { useAuth } from '@/app/AuthContext';
import { BUTTON_CODES } from '@/shared/buttonCodes';
import { collectSubtreeIds, flattenDepartments } from '@/shared/departmentUtils';
import { queryKeys } from '@/shared/queryKeys';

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
  const [form] = Form.useForm<DepartmentFormValues>();

  const { data: tree = [], isLoading, isError, error, refetch } = useQuery({
    queryKey: queryKeys.departments.tree,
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
      editingId,
    }: {
      values: DepartmentFormValues;
      editingId?: string;
    }) => {
      if (editingId) {
        return organizationApi.updateDepartment(editingId, {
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
      message.success(variables.editingId ? '部门已更新' : '部门已创建');
      setModalOpen(false);
      setEditing(null);
      form.resetFields();
      await qc.invalidateQueries({ queryKey: queryKeys.departments.all });
    },
  });

  const toggleActiveMutation = useMutation({
    mutationFn: (dept: DepartmentNode) =>
      organizationApi.updateDepartment(dept.id, { isActive: !dept.isActive }),
    onSuccess: async (_, dept) => {
      message.success(dept.isActive ? '部门已停用' : '部门已启用');
      await qc.invalidateQueries({ queryKey: queryKeys.departments.all });
    },
  });

  const openCreate = useCallback((parentId?: string) => {
    setEditing(null);
    setInitialParentId(parentId ?? null);
    setModalOpen(true);
  }, []);

  const openEdit = useCallback((dept: DepartmentNode) => {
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

  const handleOk = async () => {
    try {
      const values = await form.validateFields();
      saveMutation.mutate({ values, editingId: editing?.id });
    } catch {
      // Validation errors rendered inline by Form
    }
  };

  return (
    <Space direction="vertical" size="middle" style={{ width: '100%' }}>
      <div
        style={{
          display: 'flex',
          justifyContent: 'space-between',
          alignItems: 'center',
          flexWrap: 'wrap',
          gap: 12,
        }}
      >
        <Typography.Title level={4} style={{ margin: 0 }}>
          部门管理
        </Typography.Title>
        <Space>
          <Button icon={<ReloadOutlined />} onClick={() => void refetch()} loading={isLoading}>
            刷新
          </Button>
          {canCreate && (
            <Button type="primary" icon={<PlusOutlined />} onClick={() => openCreate()}>
              新建根部门
            </Button>
          )}
        </Space>
      </div>

      {isError && (
        <Alert
          type="error"
          showIcon
          message="部门树加载失败"
          description={error instanceof Error ? error.message : '请稍后重试'}
        />
      )}

      <Card loading={isLoading}>
        {tree.length === 0 ? (
          <Empty description="暂无部门数据" />
        ) : (
          <Tree showLine defaultExpandAll selectable={false} treeData={treeData} />
        )}
      </Card>

      <Modal
        title={editing ? '编辑部门' : '新建部门'}
        open={modalOpen}
        onOk={() => void handleOk()}
        onCancel={() => {
          setModalOpen(false);
          setEditing(null);
        }}
        confirmLoading={saveMutation.isPending}
        okText="保存"
        cancelText="取消"
        destroyOnHidden
      >
        <Form form={form} layout="vertical" initialValues={{ sortOrder: 0 }}>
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
        </Form>
      </Modal>
    </Space>
  );
};
